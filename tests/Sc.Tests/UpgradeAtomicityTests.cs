using System;
using System.IO;
using SetupCraft.Core.Install;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// v1.3.2：升级原子性的目录快照地基测试。
    /// 覆盖：正常提交丢弃备份、失败回滚还原旧文件+旧清单、全新安装无需快照、
    /// 残留备份清理、跨进程恢复判定、幂等操作。全部用临时目录，无副作用。
    /// </summary>
    public class UpgradeAtomicityTests
    {
        private static string TempDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "sc-upgrade-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        private static void Write(string path, string content)
        {
            File.WriteAllText(path, content, new System.Text.UTF8Encoding(false));
        }

        [Fact]
        public void Create_BackupsOldDir_HasBackupTrue()
        {
            string root = TempDir();
            try
            {
                string install = Path.Combine(root, "app");
                Directory.CreateDirectory(install);
                Write(Path.Combine(install, "old.dll"), "OLD");
                Write(Path.Combine(install, "setupcraft-uninstall.json"), "{\"appVersion\":\"1.0\"}");

                UpgradeSnapshot.Result r = UpgradeSnapshot.Create(install);
                Assert.Equal(UpgradeSnapshot.Outcome.Created, r.Status);
                Assert.True(UpgradeSnapshot.HasBackup(install));
                Assert.False(Directory.Exists(install)); // 旧目录已移走
                Assert.True(File.Exists(Path.Combine(r.BackupPath, "old.dll")));
                Assert.True(File.Exists(Path.Combine(r.BackupPath, "setupcraft-uninstall.json")));
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void Commit_DiscardsBackup_OldVersionGone()
        {
            string root = TempDir();
            try
            {
                string install = Path.Combine(root, "app");
                Directory.CreateDirectory(install);
                Write(Path.Combine(install, "old.dll"), "OLD");
                UpgradeSnapshot.Create(install);
                string backup = UpgradeSnapshot.BackupPathOf(install);

                // 模拟新版安装
                Directory.CreateDirectory(install);
                Write(Path.Combine(install, "new.dll"), "NEW");

                UpgradeSnapshot.Result r = UpgradeSnapshot.Commit(install);
                Assert.Equal(UpgradeSnapshot.Outcome.Committed, r.Status);
                Assert.False(UpgradeSnapshot.HasBackup(install));
                Assert.True(File.Exists(Path.Combine(install, "new.dll")));
                Assert.False(File.Exists(Path.Combine(install, "old.dll")));
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void Rollback_RestoresOldFiles_AndUninstallManifest()
        {
            string root = TempDir();
            try
            {
                string install = Path.Combine(root, "app");
                Directory.CreateDirectory(install);
                Write(Path.Combine(install, "old.dll"), "OLD-DATA");
                Write(Path.Combine(install, "config.ini"), "old-config");
                Write(Path.Combine(install, "setupcraft-uninstall.json"), "{\"appVersion\":\"1.0\",\"steps\":[]}");
                UpgradeSnapshot.Create(install);

                // 模拟升级到一半失败：新目录含部分新文件
                Directory.CreateDirectory(install);
                Write(Path.Combine(install, "new.dll"), "PARTIAL-NEW");
                Write(Path.Combine(install, "config.ini"), "NEW-CONFIG"); // 覆盖了旧文件

                UpgradeSnapshot.Result r = UpgradeSnapshot.Rollback(install);
                Assert.Equal(UpgradeSnapshot.Outcome.Restored, r.Status);
                Assert.False(UpgradeSnapshot.HasBackup(install));
                // 旧文件回来了
                Assert.Equal("OLD-DATA", File.ReadAllText(Path.Combine(install, "old.dll")));
                Assert.Equal("old-config", File.ReadAllText(Path.Combine(install, "config.ini")));
                Assert.True(File.Exists(Path.Combine(install, "setupcraft-uninstall.json")));
                Assert.Contains("1.0", File.ReadAllText(Path.Combine(install, "setupcraft-uninstall.json")));
                // 半装新文件被清掉
                Assert.False(File.Exists(Path.Combine(install, "new.dll")));
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void Create_OnFreshInstall_ReturnsNoSnapshot()
        {
            string root = TempDir();
            try
            {
                string install = Path.Combine(root, "brand-new");
                UpgradeSnapshot.Result r = UpgradeSnapshot.Create(install);
                Assert.Equal(UpgradeSnapshot.Outcome.NoSnapshot, r.Status);
                Assert.False(UpgradeSnapshot.HasBackup(install));
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void Create_ClearsStaleBackup_FromPreviousCrash()
        {
            string root = TempDir();
            try
            {
                string install = Path.Combine(root, "app");
                string backup = UpgradeSnapshot.BackupPathOf(install);
                Directory.CreateDirectory(backup);
                Write(Path.Combine(backup, "stale.txt"), "STALE"); // 上次崩溃残留
                Directory.CreateDirectory(install);
                Write(Path.Combine(install, "current.dll"), "CURRENT");

                UpgradeSnapshot.Result r = UpgradeSnapshot.Create(install);
                Assert.Equal(UpgradeSnapshot.Outcome.Created, r.Status);
                Assert.False(File.Exists(Path.Combine(backup, "stale.txt"))); // 残留被清
                Assert.True(File.Exists(Path.Combine(backup, "current.dll"))); // 新备份就位
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void CommitAndRollback_WithoutBackup_AreIdempotentNone()
        {
            string root = TempDir();
            try
            {
                string install = Path.Combine(root, "app");
                Assert.Equal(UpgradeSnapshot.Outcome.None, UpgradeSnapshot.Commit(install).Status);
                Assert.Equal(UpgradeSnapshot.Outcome.None, UpgradeSnapshot.Rollback(install).Status);
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void BackupPathOf_NormalizesTrailingSeparator()
        {
            string a = UpgradeSnapshot.BackupPathOf("C:\\app\\");
            string b = UpgradeSnapshot.BackupPathOf("C:\\app");
            Assert.Equal(a, b);
            Assert.EndsWith(UpgradeSnapshot.BackupSuffix, a);
            Assert.Null(UpgradeSnapshot.BackupPathOf(null));
        }

        [Fact]
        public void Rollback_WhenNewDirMissing_StillRestoresFromBackup()
        {
            string root = TempDir();
            try
            {
                string install = Path.Combine(root, "app");
                Directory.CreateDirectory(install);
                Write(Path.Combine(install, "old.dll"), "OLD");
                UpgradeSnapshot.Create(install);
                // 升级失败且新目录根本没被创建
                Assert.False(Directory.Exists(install));
                UpgradeSnapshot.Result r = UpgradeSnapshot.Rollback(install);
                Assert.Equal(UpgradeSnapshot.Outcome.Restored, r.Status);
                Assert.Equal("OLD", File.ReadAllText(Path.Combine(install, "old.dll")));
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        // ---- 崩溃矩阵不变量：备份存在 ⟺ 该次 repair 从未 Commit ----

        [Fact]
        public void CrashInvariant_BackupExistsAfterCreate_BeforeCommit_MustHandleStaleFirst()
        {
            // Create 后未 Commit（模拟进程崩溃窗口）→ HasBackup=true。
            // 此时 RepairPlanner 必须返回 SnapshotStale（先处理残留），
            // 绝不能返回 SnapshotRepair（那会带着残留备份重装，甚至续装恢复旧版）。
            string root = TempDir();
            try
            {
                string install = Path.Combine(root, "app");
                Directory.CreateDirectory(install);
                Write(Path.Combine(install, "old.dll"), "OLD");
                Write(Path.Combine(install, "setupcraft-uninstall.json"), "{\"appVersion\":\"1.0\"}");
                Assert.Equal(UpgradeSnapshot.Outcome.Created, UpgradeSnapshot.Create(install).Status);
                Assert.True(UpgradeSnapshot.HasBackup(install)); // 崩溃窗口：备份在

                RepairPlanner.Mode mode = RepairPlanner.Decide(
                    InstallVersionAction.Repair, true, UpgradeSnapshot.HasBackup(install), false);
                Assert.Equal(RepairPlanner.Mode.SnapshotStale, mode);
                Assert.False(RepairPlanner.UsesSnapshot(mode)); // 不做"直接快照重装"
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void CrashInvariant_AfterCommit_NoBackup_NormalRepairResumes()
        {
            // Create→Commit 成功（备份消失）→ HasBackup=false。
            // 此时同版本 repair 应正常走 SnapshotRepair（干净状态），验证不变量的另一半。
            string root = TempDir();
            try
            {
                string install = Path.Combine(root, "app");
                Directory.CreateDirectory(install);
                Write(Path.Combine(install, "old.dll"), "OLD");
                UpgradeSnapshot.Create(install);
                Directory.CreateDirectory(install);
                Write(Path.Combine(install, "new.dll"), "NEW");
                Assert.Equal(UpgradeSnapshot.Outcome.Committed, UpgradeSnapshot.Commit(install).Status);
                Assert.False(UpgradeSnapshot.HasBackup(install)); // 提交后备份消失

                RepairPlanner.Mode mode = RepairPlanner.Decide(
                    InstallVersionAction.Repair, true, UpgradeSnapshot.HasBackup(install), false);
                Assert.Equal(RepairPlanner.Mode.SnapshotRepair, mode);
                Assert.True(RepairPlanner.UsesSnapshot(mode));
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void CrashInvariant_PendingJournal_AlwaysWinsOverBackupAndRepair()
        {
            // 最高优先级：未完成 journal 时，无论有无备份，都先续装（ResumeFirst），
            // 杜绝"续装成功却恢复旧版"或"带半装目录 repair"。
            Assert.Equal(RepairPlanner.Mode.ResumeFirst,
                RepairPlanner.Decide(InstallVersionAction.Repair, true, true, true));
            Assert.Equal(RepairPlanner.Mode.ResumeFirst,
                RepairPlanner.Decide(InstallVersionAction.Repair, false, false, true));
        }
    }
}
