using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace SetupCraft.Install
{
    /// <summary>
    /// 执行器与"真实系统副作用"之间的边界（依赖倒置，便于测试与跨平台降级）。
    /// 服务注册(sc.exe)、文件关联(注册表)、Run(进程) 三类过去是占位 Ok+"手工步骤"，
    /// 现在通过本接口做实；测试注入 Fake 即可验证真实调用，不污染本机。
    /// net40、C#5 语法。
    /// </summary>
    public interface IActionEnvironment
    {
        ProcessRunResult RunProcess(string file, string arguments, string workingDir);
        void SetRegistryValue(string path, string name, string value);
        void DeleteRegistryValue(string path, string name, bool throwOnMissing);
        void DeleteRegistryKey(string path);
    }

    /// <summary>
    /// Issue #22：增强的进程执行接口。新增超时/窗口样式能力，独立成接口以免破坏既有 Fake 实现
    /// （仅 SystemActionEnvironment 实现；RunExecutor 用 `is` 检测后回退到 IActionEnvironment）。
    /// </summary>
    public interface IActionEnvironment2 : IActionEnvironment
    {
        ProcessRunResult RunProcess(ProcessRunOptions options);
    }

    /// <summary>一次外部进程调用的完整参数（Issue #22）。</summary>
    public sealed class ProcessRunOptions
    {
        public string File { get; set; }
        public string Arguments { get; set; }
        public string WorkingDir { get; set; }
        /// <summary>超时毫秒；0=不限。超时后 Kill 进程并返回专用退出码 -1073741510。</summary>
        public int TimeoutMs { get; set; }
        /// <summary>窗口样式：normal / hidden / minimized。默认 hidden（沿用旧 CreateNoWindow 行为）。</summary>
        public string WindowStyle { get; set; }
        public const int TimeoutExitCode = -1073741510;
    }

    /// <summary>一次外部进程调用的结果。</summary>
    public sealed class ProcessRunResult
    {
        public int ExitCode { get; set; }
        public string Output { get; set; }
        /// <summary>Issue #22：是否因超时被终止（供日志/回滚语义区分）。</summary>
        public bool TimedOut { get; set; }
        public ProcessRunResult(int exitCode, string output) { ExitCode = exitCode; Output = output ?? string.Empty; }
    }

    /// <summary>真实系统实现：进程 + 注册表（Windows）。非 Windows 上注册表操作安全跳过。</summary>
    public sealed class SystemActionEnvironment : IActionEnvironment2
    {
        public ProcessRunResult RunProcess(string file, string arguments, string workingDir)
        {
            ProcessRunOptions o = new ProcessRunOptions();
            o.File = file; o.Arguments = arguments; o.WorkingDir = workingDir;
            return RunProcess(o);
        }

        /// <summary>Issue #22：带超时/窗口样式的执行。超时 Kill 进程并标记 TimedOut。</summary>
        public ProcessRunResult RunProcess(ProcessRunOptions options)
        {
            ProcessStartInfo psi = new ProcessStartInfo(options.File, options.Arguments ?? string.Empty);
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            string style = options.WindowStyle;
            if (string.Equals(style, "normal", StringComparison.OrdinalIgnoreCase))
            {
                psi.CreateNoWindow = false;
                psi.WindowStyle = ProcessWindowStyle.Normal;
            }
            else if (string.Equals(style, "minimized", StringComparison.OrdinalIgnoreCase))
            {
                psi.CreateNoWindow = false;
                psi.WindowStyle = ProcessWindowStyle.Minimized;
            }
            else
            {
                psi.CreateNoWindow = true; // hidden（默认，零回归）
                psi.WindowStyle = ProcessWindowStyle.Hidden;
            }
            if (!string.IsNullOrEmpty(options.WorkingDir)) psi.WorkingDirectory = options.WorkingDir;
            using (Process p = Process.Start(psi))
            {
                bool timedOut = false;
                if (options.TimeoutMs > 0)
                {
                    if (!p.WaitForExit(options.TimeoutMs))
                    {
                        timedOut = true;
                        // Kill 整棵进程树：cmd /c ping 这类命令，p.Kill() 只杀 cmd，
                        // 子进程 ping 仍在跑且 cmd 的 WaitForExit 会被它拖住（真机实测卡满 20s）。
                        KillTree(p);
                        p.WaitForExit();
                    }
                }
                string outText = timedOut ? string.Empty : p.StandardOutput.ReadToEnd();
                string errText = timedOut ? string.Empty : p.StandardError.ReadToEnd();
                if (!timedOut) p.WaitForExit();
                string combined = string.IsNullOrEmpty(errText) ? outText : outText + Environment.NewLine + errText;
                ProcessRunResult r = new ProcessRunResult(
                    timedOut ? ProcessRunOptions.TimeoutExitCode : p.ExitCode, combined);
                r.TimedOut = timedOut;
                return r;
            }
        }

        /// <summary>超时终止：先 taskkill /T /F 杀整棵进程树（含 cmd 派生的子进程），再兜底 p.Kill()。</summary>
        private static void KillTree(Process p)
        {
            try
            {
                if (p == null || p.HasExited) return;
                ProcessStartInfo psi = new ProcessStartInfo("taskkill", "/PID " + p.Id.ToString() + " /T /F");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process killer = Process.Start(psi)) { try { killer.WaitForExit(2000); } catch { } }
            }
            catch (Exception) { /* taskkill 不可用则退回 p.Kill */ }
            try { if (!p.HasExited) p.Kill(); }
            catch (Exception) { }
        }

        public void SetRegistryValue(string path, string name, string value)
        {
            using (RegistryKey key = OpenOrCreate(path)) key.SetValue(name, value);
        }

        public void DeleteRegistryValue(string path, string name, bool throwOnMissing)
        {
            using (RegistryKey key = OpenOrCreate(path)) key.DeleteValue(name, throwOnMissing);
        }

        public void DeleteRegistryKey(string path)
        {
            RegistryKey parent = GetParent(path);
            if (parent == null) return;
            string child = GetLeaf(path);
            try { parent.DeleteSubKeyTree(child, false); }
            finally { parent.Close(); }
        }

        private static RegistryKey OpenOrCreate(string path)
        {
            RegistryKey root;
            string rest;
            Split(path, out root, out rest);
            return root.CreateSubKey(rest);
        }

        private static RegistryKey GetParent(string path)
        {
            RegistryKey root;
            string rest;
            Split(path, out root, out rest);
            int i = rest.LastIndexOf('\\');
            if (i < 0) return root; // 直接在根下：返回根键本身
            return root.OpenSubKey(rest.Substring(0, i), false);
        }

        private static string GetLeaf(string path)
        {
            int i = path.LastIndexOf('\\');
            return i < 0 ? path : path.Substring(i + 1);
        }

        private static void Split(string path, out RegistryKey root, out string rest)
        {
            if (path.StartsWith("HKLM\\", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("HKEY_LOCAL_MACHINE\\", StringComparison.OrdinalIgnoreCase))
            { root = Registry.LocalMachine; rest = path.Substring(path.IndexOf('\\') + 1); }
            else if (path.StartsWith("HKCU\\", StringComparison.OrdinalIgnoreCase) ||
                     path.StartsWith("HKEY_CURRENT_USER\\", StringComparison.OrdinalIgnoreCase))
            { root = Registry.CurrentUser; rest = path.Substring(path.IndexOf('\\') + 1); }
            else { root = Registry.CurrentUser; rest = path; }
        }
    }
}
