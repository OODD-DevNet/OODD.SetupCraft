using System;
using System.IO;

namespace SetupCraft.Core.Install
{
    /// <summary>Issue #37：中断恢复接线（纯逻辑，net40）。
    /// Journal 必须落在跨重启稳定的位置（不能是每次新建的临时 workDir），
    /// 否则"重跑 setup.exe 续装"无从谈起。本类给出稳定路径解析与续装决策。
    /// </summary>
    public static class ResumeJournalPolicy
    {
        /// <summary>默认 journal 根目录名（相对用户 ApplicationData）。</summary>
        public const string AppDataSubDir = "OODDStudio\\SetupCraft\\journals";
        public const string JournalFileName = "install.journal.log";

        /// <summary>
        /// 由产品标识与基目录解析稳定 journal 路径。baseDir 为空时调用方应传用户数据目录；
        /// 纯函数不访问环境，便于测试注入临时目录。
        /// </summary>
        public static string ResolvePath(string productKey, string baseDir)
        {
            string root = baseDir ?? string.Empty;
            string file = "sc-" + SingleInstanceGuard.StableHash8(productKey) + "-" + JournalFileName;
            return Path.Combine(root, file);
        }

        public enum Decision
        {
            Fresh,   // 无残留 / 上次已提交 / 已回滚干净：全新安装（覆盖旧 journal）
            Resume   // 上次中途崩溃（有已完成幂等键、未提交未回滚）：断点续装
        }

        /// <summary>
        /// 根据 Journal.Inspect 状态决定续装还是全新安装。纯函数。
        /// - 不存在/未提交且无已完成键 → Fresh
        /// - 已提交（COMMIT）→ Fresh（上次成功，正常重开）
        /// - 最后阶段 ROLLBACK/FAIL → Fresh（已回滚或失败，干净重来）
        /// - 有已完成键且未提交 → Resume
        /// </summary>
        public static Decision Decide(Journal.JournalState state)
        {
            if (state == null || !state.Exists) return Decision.Fresh;
            if (state.Commited) return Decision.Fresh;
            string phase = state.Phase ?? string.Empty;
            if (string.Equals(phase, "ROLLBACK", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(phase, "FAIL", StringComparison.OrdinalIgnoreCase))
                return Decision.Fresh;
            if (state.CompletedKeys != null && state.CompletedKeys.Count > 0)
                return Decision.Resume;
            return Decision.Fresh;
        }

        /// <summary>异常 journal（篡改）时的策略：Fresh（安全重来，绝不带着脏链续装）。</summary>
        public const Decision DecisionOnTamper = Decision.Fresh;
    }
}
