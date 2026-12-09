using System;
using System.IO;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// 安装目录语义：用户选择的是“父目录”，真正的 InstallDir 仍按工程默认目录名落到子目录。
    /// 纯函数、net40/C#5，无 UI 依赖；供页面回写与宿主默认值共用。
    /// </summary>
    public static class InstallPathPolicy
    {
        /// <summary>
        /// 把目录选择框得到的父目录解析为最终安装目录。
        /// 末段已等于默认目录名时幂等返回，避免连续浏览/回写造成重复追加。
        /// hint 与 appName 都为空时不追加，尊重用户显式输入的完整路径。
        /// </summary>
        public static string ResolveInstallDir(string picked, string hint, string appName)
        {
            return ResolveInstallDir(picked, hint, appName, true);
        }

        /// <summary>
        /// append=false 时用户选到的目录原样返回（尊重显式选择，不再追加任何子目录名）。
        /// Studio 工程「选择父目录后自动追加默认目录名」开关经 MANIFEST → Launcher 上下文传到这里。
        /// </summary>
        public static string ResolveInstallDir(string picked, string hint, string appName, bool append)
        {
            string path = picked == null ? string.Empty : picked.Trim();
            if (path.Length == 0) return path;
            if (!append) return path;

            string leaf = string.IsNullOrEmpty(hint) ? appName : hint;
            if (string.IsNullOrEmpty(leaf)) return path;

            // 目录名字段即使被误填成路径，也只取最后一段，越界输入不得改写盘符。
            leaf = leaf.Trim().Replace('/', '\\');
            int slash = leaf.LastIndexOf('\\');
            if (slash >= 0) leaf = leaf.Substring(slash + 1);
            if (leaf.Length == 0) return path;

            string root;
            try { root = Path.GetPathRoot(path) ?? string.Empty; }
            catch { root = string.Empty; }
            string basePath = TrimSeparatorsKeepRoot(path, root);

            string name;
            try { name = Path.GetFileName(basePath.TrimEnd('\\', '/')); }
            catch { name = string.Empty; }
            if (string.Equals(name, leaf, StringComparison.OrdinalIgnoreCase)) return basePath;

            try { return Path.Combine(basePath, leaf); }
            catch { return path; }
        }

        private static string TrimSeparatorsKeepRoot(string path, string root)
        {
            string p = path;
            while (p.Length > root.Length && (p[p.Length - 1] == '\\' || p[p.Length - 1] == '/'))
                p = p.Substring(0, p.Length - 1);
            return p;
        }
    }
}
