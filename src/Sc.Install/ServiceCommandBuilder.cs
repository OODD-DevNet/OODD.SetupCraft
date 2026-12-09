using System;
using System.IO;

namespace SetupCraft.Install
{
    /// <summary>
    /// sc.exe 服务命令构建（Issue #4）：failure actions（崩溃自动重启）、binPath 规范化、
    /// 服务账户 obj/password。纯逻辑、无系统副作用，便于单测命令串。
    /// net40 / C#5。
    /// </summary>
    public static class ServiceCommandBuilder
    {
        /// <summary>
        /// 构建 sc create 的 binPath 值：解析 {InstallDir} 占位后再绝对路径化（若文件存在），
        /// 并始终以引号包裹（sc.exe create 的 binPath 需要 quoting；保持与旧版 `binPath= "..."` 一致）。
        /// 注意 PlanCompiler 通常已展开变量，这里对残留占位与相对路径做兜底校正。
        /// </summary>
        public static string NormalizeBinPath(string imagePath, string installDir)
        {
            string p = imagePath ?? string.Empty;
            if (!string.IsNullOrEmpty(installDir))
                p = p.Replace("{InstallDir}", installDir).Replace("{installDir}", installDir);
            // 已经是带引号的完整路径则原样返回
            if (p.StartsWith("\"", StringComparison.Ordinal) && p.EndsWith("\"", StringComparison.Ordinal))
                return p;
            string normalized = p;
            try
            {
                if (!Path.IsPathRooted(p) && !string.IsNullOrEmpty(Directory.GetCurrentDirectory()))
                    normalized = Path.GetFullPath(p);
            }
            catch (Exception) { normalized = p; }
            return "\"" + normalized + "\"";
        }

        /// <summary>
        /// 构建 sc failure 命令参数串。返回 null 表示无需设置 failure actions。
        /// failureActions 形如 "restart/restart/restart" 或 "restart/30000/restart/60000/none"；
        /// failureResetSec 为重置周期（秒），failureRestartMs 为默认重启延迟（毫秒）。
        /// sc failure 语法：&lt;service&gt; reset= N actions= restart/MS/restart/MS/none。
        /// </summary>
        public static string BuildFailureArguments(string name, string failureActions, int failureResetSec, int failureRestartMs)
        {
            if (string.IsNullOrEmpty(failureActions)) return null;
            string actions = NormalizeActions(failureActions, failureRestartMs);
            if (string.IsNullOrEmpty(actions)) return null;
            string a = "failure \"" + name + "\"";
            if (failureResetSec > 0) a += " reset= " + failureResetSec;
            a += " actions= " + actions;
            return a;
        }

        /// <summary>把简写动作序列展开为 sc 需要的 action/ms 交替串。未知标记按 none 处理。</summary>
        internal static string NormalizeActions(string failureActions, int defaultRestartMs)
        {
            string[] tokens = failureActions.Split('/');
            System.Collections.Generic.List<string> parts = new System.Collections.Generic.List<string>();
            for (int i = 0; i < tokens.Length; i++)
            {
                string t = tokens[i].Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(t)) continue;
                if (t == "restart")
                {
                    string delay = defaultRestartMs.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    // 若紧随其后是纯数字（如 restart/30000），用它作为该次延迟并消费之。
                    if (i + 1 < tokens.Length)
                    {
                        int custom;
                        if (int.TryParse(tokens[i + 1].Trim(), out custom) && custom >= 0)
                        {
                            delay = custom.ToString(System.Globalization.CultureInfo.InvariantCulture);
                            i++;
                        }
                    }
                    parts.Add("restart");
                    parts.Add(delay);
                }
                else if (t == "none" || t == "run" || t == "reboot")
                {
                    parts.Add(t);
                }
            }
            return string.Join("/", parts.ToArray());
        }
    }
}
