using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// Issue #40：长路径工具。net40 默认 MAX_PATH=260；本工具提供 \\?\ 前缀封装与构建期长度校验。
    /// 真正生效需目标机 Win10 1607+ 且 LongPathsEnabled=1，或前缀路径（前缀路径不依赖该开关）。
    /// 纯逻辑便于单测。
    /// </summary>
    public static class LongPathUtil
    {
        public const int MaxPath = 260;

        /// <summary>为绝对路径加 \\?\ 前缀（已是前缀则原样）。注意前缀路径必须用绝对路径且用反斜杠。</summary>
        public static string EnsureExtended(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return fullPath;
            if (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal)) return fullPath;
            string p = fullPath.Replace('/', '\\');
            if (p.StartsWith(@"\\", StringComparison.Ordinal))
                return @"\\?\UNC\" + p.Substring(2); // 网络路径 UNC 形式
            if (p.Length >= 2 && p[1] == ':')
                return @"\\?\" + p;
            return p;
        }

        /// <summary>检查路径是否超过 MAX_PATH（用于构建期警告）。</summary>
        public static bool IsTooLong(string fullPath)
        {
            return !string.IsNullOrEmpty(fullPath) && fullPath.Length > MaxPath;
        }
    }

    /// <summary>
    /// Issue #38：最低系统要求求值。纯逻辑，基于 InstallContext.SystemFacts 的 os/arch 值。
    /// </summary>
    public static class SystemRequirementPolicy
    {
        /// <summary>比较 Windows 版本号（取 major.minor）。不满足返回 false。</summary>
        public static bool IsOsAtLeast(string currentOsVersion, string minOsVersion)
        {
            if (string.IsNullOrEmpty(minOsVersion)) return true; // 未声明=不限制
            Version cur = ParseVersion(currentOsVersion);
            Version min = ParseVersion(minOsVersion);
            if (cur == null || min == null) return true; // 无法判定不阻断
            return cur >= min;
        }

        /// <summary>架构是否在允许列表。allowed 为空=不限制。</summary>
        public static bool IsArchAllowed(string currentArch, IList<string> allowed)
        {
            if (allowed == null || allowed.Count == 0) return true;
            foreach (string a in allowed)
                if (string.Equals(a, currentArch, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static Version ParseVersion(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            int major, minor;
            MatchDigits(s, out major, out minor);
            if (major < 0) return null;
            try { return new Version(major, minor < 0 ? 0 : minor); }
            catch (Exception) { return null; }
        }

        private static void MatchDigits(string s, out int major, out int minor)
        {
            major = -1; minor = -1;
            // 只解析开头形如 "10.0" / "6.1" 的数字，忽略 "windows 10" 等前缀中的非数字
            System.Text.RegularExpressions.Match m =
                System.Text.RegularExpressions.Regex.Match(s, @"(\d+)(?:\.(\d+))?");
            if (!m.Success) return;
            int.TryParse(m.Groups[1].Value, out major);
            if (m.Groups[2].Success) int.TryParse(m.Groups[2].Value, out minor);
        }
    }

    /// <summary>
    /// Issue #10：安装后逐文件 SHA-256 清单。生成与校验同一实现，保证"清单=真相"。
    /// 纯逻辑（文件路径+摘要），net40 自带 SHA256。
    /// </summary>
    public static class InstallManifestSha
    {
        /// <summary>为文件集合生成清单文本：每行 "sha256 相对路径"（相对 root）。</summary>
        public static string Build(IEnumerable<string> files, string root)
        {
            StringBuilder sb = new StringBuilder();
            string normRoot = string.IsNullOrEmpty(root) ? string.Empty : Path.GetFullPath(root);
            foreach (string f in files)
            {
                if (string.IsNullOrEmpty(f) || !File.Exists(f)) continue;
                string rel = f;
                if (!string.IsNullOrEmpty(normRoot))
                {
                    string full = Path.GetFullPath(f);
                    if (full.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase) && full.Length > normRoot.Length)
                        rel = full.Substring(normRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }
                string hash = ComputeSha256(f);
                sb.Append(hash).Append("  ").Append(rel.Replace('\\', '/')).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>校验清单：返回不匹配/缺失的文件相对路径列表（空=全部一致）。</summary>
        public static List<string> Verify(string manifestText, string root)
        {
            List<string> bad = new List<string>();
            if (string.IsNullOrEmpty(manifestText)) return bad;
            foreach (string line in manifestText.Split('\n'))
            {
                string t = line.TrimEnd('\r');
                if (t.Length < 66) continue;
                string expected = t.Substring(0, 64);
                string rel = t.Substring(66).Replace('/', Path.DirectorySeparatorChar);
                string full = Path.Combine(root ?? string.Empty, rel);
                if (!File.Exists(full) || !string.Equals(ComputeSha256(full), expected, StringComparison.OrdinalIgnoreCase))
                    bad.Add(rel);
            }
            return bad;
        }

        public static string ComputeSha256(string file)
        {
            using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder();
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
