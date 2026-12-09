using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace SetupCraft.Install
{
    /// <summary>
    /// 卸载器自删除（Issue #31）：运行中的 uninstall.exe 无法删除自身，
    /// 方案是写一个临时 .cmd：等待当前进程退出后删除自身文件与（可选）空的安装目录。
    /// 命令生成为纯函数（可单测），触发用 Process.Start。net40 / C#5。
    /// </summary>
    public static class SelfDeleteHelper
    {
        /// <summary>生成自删除 .cmd 内容。exePath=要删除的正在运行的 exe；dirToRemove=可选空目录。</summary>
        public static string BuildScript(string exePath, string dirToRemove)
        {
            return BuildScript(exePath, dirToRemove, null);
        }

        /// <summary>
        /// 生成自删除 .cmd（含额外文件，如卸载器随包依赖 DLL）。extraFiles=null 时行为同两参重载。
        /// </summary>
        public static string BuildScript(string exePath, string dirToRemove, System.Collections.Generic.IEnumerable<string> extraFiles)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("ping -n 2 127.0.0.1 >nul"); // 约 1 秒，等宿主进程退出
            if (!string.IsNullOrEmpty(exePath))
                sb.AppendLine("del /f /q \"" + exePath + "\" >nul 2>&1");
            if (extraFiles != null)
                foreach (string f in extraFiles)
                    if (!string.IsNullOrEmpty(f))
                        sb.AppendLine("del /f /q \"" + f + "\" >nul 2>&1");
            if (!string.IsNullOrEmpty(dirToRemove))
            {
                sb.AppendLine("rmdir /q \"" + dirToRemove + "\" >nul 2>&1");
            }
            sb.AppendLine("del /f /q \"%~f0\" >nul 2>&1"); // 删自身
            return sb.ToString();
        }

        /// <summary>
        /// 生成 PowerShell 自删脚本内容（纯函数，可单测）。
        /// v1.1：改用 PowerShell 而非 .cmd——.cmd 走系统 ANSI 代码页，中文路径下
        /// del "C:\...\安装测试\..." 因编码不匹配删不掉（真机 S11 验证抓到）。
        /// PowerShell 用 Unicode 字符串，中文路径安全。
        /// </summary>
        public static string BuildPsScript(string exePath, string dirToRemove, System.Collections.Generic.IEnumerable<string> extraFiles)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Start-Sleep -Seconds 1"); // 等宿主进程退出
            if (!string.IsNullOrEmpty(exePath))
                sb.AppendLine("Remove-Item -LiteralPath '" + EscapePs(exePath) + "' -Force -ErrorAction SilentlyContinue");
            if (extraFiles != null)
                foreach (string f in extraFiles)
                    if (!string.IsNullOrEmpty(f))
                        sb.AppendLine("Remove-Item -LiteralPath '" + EscapePs(f) + "' -Force -ErrorAction SilentlyContinue");
            if (!string.IsNullOrEmpty(dirToRemove))
                sb.AppendLine("Remove-Item -LiteralPath '" + EscapePs(dirToRemove) + "' -Recurse -Force -ErrorAction SilentlyContinue");
            return sb.ToString();
        }

        /// <summary>PowerShell 单引号字符串转义：单引号翻倍。</summary>
        private static string EscapePs(string s) { return s.Replace("'", "''"); }

        /// <summary>写 .cmd 并启动（隐藏窗口），返回脚本路径（null=失败）。</summary>
        public static string Schedule(string exePath, string dirToRemove)
        {
            return Schedule(exePath, dirToRemove, null);
        }

        /// <summary>
        /// 用 powershell -EncodedCommand 启动自删（含额外文件）。Base64 编码绕开文件编码与命令行转义，
        /// 中文/空格路径安全。返回编码后的命令串（null=失败）。
        /// </summary>
        public static string Schedule(string exePath, string dirToRemove, System.Collections.Generic.IEnumerable<string> extraFiles)
        {
            try
            {
                string ps = BuildPsScript(exePath, dirToRemove, extraFiles);
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(ps));
                ProcessStartInfo psi = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + encoded);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
                return encoded;
            }
            catch (Exception) { return null; }
        }
    }
}
