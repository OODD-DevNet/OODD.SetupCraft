using System;
using System.Collections.Generic;
using System.Text;

namespace SetupCraft.Core.Install
{
    /// <summary>一段工程脚本：逻辑名 + Lua 源码（与 setupcraft.json 一起往返，随包嵌入 SCRIPTS 区段）。</summary>
    public sealed class ScriptEntry
    {
        public string Name { get; set; }
        public string Source { get; set; }
        /// <summary>单段脚本最长执行毫秒。0=用引擎默认（2000ms）；>0 覆盖。超时强制中断并只记日志，不中止安装。</summary>
        public int TimeoutMs { get; set; }
        /// <summary>单段脚本内存上限（MB）。0=用引擎默认（128MB）；>0 覆盖；&lt;0=不限。超限强制中断（soft limit，进程内托管堆增量检测）。</summary>
        public int MaxMemoryMb { get; set; }

        public ScriptEntry()
        {
            Name = string.Empty;
            Source = string.Empty;
            TimeoutMs = 0;
            MaxMemoryMb = 0;
        }
    }

    /// <summary>Lua 脚本护栏默认值（用户可在每段脚本覆盖）。</summary>
    public static class ScriptLimits
    {
        public const int DefaultTimeoutMs = 2000;
        public const int DefaultMaxMemoryMb = 128;
    }

    /// <summary>脚本钩子名常量：宿主在这些时机调用脚本导出的同名函数。</summary>
    public static class ScriptHooks
    {
        public const string OnLoad = "on_load";
        public const string OnPage = "on_page";
        public const string OnBeforeInstall = "on_before_install";
        public const string OnAfterInstall = "on_after_install";
        // L3：卸载期钩子（卸载器在卸载前/后调用；旧脚本不定义这些函数则零影响）。
        public const string OnBeforeUninstall = "on_before_uninstall";
        public const string OnAfterUninstall = "on_after_uninstall";

        public static readonly string[] All = new string[]
        {
            OnLoad, OnPage, OnBeforeInstall, OnAfterInstall, OnBeforeUninstall, OnAfterUninstall
        };

        public static readonly string[] InstallHooks = new string[]
        {
            OnLoad, OnPage, OnBeforeInstall, OnAfterInstall
        };

        public static readonly string[] UninstallHooks = new string[]
        {
            OnBeforeUninstall, OnAfterUninstall
        };
    }

    /// <summary>
    /// L2：从 Lua 源码静态解析定义了哪些安装/卸载钩子函数（只认 function on_xxx( 形式）。
    /// 纯函数、零依赖，供 Studio 面板展示"脚本绑定了哪些事件"与测试使用；不执行脚本。
    /// </summary>
    public static class ScriptHookParser
    {
        public static List<string> Parse(string source)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(source)) return result;
            string code = StripComments(source);
            foreach (string hook in ScriptHooks.All)
            {
                if (Defines(code, hook) && !result.Contains(hook)) result.Add(hook);
            }
            return result;
        }

        /// <summary>去掉 Lua 行注释（-- 到行尾）与块注释（--[[ ... ]]），避免注释里的 function on_xxx 造成假绑定。</summary>
        private static string StripComments(string source)
        {
            StringBuilder sb = new StringBuilder(source.Length);
            int i = 0;
            while (i < source.Length)
            {
                if (source[i] == '-' && i + 1 < source.Length && source[i + 1] == '-')
                {
                    // 块注释 --[[ ... ]]（含 [=[ 形式简化处理：仅认 --[[）。
                    if (i + 3 < source.Length && source[i + 2] == '[' && source[i + 3] == '[')
                    {
                        int end = source.IndexOf("]]", i + 4, StringComparison.Ordinal);
                        i = end < 0 ? source.Length : end + 2;
                        continue;
                    }
                    // 行注释：跳到换行（保留换行以维持位置）。
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }
                sb.Append(source[i]);
                i++;
            }
            return sb.ToString();
        }

        private static bool Defines(string source, string hook)
        {
            int from = 0;
            while (from < source.Length)
            {
                int idx = source.IndexOf("function", from, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) return false;
                int p = idx + "function".Length;
                while (p < source.Length && char.IsWhiteSpace(source[p])) p++;
                if (p + hook.Length <= source.Length &&
                    string.Compare(source, p, hook, 0, hook.Length, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    int q = p + hook.Length;
                    while (q < source.Length && char.IsWhiteSpace(source[q])) q++;
                    if (q < source.Length && source[q] == '(') return true;
                }
                from = idx + 1;
            }
            return false;
        }
    }
}
