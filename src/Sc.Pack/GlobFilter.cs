using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace SetupCraft.Pack
{
    /// <summary>
    /// 载荷 include/exclude 通配过滤（Issue #33）。规则对相对路径（正斜杠归一化）匹配：
    ///   *.pdb          匹配任意目录下扩展名为 .pdb 的文件（basename 匹配）
    ///   **/obj/**      匹配任意深度的 obj 目录下的文件
    ///   config/*.json  匹配 config 目录下的一层 .json
    ///   dir/**         匹配 dir 下所有文件
    /// include 为空 = 全收；exclude 命中任一 = 剔除（exclude 优先）。net40 / C#5。
    /// </summary>
    public static class GlobFilter
    {
        /// <summary>相对路径归一化：反斜杠转正斜杠、去前导 ./。</summary>
        public static string Normalize(string rel)
        {
            string s = (rel ?? string.Empty).Replace('\\', '/');
            while (s.StartsWith("./", StringComparison.Ordinal)) s = s.Substring(2);
            return s;
        }

        /// <summary>判断相对路径是否应纳入载荷。null/空规则 = 全收（零回归）。</summary>
        public static bool Include(string rel, IList<string> include, IList<string> exclude)
        {
            string path = Normalize(rel);
            if (exclude != null)
                foreach (string pattern in exclude)
                    if (Match(path, pattern)) return false; // exclude 优先
            if (include == null || include.Count == 0) return true;
            foreach (string pattern in include)
                if (Match(path, pattern)) return true;
            return false;
        }

        /// <summary>把 glob 转成正则：* 不跨目录、** 跨目录，? 单字符。</summary>
        public static bool Match(string path, string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return false;
            string p = Normalize(pattern);
            // 若 pattern 不含 '/'（如 *.pdb），匹配 basename（任意目录）。
            bool basenameOnly = p.IndexOf('/') < 0;
            string target = basenameOnly ? Path.GetFileName(path.Replace('/', '\\')) : path;
            string regex = "^" + GlobToRegex(p) + "$";
            try { return Regex.IsMatch(target, regex, RegexOptions.IgnoreCase); }
            catch (ArgumentException) { return false; }
        }

        private static string GlobToRegex(string glob)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < glob.Length; i++)
            {
                char c = glob[i];
                if (c == '*')
                {
                    if (i + 1 < glob.Length && glob[i + 1] == '*')
                    {
                        // "**/" 可匹配零个或多个目录层级
                        if (i + 2 < glob.Length && glob[i + 2] == '/')
                        {
                            sb.Append("(?:.*/)?");
                            i += 2;
                        }
                        else { sb.Append(".*"); i++; }
                    }
                    else sb.Append("[^/]*");
                }
                else if (c == '?') sb.Append("[^/]");
                else sb.Append(Regex.Escape(c.ToString()));
            }
            return sb.ToString();
        }
    }
}
