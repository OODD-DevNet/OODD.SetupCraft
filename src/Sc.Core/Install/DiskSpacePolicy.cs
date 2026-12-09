using System;
using System.IO;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// 磁盘空间预检（Issue #6）：解压/安装前按载荷大小 × 安全系数检查目标盘可用空间。
    /// 纯逻辑（所需字节 + 可用字节 → 是否足够 + 可读提示）， DriveInfo 读取可在调用方完成，
    /// 便于单测（注入 availableBytes）。net40 / C#5。
    /// </summary>
    public static class DiskSpacePolicy
    {
        /// <summary>安全系数：载荷解压后按 2 倍估算（临时文件 + 解压膨胀）。</summary>
        public const double SafetyFactor = 2.0;

        public sealed class CheckResult
        {
            public bool Enough;
            public long RequiredBytes;
            public long AvailableBytes;
            public string Message;
        }

        public static CheckResult Check(long payloadBytes, long availableBytes)
        {
            long required = (long)Math.Ceiling(payloadBytes * SafetyFactor);
            CheckResult r = new CheckResult();
            r.RequiredBytes = required;
            r.AvailableBytes = availableBytes;
            r.Enough = availableBytes >= required;
            r.Message = r.Enough
                ? "磁盘空间充足（需要约 " + FormatBytes(required) + "，可用 " + FormatBytes(availableBytes) + "）"
                : "磁盘空间不足：安装需要约 " + FormatBytes(required) + "，但目标盘仅剩 " + FormatBytes(availableBytes) + "。请清理后重试。";
            return r;
        }

        /// <summary>读取目标路径所在盘的可用字节（不存在时用最近的存在父目录）。</summary>
        public static long AvailableFreeBytes(string targetPath)
        {
            try
            {
                string p = targetPath;
                while (!string.IsNullOrEmpty(p) && !Directory.Exists(p))
                {
                    string parent = Path.GetDirectoryName(p);
                    if (string.Equals(parent, p, StringComparison.Ordinal)) break;
                    p = parent;
                }
                if (string.IsNullOrEmpty(p) || !Directory.Exists(p))
                    p = Path.GetPathRoot(Path.GetFullPath(targetPath));
                if (string.IsNullOrEmpty(p)) return 0;
                DriveInfo drive = new DriveInfo(p);
                return drive.AvailableFreeSpace;
            }
            catch (Exception) { return -1; } // -1 = 无法判定（调用方应宽容放行，不误拦）
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 0) return "未知";
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("F1") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024)).ToString("F1") + " MB";
            return (bytes / (1024.0 * 1024 * 1024)).ToString("F1") + " GB";
        }
    }
}
