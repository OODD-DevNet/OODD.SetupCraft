using System;
using System.IO;

namespace SetupCraft.Studio.Project
{
    /// <summary>
    /// 提权策略与产物名模板（Issue #1 + #11）。纯逻辑、可单测。net40 / C#5。
    /// </summary>
    public static class ElevationPolicy
    {
        public const string AsInvoker = "asInvoker";
        public const string HighestAvailable = "highestAvailable";
        public const string RequireAdministrator = "requireAdministrator";

        public static bool IsValid(string mode)
        {
            return string.Equals(mode, AsInvoker, StringComparison.OrdinalIgnoreCase)
                || string.Equals(mode, HighestAvailable, StringComparison.OrdinalIgnoreCase)
                || string.Equals(mode, RequireAdministrator, StringComparison.OrdinalIgnoreCase);
        }

        public static string Normalize(string mode)
        {
            return IsValid(mode) ? mode : RequireAdministrator; // 空/非法回退默认（零回归）
        }

        /// <summary>该提权模式是否需要 UAC 提示（供构建报告/文档）。</summary>
        public static bool NeedsPrompt(string mode)
        {
            string m = Normalize(mode);
            return string.Equals(m, RequireAdministrator, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>产物文件名模板展开（Issue #11）：{AppName}/{AppVersion} 占位符 + 非法字符清理。</summary>
    public static class OutputNamePolicy
    {
        public static string Resolve(string template, string appName, string appVersion, string defaultName)
        {
            if (string.IsNullOrEmpty(template)) return defaultName;
            string s = template.Replace("{AppName}", appName ?? string.Empty)
                               .Replace("{AppVersion}", appVersion ?? string.Empty);
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (char c in invalid) s = s.Replace(c.ToString(), string.Empty);
            if (string.IsNullOrWhiteSpace(s)) return defaultName;
            if (!s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s += ".exe";
            return s;
        }
    }
}
