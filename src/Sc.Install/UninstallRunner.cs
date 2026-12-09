using System;
using System.Collections.Generic;
using SetupCraft.Core.Install;
using SetupCraft.Core.Plan;

namespace SetupCraft.Install
{
    /// <summary>
    /// 卸载执行器：按卸载清单逆序执行各逆动作（与安装顺序相反），
    /// 复用与安装相同的 IActionExecutor 注册表 —— 保证"安装做了什么，卸载就精确撤什么"。
    /// 输出结构化日志，程序壳(uninstall.exe)只负责读清单 + 显示结果。
    /// </summary>
    public sealed class UninstallRunner
    {
        private readonly TransactionRunner _executors;
        private readonly IHookExecutor _hooks;

        public UninstallRunner(TransactionRunner executors) : this(executors, null) { }

        public UninstallRunner(TransactionRunner executors, IHookExecutor hooks)
        {
            _executors = executors;
            _hooks = hooks ?? new RunHookExecutor();
        }

        /// <summary>逆序执行卸载步骤。返回是否全部成功 + 日志。</summary>
        public UninstallOutcome Run(UninstallManifest manifest, InstallContext ctx)
        {
            return Run(manifest, ctx, null, null);
        }

        /// <summary>
        /// L3：带 Lua 卸载钩子的重载。luaBefore/luaAfter 为卸载器注入的钩子调用器（参数=钩子名），
        /// 在命令式 before/after 钩子之后触发，与安装侧 CallLuaHook 同语义：跑飞只记日志、不阻断卸载。
        /// Sc.Install 不引用 Sc.Scripting，仅通过 Action 委托解耦。
        /// </summary>
        public UninstallOutcome Run(UninstallManifest manifest, InstallContext ctx,
            Action<string> luaBefore, Action<string> luaAfter)
        {
            UninstallOutcome outcome = new UninstallOutcome();
            if (manifest == null)
            {
                outcome.Error = "卸载清单为空";
                outcome.ErrorCode = InstallErrorCodes.UninstallManifestEmpty; // 1201：细分码落地，卸载壳写入日志
                return outcome;
            }
            if (ctx == null) ctx = new InstallContext();
            if (!string.IsNullOrEmpty(manifest.InstallDir)) ctx.Set("InstallPath", manifest.InstallDir);
            // Issue #41：注入卸载排除清单供 DeleteFilesExecutor 过滤（与 #15 用户勾选保留取并集）。
            ctx.Set("__uninstallExclude", manifest.Exclude == null ? string.Empty : string.Join(";", manifest.Exclude.ToArray()));

            // 卸载前钩子：失败且不可忽略 → 中止卸载（不做任何撤销）
            if (!FireUninstallHooks(manifest.BeforeHooks, HookPoints.BeforeUninstall, ctx, outcome))
            {
                outcome.Error = "卸载前钩子失败，已中止卸载";
                outcome.ErrorCode = InstallErrorCodes.UninstallHookFailed; // 1202：细分码落地
                outcome.Success = false;
                return outcome;
            }

            // L3：Lua on_before_uninstall（命令式钩子之后）。与安装侧一致 fail-soft，绝不阻断卸载。
            FireLua(luaBefore, ScriptHooks.OnBeforeUninstall, outcome);

            bool allOk = true;
            for (int i = manifest.Steps.Count - 1; i >= 0; i--) // 逆序：后安装的先卸载
            {
                UninstallManifest.UninstallStep s = manifest.Steps[i];
                PlanAction a = new PlanAction();
                a.Id = "un-" + i;
                a.Action = s.RollbackAction;
                a.IdempotencyKey = "un:" + s.SourceActionId;
                foreach (KeyValuePair<string, string> kv in s.Args) a.Args[kv.Key] = kv.Value;

                ActionResult r = ExecuteOne(a, ctx);
                if (r.Success) outcome.Log.Add("已撤销 " + s.SourceActionId + "：" + r.Message);
                else { outcome.Log.Add("撤销失败 " + s.SourceActionId + "：" + r.Message); allOk = false; }
            }

            // 卸载后钩子：失败只记日志（撤销已完成，不回滚）
            FireUninstallHooks(manifest.AfterHooks, HookPoints.AfterUninstall, ctx, outcome);
            // L3：Lua on_after_uninstall（命令式钩子之后，撤销已完成）。fail-soft。
            FireLua(luaAfter, ScriptHooks.OnAfterUninstall, outcome);
            outcome.Success = allOk;
            outcome.StepCount = manifest.Steps.Count;
            return outcome;
        }

        /// <summary>执行一组卸载钩子，返回是否全部可继续。</summary>
        private bool FireUninstallHooks(List<UninstallManifest.UninstallHook> hooks, string point,
            InstallContext ctx, UninstallOutcome outcome)
        {
            bool allOk = true;
            if (hooks == null) return true;
            foreach (UninstallManifest.UninstallHook uh in hooks)
            {
                PlanHook h = new PlanHook();
                h.Id = uh.Id; h.Point = point; h.Command = uh.Command; h.ContinueOnError = uh.ContinueOnError; h.TimeoutMs = uh.TimeoutMs;
                HookResult r;
                try { r = _hooks.Execute(h, ctx); }
                catch (Exception ex) { r = new HookResult(false, "异常：" + ex.Message); }
                if (r.Success) outcome.Log.Add("钩子 " + uh.Id + " [" + point + "] " + r.Message);
                else
                {
                    outcome.Log.Add("钩子 " + uh.Id + " [" + point + "] 失败：" + r.Message);
                    if (!uh.ContinueOnError) allOk = false;
                }
            }
            return allOk;
        }

        /// <summary>L3：调用卸载器注入的 Lua 钩子；异常/跑飞只记日志，绝不影响卸载结果。</summary>
        private static void FireLua(Action<string> fire, string hook, UninstallOutcome outcome)
        {
            if (fire == null) return;
            try { fire(hook); }
            catch (Exception ex) { outcome.Log.Add("Lua 钩子 " + hook + " 异常：" + ex.Message); }
        }

        private ActionResult ExecuteOne(PlanAction a, InstallContext ctx)
        {
            // 直接查询注册的执行器：TransactionRunner 暴露 TryGetExecutor
            IActionExecutor exec;
            if (!_executors.TryGetExecutor(a.Action, out exec))
                return ActionResult.Fail("缺少执行器：" + a.Action);
            try { return exec.Execute(a, ctx); }
            catch (Exception ex) { return ActionResult.Fail("异常：" + ex.Message); }
        }
    }

    public sealed class UninstallOutcome
    {
        public bool Success { get; set; }
        public int StepCount { get; set; }
        public string Error { get; set; }
        /// <summary>
        /// 细分原因码（InstallErrorCodes：1201 清单空 / 1202 卸载钩子失败；成功/部分失败为 0）。
        /// 与进程退出码（ExitCodes）区分；卸载壳把它写进日志供文档对照表检索。
        /// </summary>
        public int ErrorCode { get; set; }
        public List<string> Log { get; set; }
        public UninstallOutcome() { Log = new List<string>(); }
    }
}
