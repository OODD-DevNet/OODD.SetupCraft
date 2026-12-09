using System;
using System.Collections.Generic;

namespace SetupCraft.Install
{
    /// <summary>
    /// 环境变量写入模式（Issue #9）：set（整体覆盖，默认零回归）/ append / prepend。
    /// 追加时按分隔符去重，避免重复安装导致 PATH 膨胀。纯逻辑、无系统副作用，便于单测。
    /// net40 / C#5。
    /// </summary>
    public static class EnvVarPolicy
    {
        public const string ModeSet = "set";
        public const string ModeAppend = "append";
        public const string ModePrepend = "prepend";
        internal const string AbsentMarker = "\0<absent>";

        /// <summary>
        /// 计算写入后的值。oldValue 为 null 或 AbsentMarker 表示变量原本不存在。
        /// </summary>
        public static string Combine(string oldValue, string newValue, string mode, string separator, bool dedupe)
        {
            string m = string.IsNullOrEmpty(mode) ? ModeSet : mode.ToLowerInvariant();
            string sep = string.IsNullOrEmpty(separator) ? ";" : separator;
            if (m == ModeSet) return newValue ?? string.Empty;
            if (string.IsNullOrEmpty(oldValue) || oldValue == AbsentMarker) return newValue ?? string.Empty;
            if (string.IsNullOrEmpty(newValue)) return oldValue;

            List<string> parts = Split(oldValue, sep);
            List<string> incoming = Split(newValue, sep);
            if (dedupe)
            {
                // 目标：先移除 incoming 中已存在的同名项，再按模式合并（保证幂等，重复安装不膨胀）。
                RemoveAll(parts, incoming);
                RemoveDuplicates(incoming);
            }
            if (m == ModePrepend)
            {
                incoming.AddRange(parts);
                parts = incoming;
            }
            else // append
            {
                parts.AddRange(incoming);
            }
            return string.Join(sep, parts.ToArray());
        }

        private static List<string> Split(string value, string separator)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(value)) return result;
            string[] raw = value.Split(new string[] { separator }, StringSplitOptions.None);
            foreach (string s in raw)
                if (!string.IsNullOrEmpty(s)) result.Add(s);
            return result;
        }

        private static void RemoveAll(List<string> target, List<string> values)
        {
            for (int i = target.Count - 1; i >= 0; i--)
            {
                foreach (string v in values)
                    if (string.Equals(target[i], v, StringComparison.OrdinalIgnoreCase))
                    { target.RemoveAt(i); break; }
            }
        }

        private static void RemoveDuplicates(List<string> values)
        {
            for (int i = values.Count - 1; i >= 0; i--)
            {
                for (int j = i - 1; j >= 0; j--)
                {
                    if (string.Equals(values[i], values[j], StringComparison.OrdinalIgnoreCase))
                    { values.RemoveAt(i); break; }
                }
            }
        }
    }

    /// <summary>
    /// run 动作成功退出码判定（Issue #22）：successCodes 为逗号分隔的退出码白名单，
    /// 默认 "0"。3010（ERROR_SUCCESS_REBOOT_REQUIRED）等可显式加入视为成功。纯逻辑便于单测。
    /// </summary>
    public static class RunExitCodePolicy
    {
        public const string DefaultSuccessCodes = "0";

        public static bool IsSuccess(int exitCode, string successCodes)
        {
            string spec = string.IsNullOrEmpty(successCodes) ? DefaultSuccessCodes : successCodes;
            string[] parts = spec.Split(',');
            foreach (string p in parts)
            {
                int code;
                if (int.TryParse(p.Trim(), out code) && code == exitCode) return true;
            }
            return false;
        }

        /// <summary>把 successCodes 解析为稳定排序的整数集合（去重），用于规范日志/校验。</summary>
        public static int[] Parse(string successCodes)
        {
            string spec = string.IsNullOrEmpty(successCodes) ? DefaultSuccessCodes : successCodes;
            List<int> codes = new List<int>();
            foreach (string p in spec.Split(','))
            {
                int code;
                if (int.TryParse(p.Trim(), out code) && !codes.Contains(code)) codes.Add(code);
            }
            codes.Sort();
            return codes.ToArray();
        }
    }
}
