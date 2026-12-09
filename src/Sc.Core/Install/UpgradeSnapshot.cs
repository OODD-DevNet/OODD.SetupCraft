using System;
using System.IO;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// v1.3.2：升级原子性的目录级快照地基。
    ///
    /// 思路：升级前把旧安装目录整体（含 setupcraft-uninstall.json 旧清单）用 Directory.Move
    /// 原子移到兄弟备份目录；升级成功 Commit=删备份，失败 Rollback=删半装新目录 + 原子移回。
    /// 同盘 Directory.Move 是原子操作，不涉及逐文件复制，因此"中途崩溃"只会留下完整备份，
    /// 重启后 HasBackup=true 即可 Rollback 恢复到升级前状态（跨进程原子性）。
    ///
    /// 边界：
    /// - 全新安装（installDir 不存在）→ Create 返回 NoSnapshot，无需备份。
    /// - 残留备份（上次崩溃留下）→ Create 先清理再建（旧备份已过时）。
    /// - Rollback 时半装目录占用/删除失败 → 返回 Failed 并带原因（不吞），调用方决定提示。
    ///
    /// 纯逻辑（net40，System.IO），不引用运行时/UI，可单测。真实 installDir 由调用方传入。
    /// </summary>
    public static class UpgradeSnapshot
    {
        /// <summary>备份目录后缀（附加在安装目录全名之后，兄弟目录）。</summary>
        public const string BackupSuffix = ".oodd-upgrade-bak";

        public enum Outcome
        {
            Created,      // 备份已建
            NoSnapshot,   // 旧目录不存在（全新安装），无需备份
            Restored,     // 已回滚还原
            Committed,    // 备份已丢弃
            None,         // 无备份可操作
            Failed        // 操作失败（见 Detail）
        }

        public sealed class Result
        {
            public Outcome Status { get; set; }
            public string BackupPath { get; set; }
            public string Detail { get; set; }
        }

        /// <summary>由安装目录推算备份目录路径。</summary>
        public static string BackupPathOf(string installDir)
        {
            if (string.IsNullOrEmpty(installDir)) return null;
            return installDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + BackupSuffix;
        }

        /// <summary>
        /// 升级前建快照：把旧安装目录原子移到备份目录。旧目录不存在=全新安装，无需备份。
        /// </summary>
        public static Result Create(string installDir)
        {
            Result r = new Result();
            r.BackupPath = BackupPathOf(installDir);
            if (string.IsNullOrEmpty(installDir) || string.IsNullOrEmpty(r.BackupPath))
            {
                r.Status = Outcome.Failed;
                r.Detail = "安装目录为空";
                return r;
            }
            try
            {
                if (!Directory.Exists(installDir))
                {
                    r.Status = Outcome.NoSnapshot;
                    r.Detail = "旧安装目录不存在（全新安装）";
                    return r;
                }
                // 残留备份先清理：上次崩溃留下的备份已过时，以本次升级前状态为准。
                if (Directory.Exists(r.BackupPath)) SafeDelete(r.BackupPath);
                Directory.Move(installDir, r.BackupPath);
                r.Status = Outcome.Created;
                r.Detail = "已备份旧安装目录：" + r.BackupPath;
            }
            catch (Exception ex)
            {
                r.Status = Outcome.Failed;
                r.Detail = "建快照失败：" + ex.Message;
            }
            return r;
        }

        /// <summary>
        /// 升级成功：丢弃备份（旧版本不再需要）。备份不存在=幂等成功。
        /// </summary>
        public static Result Commit(string installDir)
        {
            Result r = new Result();
            r.BackupPath = BackupPathOf(installDir);
            try
            {
                if (!Directory.Exists(r.BackupPath))
                {
                    r.Status = Outcome.None;
                    r.Detail = "无备份可提交";
                    return r;
                }
                SafeDelete(r.BackupPath);
                r.Status = Outcome.Committed;
                r.Detail = "已丢弃升级备份";
            }
            catch (Exception ex)
            {
                r.Status = Outcome.Failed;
                r.Detail = "提交（删备份）失败：" + ex.Message;
            }
            return r;
        }

        /// <summary>
        /// 升级失败：删掉半装的新目录，把备份原子移回原位（旧文件 + 旧清单一起恢复）。
        /// 备份不存在=None（无需回滚）。installDir 不存在时直接移回。
        /// </summary>
        public static Result Rollback(string installDir)
        {
            Result r = new Result();
            r.BackupPath = BackupPathOf(installDir);
            try
            {
                if (!Directory.Exists(r.BackupPath))
                {
                    r.Status = Outcome.None;
                    r.Detail = "无备份可回滚";
                    return r;
                }
                if (Directory.Exists(installDir)) SafeDelete(installDir);
                Directory.Move(r.BackupPath, installDir);
                r.Status = Outcome.Restored;
                r.Detail = "已恢复到升级前状态：" + installDir;
            }
            catch (Exception ex)
            {
                r.Status = Outcome.Failed;
                r.Detail = "回滚失败：" + ex.Message + "（备份保留在 " + r.BackupPath + "，可人工恢复）";
            }
            return r;
        }

        /// <summary>是否存在残留升级备份（供跨进程恢复判定）。</summary>
        public static bool HasBackup(string installDir)
        {
            string p = BackupPathOf(installDir);
            return !string.IsNullOrEmpty(p) && Directory.Exists(p);
        }

        /// <summary>尽力删除目录（只读文件先去掉只读位）。抛出交由调用方处理。</summary>
        private static void SafeDelete(string dir)
        {
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(f, FileAttributes.Normal); }
                catch { /* 尽力而为 */ }
            }
            Directory.Delete(dir, true);
        }
    }
}
