using System;
using System.Collections.Generic;

namespace SetupCraft.Studio.Project
{
    /// <summary>
    /// Issue #32：按目标架构选择 payload 源。工程可声明 PayloadByArch={x64:dirA,x86:dirB}；
    /// 构建期给定目标 arch 解析出应打包的源列表。未命中该 arch 时回退通用 PayloadSources（零回归）。
    /// 纯逻辑，net40 / C#5。
    /// </summary>
    public static class ArchPayloadResolver
    {
        public static string NormalizeArch(string arch)
        {
            if (string.IsNullOrEmpty(arch)) return string.Empty;
            string a = arch.Trim().ToLowerInvariant();
            if (a == "amd64" || a == "x86_64" || a == "x64") return "x64";
            if (a == "x86" || a == "i386" || a == "i686" || a == "win32") return "x86";
            if (a == "arm64" || a == "aarch64") return "arm64";
            return a;
        }

        /// <summary>解析目标架构应选的 payload 源。返回 null 表示未声明架构映射（调用方用通用源）。</summary>
        public static List<string> Resolve(IDictionary<string, string> byArch, string targetArch)
        {
            if (byArch == null || byArch.Count == 0) return null;
            string arch = NormalizeArch(targetArch);
            string chosen = null;
            foreach (KeyValuePair<string, string> kv in byArch)
                if (string.Equals(NormalizeArch(kv.Key), arch, StringComparison.OrdinalIgnoreCase))
                { chosen = kv.Value; break; }
            if (string.IsNullOrEmpty(chosen)) return null;
            List<string> result = new List<string>();
            foreach (string p in chosen.Split(';'))
                if (!string.IsNullOrWhiteSpace(p)) result.Add(p.Trim());
            return result;
        }
    }
}
