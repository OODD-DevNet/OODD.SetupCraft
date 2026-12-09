using System;
using System.Collections.Generic;
using System.IO;

namespace SetupCraft.Studio.Project
{
    /// <summary>载荷源路径归一化与去重，供 Studio 面板和新建向导共用。</summary>
    public static class PayloadSourcePaths
    {
        public static int AddDistinct(ICollection<string> target, IEnumerable<string> candidates)
        {
            if (target == null || candidates == null) return 0;
            HashSet<string> known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string existing in target)
            {
                string normalized = Normalize(existing);
                if (normalized != null) known.Add(normalized);
            }

            int added = 0;
            foreach (string raw in candidates)
            {
                string path = Normalize(raw);
                if (path == null || !known.Add(path)) continue;
                target.Add(path);
                added++;
            }
            return added;
        }

        public static string Normalize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string text = raw.Trim().Trim('"');
            string full;
            try { full = Path.GetFullPath(text); }
            catch { return null; }
            if (!File.Exists(full) && !Directory.Exists(full)) return null;
            if (full.Length > 3 && (full.EndsWith("\\", StringComparison.Ordinal) || full.EndsWith("/", StringComparison.Ordinal)))
                full = full.TrimEnd('\\', '/');
            return full;
        }
    }
}
