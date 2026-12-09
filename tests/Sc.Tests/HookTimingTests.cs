using System;
using System.Collections.Generic;
using System.IO;
using SetupCraft.Core.Context;
using SetupCraft.Core.Install;
using SetupCraft.Core.Plan;
using SetupCraft.Install;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 钩子全时机失败语义回归（用户诉求"各时机钩子敢用"）：
    /// beforeStep/afterStep 失败中止并回滚、onFailure 触发边界、回滚钩子失败不阻断、
    /// afterInstall 失败只警告、ActionFilter 不匹配不触发。
    /// </summary>
    public class HookTimingTests
    {
        // ---- helpers ----

        private sealed class TrackEnv : IActionEnvironment2
        {
            public readonly List<string> Calls = new List<string>();
            public int LastTimeoutMs = -1;
            public bool OptionsPathUsed = false;
            public bool SimulateTimeout = false;
            public ProcessRunResult RunProcess(string file, string arguments, string workingDir)
            { Calls.Add("RUN:" + file + " " + arguments); return new ProcessRunResult(0, "ok"); }
            public ProcessRunResult RunProcess(ProcessRunOptions options)
            {
                OptionsPathUsed = true;
                LastTimeoutMs = options.TimeoutMs;
                ProcessRunResult r = new ProcessRunResult(0, options.File + " " + options.Arguments);
                r.TimedOut = SimulateTimeout;
                if (SimulateTimeout) r.ExitCode = ProcessRunOptions.TimeoutExitCode;
                return r;
            }
            public void SetRegistryValue(string path, string name, string value) { Calls.Add("SETREG:" + path); }
            public void DeleteRegistryValue(string path, string name, bool throwOnMissing) { Calls.Add("DELREG:" + path); }
            public void DeleteRegistryKey(string path) { Calls.Add("DELKEY:" + path); }
        }

        // 执行 "Run" 动作，可让指定动作 id 失败。
        private sealed class TrackRunExecutor : IActionExecutor
        {
            private readonly TrackEnv _env;
            private readonly HashSet<string> _failIds;
            public TrackRunExecutor(TrackEnv env, params string[] failIds)
            { _env = env; _failIds = new HashSet<string>(failIds ?? new string[0]); }
            public string ActionId { get { return "Run"; } }
            public ActionResult Execute(PlanAction action, InstallContext ctx)
            {
                string cmd = action.Arg("command", "");
                if (_failIds.Contains(action.Id)) return ActionResult.Fail("forced-fail");
                _env.Calls.Add(cmd);
                return ActionResult.Ok("ok");
            }
        }

        private sealed class UndoExecutor : IActionExecutor
        {
            private readonly TrackEnv _env;
            public UndoExecutor(TrackEnv env) { _env = env; }
            public string ActionId { get { return "UndoRun"; } }
            public ActionResult Execute(PlanAction action, InstallContext ctx)
            { _env.Calls.Add("UNDO:" + action.Arg("command", "")); return ActionResult.Ok("undo"); }
        }

        // 按 point 选择性失败的钩子执行器，记录所有触发。
        private sealed class SelectiveHook : IHookExecutor
        {
            public readonly List<string> Fired = new List<string>();
            private readonly HashSet<string> _failPoints;
            public SelectiveHook(params string[] failPoints)
            { _failPoints = new HashSet<string>(failPoints ?? new string[0]); }
            public HookResult Execute(PlanHook hook, InstallContext ctx)
            {
                Fired.Add(hook.Point + ":" + hook.Id);
                if (_failPoints.Contains(hook.Point)) return new HookResult(false, hook.Point + "-fail");
                return new HookResult(true, "ok");
            }
        }

        private static PlanAction Step(string id)
        {
            PlanAction a = new PlanAction();
            a.Id = id; a.Action = "Run";
            a.Args["command"] = "tool-" + id;
            a.Rollback = new PlanAction();
            a.Rollback.Id = "rb-" + id; a.Rollback.Action = "UndoRun";
            a.Rollback.Args["command"] = "undo-" + id;
            return a;
        }

        private static PlanHook H(string id, string point, bool cont = false, string filter = "")
        {
            return new PlanHook
            {
                Id = id, Point = point, Command = "cmd " + id,
                ContinueOnError = cont, ActionFilter = filter
            };
        }

        private static InstallOutcome Run(InstallPlan plan, IHookExecutor hooks, TrackEnv env, params string[] failActionIds)
        {
            TransactionRunner runner = new TransactionRunner();
            runner.Register(new TrackRunExecutor(env, failActionIds));
            runner.Register(new UndoExecutor(env));
            if (hooks != null) runner.OnHookExecutor(hooks);
            string dir = Path.Combine(Path.GetTempPath(), "sc-ht-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                using (Journal j = new Journal(Path.Combine(dir, "j.log")))
                    return runner.Execute(plan, j, new InstallContext());
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        // ---- tests ----

        [Fact]
        public void BeforeStepHookFailure_RollsBack_AndFiresOnFailure()
        {
            SelectiveHook hooks = new SelectiveHook(HookPoints.BeforeStep);
            TrackEnv env = new TrackEnv();
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(Step("s1"));
            plan.Actions.Add(Step("s2"));
            plan.Hooks.Add(H("pre", HookPoints.BeforeStep, filter: "s1")); // 只在 s1 前失败
            plan.Hooks.Add(H("fail", HookPoints.OnFailure));
            plan.Hooks.Add(H("rbBefore", HookPoints.BeforeRollback));
            plan.Hooks.Add(H("rbAfter", HookPoints.AfterRollback));
            plan.Seal();

            InstallOutcome o = Run(plan, hooks, env);
            Assert.False(o.Success);
            Assert.Equal(InstallErrorCodes.BeforeStepHookFailed, o.ErrorCode);
            Assert.Equal("RolledBack", o.State);
            Assert.Contains("beforeStep:pre", hooks.Fired);
            Assert.Contains("onFailure:fail", hooks.Fired); // beforeStep 失败应触发 onFailure
            Assert.Contains("beforeRollback:rbBefore", hooks.Fired);
            Assert.Contains("afterRollback:rbAfter", hooks.Fired);
            Assert.Empty(env.Calls); // 前置钩子失败时动作一个都不应执行
        }

        [Fact]
        public void AfterStepHookFailure_RollsBackCompletedActions()
        {
            SelectiveHook hooks = new SelectiveHook(HookPoints.AfterStep);
            TrackEnv env = new TrackEnv();
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(Step("s1"));
            plan.Actions.Add(Step("s2"));
            plan.Hooks.Add(H("post", HookPoints.AfterStep, filter: "s1")); // s1 完成后失败
            plan.Seal();

            InstallOutcome o = Run(plan, hooks, env);
            Assert.False(o.Success);
            Assert.Equal(InstallErrorCodes.AfterStepHookFailed, o.ErrorCode);
            Assert.Contains("afterStep:post", hooks.Fired);
            Assert.Contains("tool-s1", env.Calls); // s1 动作本身已执行
            Assert.DoesNotContain("tool-s2", env.Calls); // s1 后钩子失败，s2 不应执行
            // afterStep 钩子在 journal.Done 之前：该步未标记完成 → 不进回滚列表 → 无 UNDO。
            Assert.DoesNotContain("UNDO:undo-s1", env.Calls);
        }

        [Fact]
        public void ActionFailure_FiresOnFailure()
        {
            SelectiveHook hooks = new SelectiveHook();
            TrackEnv env = new TrackEnv();
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(Step("s1"));
            plan.Hooks.Add(H("fail", HookPoints.OnFailure));
            plan.Seal();

            InstallOutcome o = Run(plan, hooks, env, "s1");
            Assert.False(o.Success);
            Assert.Equal(InstallErrorCodes.ActionFailed, o.ErrorCode);
            Assert.Contains("onFailure:fail", hooks.Fired); // 动作失败应触发 onFailure
        }

        [Fact]
        public void RollbackHookFailure_DoesNotBlockRollback()
        {
            // 回滚钩子失败（beforeRollback/afterRollback）不应阻断回滚动作执行。
            SelectiveHook hooks = new SelectiveHook(HookPoints.BeforeRollback, HookPoints.AfterRollback);
            TrackEnv env = new TrackEnv();
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(Step("s1"));
            plan.Actions.Add(Step("s2"));
            plan.Hooks.Add(H("rbB", HookPoints.BeforeRollback));
            plan.Hooks.Add(H("rbA", HookPoints.AfterRollback));
            plan.Seal();

            InstallOutcome o = Run(plan, hooks, env, "s2"); // s2 失败 → 回滚 s1
            Assert.False(o.Success);
            Assert.Contains("beforeRollback:rbB", hooks.Fired);
            Assert.Contains("afterRollback:rbA", hooks.Fired);
            Assert.Contains("UNDO:undo-s1", env.Calls); // 回滚钩子失败不应阻断逆动作
        }

        [Fact]
        public void AfterInstallHookFailure_OnlyWarns_InstallStillSucceeds()
        {
            SelectiveHook hooks = new SelectiveHook(HookPoints.AfterInstall);
            TrackEnv env = new TrackEnv();
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(Step("s1"));
            plan.Hooks.Add(H("post", HookPoints.AfterInstall));
            plan.Seal();

            InstallOutcome o = Run(plan, hooks, env);
            Assert.True(o.Success, "afterInstall 失败不应改变安装成功结果");
            Assert.Equal("Committed", o.State);
            Assert.Contains("afterInstall:post", hooks.Fired);
            Assert.Contains("警告：安装后钩子失败", string.Join("\n", o.Log));
        }

        [Fact]
        public void OnFailure_NotFired_WhenBeforeInstallFails()
        {
            // 边界：beforeInstall 失败是"动作前中止"，设计上不触发 onFailure（无需清理）。
            SelectiveHook hooks = new SelectiveHook(HookPoints.BeforeInstall);
            TrackEnv env = new TrackEnv();
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(Step("s1"));
            plan.Hooks.Add(H("pre", HookPoints.BeforeInstall));
            plan.Hooks.Add(H("fail", HookPoints.OnFailure));
            plan.Seal();

            InstallOutcome o = Run(plan, hooks, env);
            Assert.False(o.Success);
            Assert.Equal(InstallErrorCodes.BeforeHookFailed, o.ErrorCode);
            Assert.Contains("beforeInstall:pre", hooks.Fired);
            Assert.DoesNotContain("onFailure:fail", hooks.Fired);
        }

        [Fact]
        public void HookCommand_VariableExpanded_AtCompileTime()
        {
            // 钩子命令里的 {InstallDir} 等占位符必须在编译期展开（与动作一样），
            // 否则卸载/运行清单里会残留未解析占位符。
            ManifestInput m = new ManifestInput();
            m.Variables["InstallDir"] = @"C:\Apps\Demo";
            HookDef h = new HookDef();
            h.Id = "h"; h.Point = HookPoints.BeforeInstall;
            h.Command = "cmd.exe /c echo {InstallDir}";
            m.Hooks.Add(h);

            InstallPlan plan = new PlanCompiler().Compile(m, new InstallContext());
            Assert.Single(plan.Hooks);
            Assert.Equal("cmd.exe /c echo C:\\Apps\\Demo", plan.Hooks[0].Command);
            Assert.DoesNotContain("{InstallDir}", plan.Hooks[0].Command);
        }

        [Fact]
        public void HookWithUnresolvedPlaceholder_RecordsWarning()
        {
            ManifestInput m = new ManifestInput();
            HookDef h = new HookDef();
            h.Id = "h"; h.Point = HookPoints.BeforeInstall;
            h.Command = "echo {UnknownVar}";
            m.Hooks.Add(h);
            InstallPlan plan = new PlanCompiler().Compile(m, new InstallContext());
            Assert.Contains(plan.Warnings, w => w.Contains("未解析占位符"));
        }

        [Fact]
        public void HookActionFilter_NonMatchingAction_DoesNotFire()
        {
            SelectiveHook hooks = new SelectiveHook();
            TrackEnv env = new TrackEnv();
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(Step("s1"));
            plan.Hooks.Add(H("filtered", HookPoints.BeforeStep, filter: "someOtherAction"));
            plan.Seal();

            InstallOutcome o = Run(plan, hooks, env);
            Assert.True(o.Success);
            Assert.DoesNotContain("beforeStep:filtered", hooks.Fired); // ActionFilter 不匹配时钩子不应触发
        }

        // ---- configurable hook timeout ----

        [Fact]
        public void HookTimeout_DefaultZero_UsesNoTimeoutPath()
        {
            // 默认 TimeoutMs=0：走普通 RunProcess（不限时），兼容数分钟长命令，零行为变化。
            TrackEnv env = new TrackEnv();
            RunHookExecutor exec = new RunHookExecutor(env);
            PlanHook h = H("h", HookPoints.BeforeInstall); // TimeoutMs 默认 0
            HookResult r = exec.Execute(h, new InstallContext());
            Assert.True(r.Success, r.Message);
            Assert.False(env.OptionsPathUsed); // 未走带超时的 IActionEnvironment2 路径
            Assert.Contains("RUN:", env.Calls[0]);
        }

        [Fact]
        public void HookTimeout_Configured_PassesTimeoutToEnv2()
        {
            // 配置 TimeoutMs=1500：走 IActionEnvironment2 带超时路径，超时值透传。
            TrackEnv env = new TrackEnv();
            RunHookExecutor exec = new RunHookExecutor(env);
            PlanHook h = H("h", HookPoints.BeforeInstall);
            h.TimeoutMs = 1500;
            HookResult r = exec.Execute(h, new InstallContext());
            Assert.True(r.Success, r.Message);
            Assert.True(env.OptionsPathUsed);
            Assert.Equal(1500, env.LastTimeoutMs);
        }

        [Fact]
        public void HookTimeout_OnTimeout_ReturnsFailure()
        {
            // 钩子超时：RunHookExecutor 把 TimedOut 转成 HookResult(false,...)，按 ContinueOnError 决定中止。
            TrackEnv env = new TrackEnv { SimulateTimeout = true };
            RunHookExecutor exec = new RunHookExecutor(env);
            PlanHook h = H("h", HookPoints.BeforeInstall);
            h.TimeoutMs = 500;
            HookResult r = exec.Execute(h, new InstallContext());
            Assert.False(r.Success);
            Assert.Contains("超时", r.Message);
            Assert.Contains("500", r.Message);
        }

        [Fact]
        public void HookTimeout_SurvivesProjectJsonRoundTrip()
        {
            StudioProject p = new StudioProject();
            HookDef h = new HookDef { Id = "h", Point = HookPoints.BeforeInstall, Command = "echo x", TimeoutMs = 3200 };
            p.Hooks.Add(h);
            string json = ProjectSerializer.Serialize(p);
            StudioProject p2 = ProjectSerializer.Deserialize(json);
            Assert.Single(p2.Hooks);
            Assert.Equal(3200, p2.Hooks[0].TimeoutMs);
        }
    }
}
