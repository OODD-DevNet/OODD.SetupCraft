using System;
using System.Collections.Generic;

namespace SetupCraft.Studio.Project
{
    /// <summary>
    /// 动作阶段编排（Issue #2）：prepare（准备，如停服务）→ install（主安装，默认）→ finalize（收尾，如启动服务）。
    /// 编译期按此顺序稳定排序（同级保持原顺序），validate 报告阶段；不引入 dependsOn 环（V1 保持简单确定性）。
    /// 纯逻辑，net40 / C#5。
    /// </summary>
    public static class PhasePolicy
    {
        public const string Prepare = "prepare";
        public const string Install = "install";
        public const string Finalize = "finalize";

        private static readonly string[] Order = new string[] { Prepare, Install, Finalize };

        public static string Normalize(string phase)
        {
            if (string.IsNullOrEmpty(phase)) return Install;
            foreach (string p in Order)
                if (string.Equals(p, phase, StringComparison.OrdinalIgnoreCase)) return p;
            return Install; // 未知回退 install（零回归）
        }

        /// <summary>阶段排序权重（小者先执行）。未知阶段按 install 处理。</summary>
        public static int Rank(string phase)
        {
            string p = Normalize(phase);
            for (int i = 0; i < Order.Length; i++)
                if (Order[i] == p) return i;
            return 1;
        }

        public static bool IsValid(string phase)
        {
            return !string.IsNullOrEmpty(phase) && Normalize(phase) == phase.ToLowerInvariant();
        }

        public static string[] All { get { return (string[])Order.Clone(); } }

        /// <summary>稳定排序：先按阶段 rank，同级保持输入顺序。</summary>
        public static List<T> StableSort<T>(List<T> items, Func<T, string> phaseOf)
        {
            List<T> result = new List<T>();
            for (int r = 0; r < Order.Length; r++)
                foreach (T item in items)
                    if (Rank(phaseOf(item)) == r) result.Add(item);
            return result;
        }
    }
}
