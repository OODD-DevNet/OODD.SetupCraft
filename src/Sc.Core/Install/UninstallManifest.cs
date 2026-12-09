using System;
using System.Collections.Generic;
using SetupCraft.Core.Serialization;
using SetupCraft.Core.Plan;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// 卸载清单：安装 Commit 后由宿主写到安装目录（setupcraft-uninstall.json），
    /// uninstall.exe 读取后逆序执行各动作的 Rollback。
    /// 纯数据 + 确定性序列化（键排序无时间戳），net40、零 UI 依赖。
    /// </summary>
    public sealed class UninstallManifest
    {
        public string AppName { get; set; }
        public string AppVersion { get; set; }
        public string InstallDir { get; set; }
        /// <summary>逆序执行的逆动作（安装时 PlanAction.Rollback 的快照）。</summary>
        public List<UninstallStep> Steps { get; set; }
        /// <summary>卸载前钩子命令行（PlatformHook 快照）。</summary>
        public List<UninstallHook> BeforeHooks { get; set; }
        /// <summary>卸载后钩子命令行。</summary>
        public List<UninstallHook> AfterHooks { get; set; }
        /// <summary>Issue #41：卸载时保留的文件 glob 清单（相对 InstallDir，分号或数组）。</summary>
        public List<string> Exclude { get; set; }

        /// <summary>
        /// v2.1：启用图形卸载向导（类似安装的导引页面）。false=旧 MessageBox 行为（旧工程零回归）。
        /// 由 Studio 的 enableUninstallWizard 开关经 manifest 变量注入。
        /// </summary>
        public bool EnableWizard { get; set; }
        /// <summary>v2.1：卸载选项页"保留用户数据"提示文案（空=用默认）。此前只注入变量从未被读取。</summary>
        public string KeepDataText { get; set; }
        /// <summary>
        /// v2.1：用户自定义卸载页面 JSON（{"pages":[...]}，与安装 PAGES 区段同构）。
        /// 空=卸载器使用内置默认向导页；非空=数据驱动渲染用户自定义页。
        /// </summary>
        public string PagesJson { get; set; }

        public UninstallManifest()
        {
            AppName = string.Empty;
            AppVersion = string.Empty;
            InstallDir = string.Empty;
            Steps = new List<UninstallStep>();
            BeforeHooks = new List<UninstallHook>();
            AfterHooks = new List<UninstallHook>();
            Exclude = new List<string>();
            EnableWizard = false; // 旧清单缺字段=旧行为
            KeepDataText = string.Empty;
            PagesJson = string.Empty;
        }

        /// <summary>卸载钩子快照（命令已展开，plan 编译期确定）。</summary>
        public sealed class UninstallHook
        {
            public string Id { get; set; }
            public string Command { get; set; }
            public bool ContinueOnError { get; set; }
            public int TimeoutMs { get; set; }
            public UninstallHook() { Id = string.Empty; Command = string.Empty; TimeoutMs = 0; }
        }

        /// <summary>从已提交的 Plan 生成卸载清单（逆动作按安装顺序记录，卸载时逆序执行）。</summary>
        public static UninstallManifest FromPlan(InstallPlan plan, InstallContext ctx)
        {
            UninstallManifest m = new UninstallManifest();
            m.AppName = ctx.Get("AppName", string.Empty);
            m.AppVersion = ctx.Get("AppVersion", string.Empty);
            m.InstallDir = ctx.Get("InstallPath", string.Empty);
            // Issue #41：工程级卸载排除清单（由 StudioBuildService 注入 ctx）
            string excl = ctx.Get("__uninstallExclude", null);
            if (!string.IsNullOrEmpty(excl))
                foreach (string r in excl.Split(';'))
                    if (!string.IsNullOrEmpty(r)) m.Exclude.Add(r);
            // v2.1：向导配置（Studio 工程开关/文案/自定义页经 manifest 变量注入 ctx）。
            string wizard = ctx.Get("__enableUninstallWizard", null);
            m.EnableWizard = string.Equals(wizard, "true", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(wizard, "1", StringComparison.Ordinal);
            m.KeepDataText = ctx.Get("__uninstallKeepDataText", string.Empty) ?? string.Empty;
            m.PagesJson = ctx.Get("__uninstallPagesJson", string.Empty) ?? string.Empty;
            foreach (PlanAction a in plan.Actions)
            {
                if (a.Rollback == null) continue; // 无逆动作的动作（如读取/占位）不产生卸载步骤
                UninstallStep s = new UninstallStep();
                s.SourceActionId = a.Id;
                s.RollbackAction = a.Rollback.Action;
                foreach (KeyValuePair<string, string> kv in a.Rollback.Args) s.Args[kv.Key] = kv.Value;
                m.Steps.Add(s);
            }
            // 卸载钩子：从已编译钩子按时机提取（命令在 plan 编译期已展开变量）
            foreach (PlanHook h in plan.Hooks)
            {
                if (string.Equals(h.Point, HookPoints.BeforeUninstall, StringComparison.OrdinalIgnoreCase))
                    m.BeforeHooks.Add(new UninstallHook { Id = h.Id, Command = h.Command, ContinueOnError = h.ContinueOnError, TimeoutMs = h.TimeoutMs });
                else if (string.Equals(h.Point, HookPoints.AfterUninstall, StringComparison.OrdinalIgnoreCase))
                    m.AfterHooks.Add(new UninstallHook { Id = h.Id, Command = h.Command, ContinueOnError = h.ContinueOnError, TimeoutMs = h.TimeoutMs });
            }
            return m;
        }

        public sealed class UninstallStep
        {
            public string SourceActionId { get; set; }
            public string RollbackAction { get; set; }
            public Dictionary<string, string> Args { get; set; }
            public UninstallStep()
            {
                SourceActionId = string.Empty;
                RollbackAction = string.Empty;
                Args = new Dictionary<string, string>(StringComparer.Ordinal);
            }
        }

        // ---------- 确定性序列化 ----------
        public string ToJson()
        {
            JsonValue root = JsonValue.OfObject();
            root.Set("appName", JsonValue.OfString(AppName));
            root.Set("appVersion", JsonValue.OfString(AppVersion));
            root.Set("installDir", JsonValue.OfString(InstallDir));
            JsonValue steps = JsonValue.OfArray();
            foreach (UninstallStep s in Steps)
            {
                JsonValue j = JsonValue.OfObject();
                j.Set("sourceActionId", JsonValue.OfString(s.SourceActionId));
                j.Set("rollbackAction", JsonValue.OfString(s.RollbackAction));
                JsonValue args = JsonValue.OfObject();
                List<string> keys = new List<string>(s.Args.Keys);
                keys.Sort(StringComparer.Ordinal);
                foreach (string k in keys) args.Set(k, JsonValue.OfString(s.Args[k]));
                j.Set("args", args);
                steps.Add(j);
            }
            root.Set("steps", steps);
            JsonValue bh = JsonValue.OfArray();
            foreach (UninstallHook h in BeforeHooks)
            {
                JsonValue j = JsonValue.OfObject();
                j.Set("id", JsonValue.OfString(h.Id));
                j.Set("command", JsonValue.OfString(h.Command));
                j.Set("continueOnError", JsonValue.OfBool(h.ContinueOnError));
                j.Set("timeoutMs", JsonValue.OfNumber(h.TimeoutMs));
                bh.Add(j);
            }
            root.Set("beforeHooks", bh);
            JsonValue ah = JsonValue.OfArray();
            foreach (UninstallHook h in AfterHooks)
            {
                JsonValue j = JsonValue.OfObject();
                j.Set("id", JsonValue.OfString(h.Id));
                j.Set("command", JsonValue.OfString(h.Command));
                j.Set("continueOnError", JsonValue.OfBool(h.ContinueOnError));
                j.Set("timeoutMs", JsonValue.OfNumber(h.TimeoutMs));
                ah.Add(j);
            }
            root.Set("afterHooks", ah);
            JsonValue excl = JsonValue.OfArray();
            foreach (string r in Exclude) excl.Add(JsonValue.OfString(r));
            root.Set("exclude", excl);
            root.Set("enableUninstallWizard", JsonValue.OfBool(EnableWizard));
            root.Set("keepDataText", JsonValue.OfString(KeepDataText ?? string.Empty));
            root.Set("uninstallPages", JsonValue.OfString(PagesJson ?? string.Empty));
            return JsonWriter.ToJson(root);
        }

        public static UninstallManifest FromJson(string json)
        {
            UninstallManifest m = new UninstallManifest();
            if (string.IsNullOrEmpty(json)) return m;
            JsonValue root = JsonParser.Parse(json);
            if (root == null || root.Kind != JsonValue.JsonKind.Object) return m;
            m.AppName = root.GetString("appName", string.Empty);
            m.AppVersion = root.GetString("appVersion", string.Empty);
            m.InstallDir = root.GetString("installDir", string.Empty);
            JsonValue steps = root.Get("steps");
            if (steps != null && steps.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue j in steps.ArrayValue)
                {
                    UninstallStep s = new UninstallStep();
                    s.SourceActionId = j.GetString("sourceActionId", string.Empty);
                    s.RollbackAction = j.GetString("rollbackAction", string.Empty);
                    JsonValue args = j.Get("args");
                    if (args != null && args.Kind == JsonValue.JsonKind.Object)
                        foreach (KeyValuePair<string, JsonValue> kv in args.ObjectValue)
                            s.Args[kv.Key] = kv.Value.Kind == JsonValue.JsonKind.String ? kv.Value.StringValue : string.Empty;
                    m.Steps.Add(s);
                }
            ReadHooks(root.Get("beforeHooks"), m.BeforeHooks);
            ReadHooks(root.Get("afterHooks"), m.AfterHooks);
            JsonValue excl = root.Get("exclude");
            if (excl != null && excl.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue j in excl.ArrayValue)
                    if (j.Kind == JsonValue.JsonKind.String && !string.IsNullOrEmpty(j.StringValue))
                        m.Exclude.Add(j.StringValue);
            m.EnableWizard = root.GetBool("enableUninstallWizard", false);
            m.KeepDataText = root.GetString("keepDataText", string.Empty);
            m.PagesJson = root.GetString("uninstallPages", string.Empty);
            return m;
        }

        private static void ReadHooks(JsonValue arr, List<UninstallHook> dest)
        {
            if (arr == null || arr.Kind != JsonValue.JsonKind.Array) return;
            foreach (JsonValue j in arr.ArrayValue)
                dest.Add(new UninstallHook
                {
                    Id = j.GetString("id", string.Empty),
                    Command = j.GetString("command", string.Empty),
                    ContinueOnError = j.GetBool("continueOnError", false),
                    TimeoutMs = (int)j.GetNumber("timeoutMs", 0)
                });
        }
    }
}
