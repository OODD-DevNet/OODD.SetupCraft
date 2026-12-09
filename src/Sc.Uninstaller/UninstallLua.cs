using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SetupCraft.Core.Events;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Core.Serialization;
using SetupCraft.Install;
using SetupCraft.Scripting;

namespace SetupCraft.Uninstaller
{
    /// <summary>
    /// L3/U6：卸载期 Lua 桥。安装时 InstallSession 把工作目录 SCRIPTS.json 复制到安装目录，
    /// 卸载器从这里加载脚本，在撤销前/后调用 on_before_uninstall / on_after_uninstall。
    /// U6 统一：API 由 LuaApiRegistry 装配（与安装侧同源）；脚本 Capability() 写入 pending 变量后，
    /// 本桥立即用 CapabilityQueue.Consume + 执行器注册表**就地执行**——
    /// 根治旧实现"卸载期无安装计划消费 pending 变量"导致脚本无副作用的空壳。
    /// 沙箱+超时护栏保留，跑飞只记日志绝不阻断卸载。
    /// </summary>
    internal sealed class UninstallLua
    {
        private readonly LuaEngine _engine;
        private readonly Action<string> _log;
        private readonly InstallContext _ctx;

        private UninstallLua(LuaEngine engine, Action<string> log, InstallContext ctx)
        {
            _engine = engine;
            _log = log;
            _ctx = ctx;
        }

        public static UninstallLua Load(string installDir, InstallContext ctx, Action<string> log)
        {
            try
            {
                if (string.IsNullOrEmpty(installDir)) return null;
                string path = Path.Combine(installDir, InstallSession.ScriptsFileName);
                if (!File.Exists(path)) return null;
                JsonValue scriptsRoot = JsonParser.Parse(File.ReadAllText(path, Encoding.UTF8));
                JsonValue arr = scriptsRoot == null ? null : scriptsRoot.Get("scripts");
                if (arr == null || arr.Kind != JsonValue.JsonKind.Array || arr.ArrayValue.Count == 0) return null;

                EventContext ec = new EventContext();
                ec.Scope = "uninstall";
                foreach (KeyValuePair<string, string> kv in (ctx == null ? new InstallContext() : ctx).SnapshotValues())
                    ec.Variables[kv.Key] = kv.Value;
                LuaApiBindings bindings = new LuaApiBindings(ec);
                bindings.LogSink = delegate(string m) { if (log != null) log("Lua: " + m); };
                // Capability 必须写回卸载器的 InstallContext，DrainCapabilities 才能消费执行。
                bindings.CapabilityHandler = delegate(string kind, string pars)
                {
                    if (ctx != null)
                        ctx.Set(CapabilityCatalog.PendingVarPrefix + kind, string.IsNullOrEmpty(pars) ? "{}" : pars);
                    return CapabilityCatalog.Find(kind) != null;
                };
                // SetVar 也回写 InstallContext，让脚本变量在钩子间可见。
                bindings.SetVarHook = delegate(string n, string v) { if (ctx != null) ctx.Set(n, v); };
                LuaHostApi api = LuaApiRegistry.CreateApi(bindings);

                LuaEngine engine = new LuaEngine(api);
                foreach (JsonValue sj in arr.ArrayValue)
                {
                    string source = sj.GetString("source", string.Empty);
                    if (string.IsNullOrWhiteSpace(source)) continue;
                    LuaRunResult loaded = engine.Load(source,
                        (int)sj.GetNumber("timeoutMs", 0), (int)sj.GetNumber("maxMemoryMb", 0));
                    if (!loaded.Success && log != null)
                        log("Lua 卸载脚本加载失败（" + sj.GetString("name", "") + "）：" + loaded.Error);
                }
                return new UninstallLua(engine, log, ctx);
            }
            catch (Exception ex)
            {
                if (log != null) log("Lua 卸载桥初始化失败（已跳过，不影响卸载）：" + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// 调用指定卸载钩子；跑飞只记日志，绝不抛出。脚本的 Capability() 在钩子内写入 pending 变量，
        /// 钩子结束后 DrainCapabilities 就地执行这些能力（写文件/建目录等，受白名单 Risk 约束）。
        /// </summary>
        public void Fire(string hook)
        {
            if (_engine == null) return;
            try
            {
                LuaRunResult r = _engine.CallHook(hook);
                if (!r.Success && _log != null)
                    _log("Lua 卸载钩子 " + hook + " 失败" + (r.LimitHit ? "（超时已中断）" : "") + "：" + r.Error);
                DrainCapabilities();
            }
            catch (Exception ex)
            {
                if (_log != null) _log("Lua 卸载钩子 " + hook + " 异常：" + ex.Message);
            }
        }

        /// <summary>把脚本期间写入的 __capability:* 变量转成动作，用与安装相同的执行器就地跑（只执行 low/none 风险，system 动作留安装期）。</summary>
        private void DrainCapabilities()
        {
            if (_ctx == null) return;
            Dictionary<string, string> vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> kv in _ctx.SnapshotValues())
                if (kv.Key != null && kv.Key.StartsWith(CapabilityCatalog.PendingVarPrefix, StringComparison.Ordinal))
                    vars[kv.Key] = kv.Value;
            if (vars.Count == 0) return;
            CapabilityQueueResult q = CapabilityQueue.Consume(vars);
            if (q.Actions.Count == 0) return;
            TransactionRunner runner = new TransactionRunner();
            ExecutorRegistry.RegisterAll(runner);
            foreach (ActionInput input in q.Actions)
            {
                // 只就地执行低风险能力（写文件/建目录/删文件/注册表值），高风险（服务/卸载注册等）卸载期跳过并说明。
                SetupCraft.Core.Install.CapabilityInfo desc = CapabilityCatalog.Find(input.Kind);
                if (desc != null && string.Equals(desc.Risk, "high", StringComparison.OrdinalIgnoreCase))
                {
                    if (_log != null) _log("Lua 卸载能力 " + input.Kind + " 高风险，卸载期跳过");
                    continue;
                }
                PlanAction a = new PlanAction();
                a.Id = input.Id; a.Action = input.Kind; a.RequiresElevation = input.RequiresElevation;
                foreach (KeyValuePair<string, string> kv in input.Params) a.Args[kv.Key] = kv.Value;
                // 经 TransactionRunner 暴露的 TryGetExecutor 执行单个动作。
                IActionExecutor exec;
                if (!runner.TryGetExecutor(input.Kind, out exec))
                {
                    if (_log != null) _log("Lua 卸载能力 " + input.Kind + " 无执行器，跳过");
                    continue;
                }
                ActionResult rr;
                try { rr = exec.Execute(a, _ctx); }
                catch (Exception ex) { rr = ActionResult.Fail("异常：" + ex.Message); }
                if (_log != null) _log("Lua 卸载能力 " + input.Kind + (rr.Success ? " 成功" : " 失败：" + rr.Message));
            }
            foreach (string w in q.Warnings) if (_log != null) _log("Lua 卸载能力告警：" + w);
        }
    }
}
