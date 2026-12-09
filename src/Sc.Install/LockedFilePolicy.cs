using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using SetupCraft.Core.Install;

namespace SetupCraft.Install
{
    /// <summary>
    /// 占用文件处理策略（Issue #3）。当覆盖目标被进程占用时，按 onLocked 参数决定：
    ///   fail（默认，零回归）/ retry(N) / stopProcess(name) / pendingReboot。
    /// 进程操作通过可注入委托完成（便于测试不真杀进程）。net40 / C#5。
    /// </summary>
    public static class LockedFilePolicy
    {
        public const string Fail = "fail";
        public const string Retry = "retry";
        public const string StopProcess = "stopProcess";
        public const string PendingReboot = "pendingReboot";

        /// <summary>待重启替换登记表（ctx 键前缀），供完成页提示。</summary>
        public const string PendingRebootKey = "__pendingRebootFiles";

        /// <summary>进程停止委托；默认按进程名终止。测试可注入记录调用。</summary>
        public static Action<string> StopProcessByName = delegate(string name)
        {
            try
            {
                Process[] ps = Process.GetProcessesByName(name);
                foreach (Process p in ps)
                {
                    try { p.Kill(); }
                    catch (Exception) { /* 单个进程终止失败不影响其余 */ }
                }
            }
            catch (Exception) { }
        };

        /// <summary>
        /// 带占用策略的写盘：把 src 复制到 dst。返回 true=已写入，false=按 pendingReboot 跳过（登记待替换）。
        /// 占用判定：IOException / UnauthorizedAccessException 视为可能被占用。
        /// </summary>
        public static bool CopyWithPolicy(string src, string dst, string onLocked, int retryCount,
            int retryIntervalMs, string stopProcessName, InstallContext ctx, List<string> created)
        {
            string mode = string.IsNullOrEmpty(onLocked) ? Fail : onLocked;
            try
            {
                TryCopy(src, dst);
                created.Add(dst);
                return true;
            }
            catch (IOException)
            {
                return HandleLocked(src, dst, mode, retryCount, retryIntervalMs, stopProcessName, ctx, created);
            }
            catch (UnauthorizedAccessException)
            {
                return HandleLocked(src, dst, mode, retryCount, retryIntervalMs, stopProcessName, ctx, created);
            }
        }

        private static void TryCopy(string src, string dst)
        {
            File.Copy(src, dst, true);
        }

        private static bool HandleLocked(string src, string dst, string mode, int retryCount,
            int retryIntervalMs, string stopProcessName, InstallContext ctx, List<string> created)
        {
            if (string.Equals(mode, Retry, StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 0; i < retryCount; i++)
                {
                    if (retryIntervalMs > 0) Thread.Sleep(retryIntervalMs);
                    try { TryCopy(src, dst); created.Add(dst); return true; }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                throw new IOException("目标文件仍被占用，重试 " + retryCount + " 次后失败：" + dst);
            }
            if (string.Equals(mode, StopProcess, StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(stopProcessName)) StopProcessByName(stopProcessName);
                // Process.Kill() 是异步的：进程对象已报 HasExited 时，其持有的文件句柄
                // 可能尚未释放，立即 File.Copy 会再次 IOException 而假失败（真机 S09 实测）。
                // 短轮询等待句柄释放，上限 5 次 / 约 400ms；仍失败才报错。
                for (int i = 0; i < 5; i++)
                {
                    if (i > 0) Thread.Sleep(100);
                    try { TryCopy(src, dst); created.Add(dst); return true; }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                throw new IOException("终止占用进程后仍无法覆盖：" + dst);
            }
            if (string.Equals(mode, PendingReboot, StringComparison.OrdinalIgnoreCase))
            {
                // 登记待重启替换（src→dst），本次跳过不回滚、不失败。
                string entry = src + "=>" + dst;
                string existing = ctx == null ? null : ctx.Get(PendingRebootKey, null);
                if (ctx != null)
                    ctx.Set(PendingRebootKey, string.IsNullOrEmpty(existing) ? entry : existing + ";" + entry);
                return false;
            }
            // fail（默认）：原样抛出
            throw new IOException("目标文件被占用：" + dst);
        }

        /// <summary>读取待重启替换清单（供完成页提示）。</summary>
        public static string[] GetPendingReboot(InstallContext ctx)
        {
            string raw = ctx == null ? null : ctx.Get(PendingRebootKey, null);
            if (string.IsNullOrEmpty(raw)) return new string[0];
            return raw.Split(';');
        }
    }
}
