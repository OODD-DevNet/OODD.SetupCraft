using System;
using System.Text;

namespace SetupCraft.Pack
{
    /// <summary>
    /// S10 提权三档：按档位改写 PE 内嵌 manifest 的 requestedExecutionLevel。
    /// 采用"等长字节替换"——原始 xmlns 中 level="requireAdministrator"（28 字节），
    /// 目标级别后补空格放在闭合引号之后（XML 元素内空白，完全合法），
    /// 保持字节长度与 PE 节表结构不变（不重算 checksum/资源表），零回归风险。
    /// 默认 requireAdministrator 档返回原字节引用（零改动）。
    /// </summary>
    public static class ManifestElevationPatcher
    {
        /// <summary>原始 manifest 中待替换的属性片段（ASCII 字节，长度固定）。</summary>
        public const string SourceFragment = "level=\"requireAdministrator\"";

        /// <summary>把档位名映射为 manifest level 属性值（与 ElevationPolicy 三档对齐）。</summary>
        public static string NormalizeLevel(string mode)
        {
            string m = (mode ?? string.Empty).Trim().ToLowerInvariant();
            if (m == "asinvoker") return "asInvoker";
            if (m == "highestavailable") return "highestAvailable";
            return "requireAdministrator"; // 默认/非法回退（零回归）
        }

        /// <summary>
        /// 生成等长替换片段：level="&lt;target&gt;" + 补足空格到 SourceFragment 长度。
        /// 空格放在闭合引号之后——XML 中元素内空白合法，loader 解析属性值精确无尾随空格。
        /// </summary>
        public static string ReplacementFragment(string mode)
        {
            string level = NormalizeLevel(mode);
            string s = "level=\"" + level + "\"";
            if (s.Length > SourceFragment.Length)
                throw new InvalidOperationException("manifest level fragment too long: " + level);
            return s + new string(' ', SourceFragment.Length - s.Length);
        }

        /// <summary>
        /// 对 PE 字节做等长替换。找不到片段（非 .NET PE / 无 manifest / 已换过）时返回原字节引用。
        /// 同时兼容 UTF-16 LE 编码的 manifest（按字节对插入 0x00），防御性。
        /// </summary>
        public static byte[] ApplyLevel(byte[] pe, string mode)
        {
            if (pe == null) return null;
            string src = SourceFragment;
            string dst = ReplacementFragment(mode);
            if (src == dst) return pe; // 默认档：零改动

            byte[] srcAscii = Encoding.ASCII.GetBytes(src);
            int idx = IndexOf(pe, srcAscii);
            if (idx < 0)
            {
                // UTF-16 LE variant
                byte[] srcUni = Encoding.Unicode.GetBytes(src);
                idx = IndexOf(pe, srcUni);
                if (idx >= 0)
                {
                    byte[] dstUni = Encoding.Unicode.GetBytes(dst);
                    Buffer.BlockCopy(dstUni, 0, pe, idx, dstUni.Length);
                    return pe;
                }
                return pe; // 找不到：原样返回（调用方写回文件无副作用）
            }

            byte[] dstAscii = Encoding.ASCII.GetBytes(dst);
            Buffer.BlockCopy(dstAscii, 0, pe, idx, dstAscii.Length);
            return pe;
        }

        /// <summary>
        /// 读回 PE 内的 level 值（供测试断言）。找不到返回空串。
        /// </summary>
        public static string ReadLevel(byte[] pe)
        {
            if (pe == null) return string.Empty;
            string s = Encoding.ASCII.GetString(pe);
            int i = s.IndexOf("level=\"", StringComparison.Ordinal);
            if (i < 0) return string.Empty;
            i += "level=\"".Length;
            int j = s.IndexOf('"', i);
            if (j <= i) return string.Empty;
            return s.Substring(i, j - i).Trim();
        }

        /// <summary>字节数组查找（简单 KMP 前缀，避免 LINQ 依赖）。</summary>
        private static int IndexOf(byte[] hay, byte[] needle)
        {
            if (hay == null || needle == null || needle.Length == 0 || hay.Length < needle.Length) return -1;
            for (int i = 0; i <= hay.Length - needle.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && hay[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }
    }
}
