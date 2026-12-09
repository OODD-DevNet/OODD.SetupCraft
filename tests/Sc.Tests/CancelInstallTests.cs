using System;
using System.Collections.Generic;
using System.IO;
using SetupCraft.Core.Install;
using SetupCraft.Core.Plan;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>Issue #45：协作式安装取消——令牌幂等 + 事务安全点停止并回滚 + 退出码 1602。</summary>
    public class CancelInstallTests
    {
        [Fact]
        public void Token_请求幂等_重置可恢复()
        {
            InstallCancellationToken t = new InstallCancellationToken();
            Assert.False(t.IsCancellationRequested);
            t.RequestCancel();
            t.RequestCancel(); // 幂等
            Assert.True(t.IsCancellationRequested);
            t.Reset();
            Assert.False(t.IsCancellationRequested);
        }

        [Fact]
        public void Transaction_取消后停止后续动作并回滚()
        {
            InstallCancellationToken token = new InstallCancellationToken();
            CancellingExecutor exec = new CancellingExecutor(token);
            TransactionRunner runner = new TransactionRunner();
            runner.Register(exec);
            runner.AttachCancellation(token);

            PlanAction a1 = Action("step1", "k1");
            a1.Rollback = Action("rollback1", "rb:k1");
            PlanAction a2 = Action("step2", "k2");
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(a1);
            plan.Actions.Add(a2);
            plan.Seal();

            string jpath = Path.Combine(Path.GetTempPath(), "sc-cancel-" + Guid.NewGuid().ToString("N") + ".log");
            try
            {
                InstallOutcome outcome;
                using (Journal j = new Journal(jpath))
                    outcome = runner.Execute(plan, j, new InstallContext());

                Assert.True(outcome.Cancelled, "应标记为用户取消");
                Assert.False(outcome.Success);
                Assert.Equal(InstallErrorCodes.UserCancelled, outcome.ErrorCode);
                Assert.Equal(ExitCodes.UserCancelled, outcome.ToExitCode());
                Assert.False(exec.Executed.Contains("step2"));    // 后续动作未执行
                Assert.True(exec.Executed.Contains("rollback1")); // 已执行动作被回滚
                Assert.False(Journal.Inspect(jpath).Commited, "取消不写 COMMIT");
            }
            finally { try { File.Delete(jpath); } catch (Exception) { } }
        }

        [Fact]
        public void Transaction_无令牌_零行为变更()
        {
            RecorderExecutor exec = new RecorderExecutor();
            TransactionRunner runner = new TransactionRunner();
            runner.Register(exec);
            // 不 AttachCancellation：行为与历史一致，全部动作执行并提交
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(Action("step1", "k1"));
            plan.Actions.Add(Action("step2", "k2"));
            plan.Seal();
            string jpath = Path.Combine(Path.GetTempPath(), "sc-nocancel-" + Guid.NewGuid().ToString("N") + ".log");
            try
            {
                InstallOutcome outcome;
                using (Journal j = new Journal(jpath))
                    outcome = runner.Execute(plan, j, new InstallContext());
                Assert.True(outcome.Success);
                Assert.False(outcome.Cancelled);
                Assert.Equal(2, exec.Executed.Count);
                Assert.True(Journal.Inspect(jpath).Commited);
            }
            finally { try { File.Delete(jpath); } catch (Exception) { } }
        }

        private static PlanAction Action(string id, string key)
        {
            PlanAction a = new PlanAction();
            a.Id = id;
            a.Action = "test"; // 单执行器处理 step1/step2/rollback，按 action.Id 区分
            a.IdempotencyKey = key;
            return a;
        }

        /// <summary>执行 step1 时请求取消；step2 不应被执行。</summary>
        private sealed class CancellingExecutor : IActionExecutor
        {
            private readonly InstallCancellationToken _token;
            public readonly List<string> Executed = new List<string>();
            public CancellingExecutor(InstallCancellationToken token) { _token = token; }
            public string ActionId { get { return "test"; } }
            public ActionResult Execute(PlanAction action, InstallContext ctx)
            {
                Executed.Add(action.Id);
                if (action.Id == "step1") _token.RequestCancel();
                return ActionResult.Ok("ok");
            }
        }

        private sealed class RecorderExecutor : IActionExecutor
        {
            public readonly List<string> Executed = new List<string>();
            public string ActionId { get { return "test"; } }
            public ActionResult Execute(PlanAction action, InstallContext ctx)
            {
                Executed.Add(action.Id);
                return ActionResult.Ok("ok");
            }
        }
    }
}
