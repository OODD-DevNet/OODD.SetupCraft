using System;
using System.Collections.Generic;
using System.IO;
using SetupCraft.Core.Install;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// v2.0 完整版 Modify：原地文件级快照 + 精确回滚 单测。
    /// 不变量：备份目录存在 ⟺ 该次修改未 Commit；回滚只还原被改文件，未记录的文件原地不动。
    /// </summary>
    public class InPlaceSnapshotTests
    {
        private static string NewDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "sc-inplace-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        [Fact]
        public void RecordOriginal_ExistingFile_BackedUp_And_RestoredOnRollback()
        {
            string dir = NewDir();
            try
            {
                string f = Path.Combine(dir, "a.txt");
                File.WriteAllText(f, "OLD");
                InPlaceSnapshot s = InPlaceSnapshot.Begin(dir);
                Assert.True(InPlaceSnapshot.HasBackup(dir));

                s.RecordOriginal(f);
                File.WriteAllText(f, "NEW"); // 模拟被覆盖

                int n = InPlaceSnapshot.Rollback(dir);
                Assert.Equal(1, n);
                Assert.Equal("OLD", File.ReadAllText(f)); // 精确还原旧内容
                Assert.False(InPlaceSnapshot.HasBackup(dir));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void RecordOriginal_NewFile_RemovedOnRollback()
        {
            string dir = NewDir();
            try
            {
                string f = Path.Combine(dir, "new.txt");
                InPlaceSnapshot s = InPlaceSnapshot.Begin(dir);
                s.RecordOriginal(f);           // 原本不存在 → 记空备份
                File.WriteAllText(f, "CREATED"); // 模拟新增

                int n = InPlaceSnapshot.Rollback(dir);
                Assert.Equal(1, n);
                Assert.False(File.Exists(f)); // 回滚删除新增文件
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void Rollback_LeavesUnrecordedFilesUntouched()
        {
            string dir = NewDir();
            try
            {
                string touched = Path.Combine(dir, "touched.txt");
                string untouched = Path.Combine(dir, "untouched.txt");
                File.WriteAllText(touched, "OLD");
                File.WriteAllText(untouched, "KEEP");
                InPlaceSnapshot s = InPlaceSnapshot.Begin(dir);
                s.RecordOriginal(touched);
                File.WriteAllText(touched, "NEW");
                File.WriteAllText(untouched, "KEEP2"); // 未记录文件被外部改动

                InPlaceSnapshot.Rollback(dir);
                Assert.Equal("OLD", File.ReadAllText(touched));
                Assert.Equal("KEEP2", File.ReadAllText(untouched)); // 未记录 → 不动
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void RecordOriginal_SamePathTwice_IsIdempotent()
        {
            string dir = NewDir();
            try
            {
                string f = Path.Combine(dir, "a.txt");
                File.WriteAllText(f, "ORIGINAL");
                InPlaceSnapshot s = InPlaceSnapshot.Begin(dir);
                s.RecordOriginal(f);
                File.WriteAllText(f, "SECOND");
                s.RecordOriginal(f); // 第二次不应覆盖备份为 SECOND

                InPlaceSnapshot.Rollback(dir);
                Assert.Equal("ORIGINAL", File.ReadAllText(f));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void Begin_ClearsStaleBackup_UsesOnlyCurrentState()
        {
            string dir = NewDir();
            try
            {
                string f = Path.Combine(dir, "a.txt");
                File.WriteAllText(f, "V1");
                InPlaceSnapshot first = InPlaceSnapshot.Begin(dir);
                first.RecordOriginal(f);
                File.WriteAllText(f, "V2");
                // 不回滚、不提交，模拟崩溃残留（备份里是 V1）

                // 新一次 Begin 应清理旧残留，以当前 V2 为原始状态
                InPlaceSnapshot second = InPlaceSnapshot.Begin(dir);
                second.RecordOriginal(f);
                File.WriteAllText(f, "V3");
                InPlaceSnapshot.Rollback(dir);
                Assert.Equal("V2", File.ReadAllText(f)); // 还原到第二次 Begin 时的状态，不是 V1
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void Commit_RemovesBackup_NoRollbackPossible()
        {
            string dir = NewDir();
            try
            {
                string f = Path.Combine(dir, "a.txt");
                File.WriteAllText(f, "OLD");
                InPlaceSnapshot s = InPlaceSnapshot.Begin(dir);
                s.RecordOriginal(f);
                File.WriteAllText(f, "NEW");
                s.Commit();

                Assert.False(InPlaceSnapshot.HasBackup(dir));
                Assert.Equal(0, InPlaceSnapshot.Rollback(dir)); // 提交后无备份可回滚
                Assert.Equal("NEW", File.ReadAllText(f));       // 新内容保留
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void RecordOriginal_NestedPath_PreservesDirectoryStructure()
        {
            string dir = NewDir();
            try
            {
                string sub = Path.Combine(dir, "bin", "res");
                Directory.CreateDirectory(sub);
                string f = Path.Combine(sub, "data.bin");
                File.WriteAllText(f, "BINARY");
                InPlaceSnapshot s = InPlaceSnapshot.Begin(dir);
                s.RecordOriginal(f);
                File.Delete(f);
                InPlaceSnapshot.Rollback(dir);
                Assert.True(File.Exists(f));
                Assert.Equal("BINARY", File.ReadAllText(f));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void FileOverwriteGuard_WhenNull_IsNoOp()
        {
            // 未设置钩子时 Record 应静默无操作（零回归保证）。
            System.Action<string> prev = FileOverwriteGuard.BeforeWrite;
            try
            {
                FileOverwriteGuard.BeforeWrite = null;
                FileOverwriteGuard.Record("C:/whatever"); // 不抛
                Assert.Null(FileOverwriteGuard.BeforeWrite);
            }
            finally { FileOverwriteGuard.BeforeWrite = prev; }
        }
    }
}
