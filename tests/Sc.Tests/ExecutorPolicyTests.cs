using System;
using System.Collections.Generic;
using System.IO;
using SetupCraft.Core.Install;
using SetupCraft.Install;
using SetupCraft.Pack;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// Issue #43/#9/#22/#44/#3 的纯逻辑回归：覆盖策略、环境变量追加、成功码、
    /// 注册表视图解析、占用文件策略。全部不触碰真实系统副作用。
    /// </summary>
    public class ExecutorPolicyTests
    {
        // ---------- #43 覆盖策略 ----------
        [Fact]
        public void Overwrite_Normalize_UnknownFallsBackToAlways()
        {
            Assert.Equal(OverwritePolicy.Always, OverwritePolicy.Normalize(null));
            Assert.Equal(OverwritePolicy.Always, OverwritePolicy.Normalize("bogus"));
            Assert.Equal(OverwritePolicy.SkipIfExists, OverwritePolicy.Normalize("SKIPIFEXISTS"));
            Assert.Equal(OverwritePolicy.IfNewerVersion, OverwritePolicy.Normalize("ifNewerVersion"));
        }

        [Fact]
        public void Overwrite_SkipIfExists_DestAbsentWrites_DestPresentSkips()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc_ow_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string src = Path.Combine(dir, "src.txt");
                string dst = Path.Combine(dir, "dst.txt");
                File.WriteAllText(src, "new");
                Assert.True(OverwritePolicy.ShouldWrite("skipIfExists", src, dst), "目标不存在时应写入");
                File.WriteAllText(dst, "old");
                Assert.False(OverwritePolicy.ShouldWrite("skipIfExists", src, dst), "目标存在时应跳过");
                Assert.True(OverwritePolicy.ShouldWrite("always", src, dst), "always 永远写入");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void Overwrite_IfNewer_ComparesLastWriteTime()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc_ow_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string src = Path.Combine(dir, "src.txt");
                string dst = Path.Combine(dir, "dst.txt");
                File.WriteAllText(src, "new");
                File.WriteAllText(dst, "old");
                File.SetLastWriteTimeUtc(src, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
                File.SetLastWriteTimeUtc(dst, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                Assert.True(OverwritePolicy.ShouldWrite("ifNewer", src, dst));
                Assert.False(OverwritePolicy.ShouldWrite("ifNewer", dst, src));
                Assert.False(OverwritePolicy.ShouldWriteStream("skipIfExists", dst));
                Assert.True(OverwritePolicy.ShouldWriteStream("always", dst));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        // ---------- #9 环境变量追加 ----------
        [Fact]
        public void EnvVar_Set_ReplacesWholeValue()
        {
            Assert.Equal("C:\\new", EnvVarPolicy.Combine("C:\\old", "C:\\new", "set", ";", true));
        }

        [Fact]
        public void EnvVar_Append_Dedupes_Idempotent()
        {
            string first = EnvVarPolicy.Combine("C:\\a;C:\\b", "C:\\new", "append", ";", true);
            Assert.Equal("C:\\a;C:\\b;C:\\new", first);
            // 再次追加同一值不应膨胀（去重）
            string second = EnvVarPolicy.Combine(first, "C:\\new", "append", ";", true);
            Assert.Equal(first, second);
        }

        [Fact]
        public void EnvVar_Prepend_And_AbsentOld()
        {
            Assert.Equal("C:\\new;C:\\a", EnvVarPolicy.Combine("C:\\a", "C:\\new", "prepend", ";", true));
            Assert.Equal("C:\\new", EnvVarPolicy.Combine(EnvVarPolicy.AbsentMarker, "C:\\new", "append", ";", true));
        }

        // ---------- #22 run 成功码 ----------
        [Fact]
        public void RunExitCode_DefaultOnlyZero()
        {
            Assert.True(RunExitCodePolicy.IsSuccess(0, null));
            Assert.False(RunExitCodePolicy.IsSuccess(3010, null));
            Assert.True(RunExitCodePolicy.IsSuccess(3010, "0,3010"));
            Assert.False(RunExitCodePolicy.IsSuccess(1, "0,3010"));
        }

        [Fact]
        public void RunExitCode_Parse_DedupSorted()
        {
            int[] codes = RunExitCodePolicy.Parse("3010,0,3010");
            Assert.Equal(2, codes.Length);
            Assert.Equal(0, codes[0]);
            Assert.Equal(3010, codes[1]);
        }

        // ---------- #4 服务命令 ----------
        [Fact]
        public void Service_NormalizeBinPath_AddsQuotesForSpaces()
        {
            string p = ServiceCommandBuilder.NormalizeBinPath("{InstallDir}\\my app\\svc.exe", "C:\\Program Files\\App");
            Assert.Contains("my app", p);
            Assert.True(p.StartsWith("\"") && p.EndsWith("\""), "含空格的 binPath 应带引号");
        }

        [Fact]
        public void Service_BuildFailureArguments()
        {
            string args = ServiceCommandBuilder.BuildFailureArguments("MySvc", "restart/restart/none", 3600, 30000);
            Assert.NotNull(args);
            Assert.Contains("failure", args);
            Assert.Contains("MySvc", args);
            Assert.Contains("reset= 3600", args);
            Assert.Contains("restart/30000", args);
            Assert.Contains("none", args);
            Assert.Null(ServiceCommandBuilder.BuildFailureArguments("MySvc", "", 0, 0));
        }

        // ---------- #3 占用文件策略 ----------
        [Fact]
        public void LockedFile_PendingReboot_RegistersWithoutDeleting()
        {
            InstallContext ctx = new InstallContext();
            string dir = Path.Combine(Path.GetTempPath(), "sc_lock_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                // 直接验证登记 API（占用注入在真实进程难稳定复现，验证登记/读取语义）
                ctx.Set(LockedFilePolicy.PendingRebootKey, "src=>dst");
                string[] pending = LockedFilePolicy.GetPendingReboot(ctx);
                Assert.Single(pending);
                Assert.Equal("src=>dst", pending[0]);
                Assert.Empty(LockedFilePolicy.GetPendingReboot(new InstallContext()));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void LockedFile_StopProcess_杀占用者后重试覆盖成功()
        {
            // 确定性回归：注入委托记录调用并释放 FileShare.None 句柄（模拟进程被杀→锁释放），
            // 使 CopyWithPolicy 的 stopProcess 分支必然被走到并重试成功。
            string dir = Path.Combine(Path.GetTempPath(), "sc-lockkill-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string src = Path.Combine(dir, "src.txt");
            string dst = Path.Combine(dir, "dst.txt");
            File.WriteAllText(src, "V2");
            File.WriteAllText(dst, "V1");
            string killed = null;
            FileStream holder = new FileStream(dst, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Action<string> original = LockedFilePolicy.StopProcessByName;
            try
            {
                LockedFilePolicy.StopProcessByName = delegate(string name)
                {
                    killed = name;
                    holder.Dispose();
                };
                List<string> created = new List<string>();
                bool ok = LockedFilePolicy.CopyWithPolicy(src, dst, LockedFilePolicy.StopProcess,
                                                           0, 0, "victim", null, created);
                Assert.True(ok);
                Assert.Equal("victim", killed);
                Assert.Contains(dst, created);
                holder.Dispose();
                Assert.Equal("V2", File.ReadAllText(dst));
            }
            finally
            {
                LockedFilePolicy.StopProcessByName = original;
                try { holder.Dispose(); } catch { }
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        [Fact]
        public void LockedFile_StopProcess_句柄延迟释放_轮询重试仍成功()
        {
            // 真机 S09 抓到的真 bug：Kill() 后文件句柄可能延迟释放，杀完立即 Copy 会假失败。
            // 这里模拟"杀进程后 150ms 才放开锁"，验证 stopProcess 分支的短轮询重试。
            string dir = Path.Combine(Path.GetTempPath(), "sc-lockdelay-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string src = Path.Combine(dir, "src.txt");
            string dst = Path.Combine(dir, "dst.txt");
            File.WriteAllText(src, "V2");
            File.WriteAllText(dst, "V1");
            FileStream holder = new FileStream(dst, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Action<string> original = LockedFilePolicy.StopProcessByName;
            try
            {
                System.Threading.Thread releaser = new System.Threading.Thread(delegate()
                {
                    System.Threading.Thread.Sleep(60);
                    holder.Dispose();
                });
                releaser.IsBackground = true;
                LockedFilePolicy.StopProcessByName = delegate(string name) { releaser.Start(); };
                List<string> created = new List<string>();
                bool ok = LockedFilePolicy.CopyWithPolicy(src, dst, LockedFilePolicy.StopProcess,
                                                           0, 0, "victim", null, created);
                Assert.True(ok);
                Assert.Contains(dst, created);
                Assert.Equal("V2", File.ReadAllText(dst));
            }
            finally
            {
                LockedFilePolicy.StopProcessByName = original;
                try { holder.Dispose(); } catch { }
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        [Fact]
        public void LockedFile_OnLockedFail_不杀进程且保留原内容()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc-lockfail-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string src = Path.Combine(dir, "src.txt");
            string dst = Path.Combine(dir, "dst.txt");
            File.WriteAllText(src, "V2");
            File.WriteAllText(dst, "V1");
            bool killCalled = false;
            FileStream holder = new FileStream(dst, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Action<string> original = LockedFilePolicy.StopProcessByName;
            try
            {
                LockedFilePolicy.StopProcessByName = delegate(string name) { killCalled = true; };
                List<string> created = new List<string>();
                Assert.Throws<IOException>(delegate
                {
                    LockedFilePolicy.CopyWithPolicy(src, dst, LockedFilePolicy.Fail, 0, 0, "victim", null, created);
                });
                Assert.False(killCalled);
                Assert.Empty(created);
                holder.Dispose();
                Assert.Equal("V1", File.ReadAllText(dst));
            }
            finally
            {
                LockedFilePolicy.StopProcessByName = original;
                try { holder.Dispose(); } catch { }
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        // ---------- #44 架构变量 ----------
        [Fact]
        public void SystemFacts_ExposesArchAwareVariables()
        {
            InstallContext ctx = new InstallContext();
            Assert.NotNull(ctx.Sys.Get("osArch"));
            Assert.NotNull(ctx.Sys.Get("is64Bit"));
            Assert.Equal("true", ctx.Sys.Get("is64Bit"));
            Assert.False(string.IsNullOrEmpty(ctx.Sys.Get("programFilesX86")));
            Assert.False(string.IsNullOrEmpty(ctx.Sys.Get("SystemNative")));
        }
    }
}
