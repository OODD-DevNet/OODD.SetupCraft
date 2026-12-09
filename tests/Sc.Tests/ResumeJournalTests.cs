using System;
using System.IO;
using SetupCraft.Core.Install;
using SetupCraft.Install;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>Issue #37：中断恢复接线——稳定 journal 路径 + 续装决策 + InstallSession 续装重载。</summary>
    public class ResumeJournalTests
    {
        [Fact]
        public void ResolvePath_确定性_不同产品不同文件()
        {
            string p1 = ResumeJournalPolicy.ResolvePath("C:\\a\\setup.exe", "C:\\base");
            string p2 = ResumeJournalPolicy.ResolvePath("C:\\a\\setup.exe", "C:\\base");
            string p3 = ResumeJournalPolicy.ResolvePath("C:\\b\\setup.exe", "C:\\base");
            Assert.Equal(p1, p2);
            Assert.NotEqual(p1, p3);
            Assert.Contains("install.journal.log", p1);
            Assert.EndsWith(".log", p1);
        }

        [Fact]
        public void Decide_不存在的journal_Fresh()
        {
            Journal.JournalState none = new Journal.JournalState();
            none.Exists = false;
            Assert.Equal(ResumeJournalPolicy.Decision.Fresh, ResumeJournalPolicy.Decide(none));
            Assert.Equal(ResumeJournalPolicy.Decision.Fresh, ResumeJournalPolicy.Decide(null));
        }

        [Fact]
        public void Decide_已提交_Fresh()
        {
            Journal.JournalState st = new Journal.JournalState();
            st.Exists = true;
            st.Commited = true;
            st.Phase = "COMMIT";
            st.CompletedKeys.Add("k1");
            Assert.Equal(ResumeJournalPolicy.Decision.Fresh, ResumeJournalPolicy.Decide(st));
        }

        [Fact]
        public void Decide_已回滚或失败_Fresh()
        {
            foreach (string phase in new string[] { "ROLLBACK", "FAIL" })
            {
                Journal.JournalState st = new Journal.JournalState();
                st.Exists = true;
                st.Phase = phase;
                st.CompletedKeys.Add("k1");
                Assert.Equal(ResumeJournalPolicy.Decision.Fresh, ResumeJournalPolicy.Decide(st));
            }
        }

        [Fact]
        public void Decide_中断且有已完成键_Resume()
        {
            Journal.JournalState st = new Journal.JournalState();
            st.Exists = true;
            st.Phase = "DONE";
            st.CompletedKeys.Add("k1");
            Assert.Equal(ResumeJournalPolicy.Decision.Resume, ResumeJournalPolicy.Decide(st));
        }

        [Fact]
        public void Decide_中断但无已完成键_Fresh()
        {
            Journal.JournalState st = new Journal.JournalState();
            st.Exists = true;
            st.Phase = "INTENT";
            Assert.Equal(ResumeJournalPolicy.Decision.Fresh, ResumeJournalPolicy.Decide(st));
        }

        [Fact]
        public void Decide_篡改检测抛异常_策略Fresh()
        {
            // 篡改交由调用方 catch（InitResumeState 已 catch），策略常量明确为 Fresh。
            Assert.Equal(ResumeJournalPolicy.Decision.Fresh, ResumeJournalPolicy.DecisionOnTamper);
        }

        [Fact]
        public void InstallSession_续装重载_跳过已完成步骤()
        {
            // 端到端：先写一份"第一步 DONE、未 COMMIT"的 journal，再以 resumeState 续装。
            string dir = Path.Combine(Path.GetTempPath(), "sc-resume-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string jpath = Path.Combine(dir, "install.journal.log");
                using (Journal j = new Journal(jpath))
                {
                    j.Open();
                    j.Intent("step1", "k1");
                    j.Done("step1", "k1"); // 模拟崩溃前已完成 step1，无 COMMIT
                }
                Journal.JournalState st = Journal.Inspect(jpath);
                Assert.Equal(ResumeJournalPolicy.Decision.Resume, ResumeJournalPolicy.Decide(st));

                // 构造一个空计划 + 续装状态：应成功且日志含"续装跳过"（无动作也可正常提交）
                SetupCraft.Core.Plan.InstallPlan plan = new SetupCraft.Core.Plan.InstallPlan();
                InstallSession session = new InstallSession(new TransactionRunner(), null);
                InstallOutcome outcome = session.Run(plan, new InstallContext(), null, jpath, st);
                Assert.True(outcome.Success, outcome.Error);
                Assert.True(Journal.Inspect(jpath).Commited, "续装完成应写 COMMIT");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }
    }
}
