using System;
using System.Diagnostics;
using System.IO;

namespace SetupCraft.Pack
{
    /// <summary>
    /// 文件覆盖策略（Issue #43）。决定源文件内容是否应写入目标路径。
    /// 纯逻辑、无副作用，供 CopyFiles（磁盘源）与 PayloadStreamer（流式源）两条写盘路径共用，
    /// 保证"验证路径 = 实际路径"。net40 / C#5 语法。
    ///
    /// 策略取值：
    ///   always（默认，零回归）/ skipIfExists / ifNewer（比较 LastWriteTimeUtc）
    ///   / ifNewerVersion（比较 PE 文件版本，非 PE 回退 ifNewer）。
    /// </summary>
    public static class OverwritePolicy
    {
        public const string Always = "always";
        public const string SkipIfExists = "skipIfExists";
        public const string IfNewer = "ifNewer";
        public const string IfNewerVersion = "ifNewerVersion";

        /// <summary>规范化策略名；未知/空值一律回退 always（零回归）。</summary>
        public static string Normalize(string policy)
        {
            if (string.IsNullOrEmpty(policy)) return Always;
            if (string.Equals(policy, SkipIfExists, StringComparison.OrdinalIgnoreCase)) return SkipIfExists;
            if (string.Equals(policy, IfNewer, StringComparison.OrdinalIgnoreCase)) return IfNewer;
            if (string.Equals(policy, IfNewerVersion, StringComparison.OrdinalIgnoreCase)) return IfNewerVersion;
            return Always;
        }

        /// <summary>
        /// 磁盘源 → 目标的覆盖决策。sourcePath 必须存在（供时间/版本比较）。
        /// </summary>
        public static bool ShouldWrite(string policy, string sourcePath, string destPath)
        {
            string p = Normalize(policy);
            if (p == Always) return true;
            if (!File.Exists(destPath)) return true;
            if (p == SkipIfExists) return false;
            if (p == IfNewer) return IsNewer(sourcePath, destPath);
            if (p == IfNewerVersion)
            {
                int cmp = CompareFileVersion(sourcePath, destPath);
                if (cmp != 0) return cmp > 0; // 版本高者胜；版本相同/不可比回退时间
                return IsNewer(sourcePath, destPath);
            }
            return true;
        }

        /// <summary>
        /// 流式源的覆盖决策：包内条目没有时间戳/版本信息，故仅 always 与 skipIfExists 可精确判定；
        /// ifNewer / ifNewerVersion 无源可比，保守回退为"目标存在即跳过"（避免用旧数据覆盖用户改过的文件）。
        /// </summary>
        public static bool ShouldWriteStream(string policy, string destPath)
        {
            string p = Normalize(policy);
            if (p == Always) return true;
            if (!File.Exists(destPath)) return true;
            // skipIfExists / ifNewer / ifNewerVersion 在流式路径下统一"目标存在则跳过"
            return false;
        }

        private static bool IsNewer(string sourcePath, string destPath)
        {
            try
            {
                if (!File.Exists(sourcePath)) return true;
                return File.GetLastWriteTimeUtc(sourcePath) > File.GetLastWriteTimeUtc(destPath);
            }
            catch (Exception) { return true; } // 无法判定时间时按覆盖处理（保持旧行为）
        }

        /// <summary>返回 1=src 新版本 / -1=dst 新版本 / 0=相同或不可比。</summary>
        private static int CompareFileVersion(string sourcePath, string destPath)
        {
            try
            {
                FileVersionInfo sv = FileVersionInfo.GetVersionInfo(sourcePath);
                FileVersionInfo dv = FileVersionInfo.GetVersionInfo(destPath);
                Version a = ParseVersion(sv.FileVersion);
                Version b = ParseVersion(dv.FileVersion);
                if (a == null || b == null) return 0;
                return a.CompareTo(b);
            }
            catch (Exception) { return 0; }
        }

        private static Version ParseVersion(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string[] parts = text.Split('.');
            int[] nums = new int[4];
            for (int i = 0; i < 4; i++)
            {
                int v = 0;
                if (i < parts.Length) int.TryParse(parts[i], out v);
                nums[i] = v < 0 ? 0 : v;
            }
            try { return new Version(nums[0], nums[1], nums[2], nums[3]); }
            catch (Exception) { return null; }
        }
    }
}
