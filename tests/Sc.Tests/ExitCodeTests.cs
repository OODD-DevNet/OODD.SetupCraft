using System;
using SetupCraft.Core.Install;
using SetupCraft.Core.Plan;
using SetupCraft.Install;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>Issue #26 / #12：静默退出码规范 + 统一安装日志格式。</summary>
    public class ExitCodeTests
    {
        [Fact]
        public void Resolve_优先级_互斥大于取消大于失败大于重启()
        {
            Assert.Equal(ExitCodes.AnotherInstallRunning,
                ExitCodes.Resolve(true, true, true, true));   // 互斥最高优先
            Assert.Equal(ExitCodes.UserCancelled,
                ExitCodes.Resolve(true, true, false, true));  // 取消次优先
            Assert.Equal(ExitCodes.GenericFailure,
                ExitCodes.Resolve(false, false, false, true)); // 失败未成功时不返回重启
            Assert.Equal(ExitCodes.RestartRequired,
                ExitCodes.Resolve(true, false, false, true));  // 成功且需重启
            Assert.Equal(ExitCodes.Success,
                ExitCodes.Resolve(true, false, false, false)); // 默认成功
        }

        [Fact]
        public void Describe_各退出码文案()
        {
            Assert.Equal("成功", ExitCodes.Describe(ExitCodes.Success));
            Assert.Equal("成功但需重启", ExitCodes.Describe(ExitCodes.RestartRequired));
            Assert.Equal("用户取消", ExitCodes.Describe(ExitCodes.UserCancelled));
            Assert.Equal("另一安装正在进行", ExitCodes.Describe(ExitCodes.AnotherInstallRunning));
            Assert.Equal("安装失败", ExitCodes.Describe(ExitCodes.GenericFailure));
            Assert.Contains("未知", ExitCodes.Describe(9999));
        }

        [Fact]
        public void InstallOutcome_ToExitCode_映射默认成功()
        {
            InstallOutcome ok = new InstallOutcome();
            ok.Success = true;
            Assert.Equal(ExitCodes.Success, ok.ToExitCode());

            ok.RestartRequired = true;
            Assert.Equal(ExitCodes.RestartRequired, ok.ToExitCode());

            InstallOutcome failed = new InstallOutcome();
            failed.Success = false;
            Assert.Equal(ExitCodes.GenericFailure, failed.ToExitCode());

            failed.Cancelled = true;
            Assert.Equal(ExitCodes.UserCancelled, failed.ToExitCode());
        }

        [Fact]
        public void InstallLogFormat_统一格式_空字段以短横线占位()
        {
            string full = InstallLogFormat.Line("12:00:00", InstallLogFormat.Info, "copy-files", 0, "复制完成");
            Assert.Equal("[12:00:00][INFO][copy-files][0] 复制完成", full);

            string minimal = InstallLogFormat.Line("12:00:01", InstallLogFormat.Error, "", null, "出错");
            Assert.Equal("[12:00:01][ERROR][-][-] 出错", minimal);
        }

        [Fact]
        public void InstallErrorCodes_每个码有稳定含义()
        {
            Assert.Equal("无错误", InstallErrorCodes.Describe(InstallErrorCodes.None));
            Assert.Equal("动作执行失败", InstallErrorCodes.Describe(InstallErrorCodes.ActionFailed));
            Assert.Equal("目标磁盘空间不足", InstallErrorCodes.Describe(InstallErrorCodes.InsufficientDisk));
            Assert.Equal("回滚不完整（Journal 保留供人工恢复）", InstallErrorCodes.Describe(InstallErrorCodes.RollbackIncomplete));
            Assert.Contains("未知", InstallErrorCodes.Describe(9999));

            // 码值稳定不重叠：事务段 1001-1006 / 宿主段 1101-1104 / 卸载段 1201-1202
            int[] codes = new int[] {
                InstallErrorCodes.BeforeHookFailed, InstallErrorCodes.BeforeStepHookFailed,
                InstallErrorCodes.MissingExecutor, InstallErrorCodes.ActionFailed,
                InstallErrorCodes.AfterStepHookFailed, InstallErrorCodes.RollbackIncomplete,
                InstallErrorCodes.LicenseNotAccepted, InstallErrorCodes.LeaveHookBlocked,
                InstallErrorCodes.InsufficientDisk, InstallErrorCodes.StartupException,
                InstallErrorCodes.UninstallManifestEmpty, InstallErrorCodes.UninstallHookFailed
            };
            for (int i = 0; i < codes.Length; i++)
                for (int j = i + 1; j < codes.Length; j++)
                    Assert.NotEqual(codes[i], codes[j]);
        }

        [Fact]
        public void RunExecutor_以3010成功_写入重启标记()
        {
            FakeExitEnv env = new FakeExitEnv();
            env.ExitCode = 3010;
            RunExecutor exec = new RunExecutor(env);
            PlanAction a = new PlanAction();
            a.Action = "run";
            a.Args["command"] = "setup.exe /s";
            a.Args["successCodes"] = "0,3010";

            InstallContext ctx = new InstallContext();
            ActionResult r = exec.Execute(a, ctx);

            Assert.True(r.Success);
            Assert.Equal("true", ctx.Get("__restartRequired", null));
        }

        [Fact]
        public void RunExecutor_以0成功_不写重启标记()
        {
            FakeExitEnv env = new FakeExitEnv();
            env.ExitCode = 0;
            RunExecutor exec = new RunExecutor(env);
            PlanAction a = new PlanAction();
            a.Action = "run";
            a.Args["command"] = "setup.exe /s";
            a.Args["successCodes"] = "0,3010";

            InstallContext ctx = new InstallContext();
            ActionResult r = exec.Execute(a, ctx);

            Assert.True(r.Success);
            Assert.Equal(string.Empty, ctx.Get("__restartRequired", null) ?? string.Empty);
        }

        [Fact]
        public void RunExecutor_3010不在白名单_视为失败且不写标记()
        {
            FakeExitEnv env = new FakeExitEnv();
            env.ExitCode = 3010;
            RunExecutor exec = new RunExecutor(env);
            PlanAction a = new PlanAction();
            a.Action = "run";
            a.Args["command"] = "setup.exe /s";
            // successCodes 默认仅 0，3010 不在白名单 => 失败

            InstallContext ctx = new InstallContext();
            ActionResult r = exec.Execute(a, ctx);

            Assert.False(r.Success);
            Assert.Equal(string.Empty, ctx.Get("__restartRequired", null) ?? string.Empty);
        }

        [Fact]
        public void RunExecutor_依赖声明forceRestart_以0成功也写重启标记()
        {
            // v1.3.4：VC++/.NET 依赖安装器常返回 0 但要求重启；RequiresRestart=true 编译为
            // forceRestartOnSuccess=true，即便退出码 0 也要标记重启。
            FakeExitEnv env = new FakeExitEnv();
            env.ExitCode = 0;
            RunExecutor exec = new RunExecutor(env);
            PlanAction a = new PlanAction();
            a.Action = "run";
            a.Args["command"] = "vc_redist.exe /quiet";
            a.Args["forceRestartOnSuccess"] = "true";

            InstallContext ctx = new InstallContext();
            ActionResult r = exec.Execute(a, ctx);

            Assert.True(r.Success);
            Assert.Equal("true", ctx.Get("__restartRequired", null));
        }

        [Fact]
        public void RunExecutor_多个动作分别要求重启_计数与来源清单累加()
        {
            // v1.3.4：多依赖顺序安装时各自独立登记，旧实现只写单一 bool 无法区分来源数量。
            FakeExitEnv env = new FakeExitEnv();
            env.ExitCode = 3010;
            RunExecutor exec = new RunExecutor(env);
            InstallContext ctx = new InstallContext();

            PlanAction a1 = new PlanAction();
            a1.Id = "dep-vc";
            a1.Action = "run";
            a1.Args["command"] = "vc.exe /q";
            a1.Args["successCodes"] = "0,3010";
            Assert.True(exec.Execute(a1, ctx).Success);

            PlanAction a2 = new PlanAction();
            a2.Id = "dep-dotnet";
            a2.Action = "run";
            a2.Args["command"] = "dotnet.exe /q";
            a2.Args["successCodes"] = "0,3010";
            Assert.True(exec.Execute(a2, ctx).Success);

            Assert.Equal("2", ctx.Get("__restartCount", null));
            Assert.Equal("dep-vc;dep-dotnet", ctx.Get("__restartReasons", null));
            Assert.Equal("true", ctx.Get("__restartRequired", null)); // 兼容旧消费方
        }

        [Fact]
        public void RunExecutor_依赖声明forceRestart但失败_不写重启标记()
        {
            FakeExitEnv env = new FakeExitEnv();
            env.ExitCode = 3; // 失败
            RunExecutor exec = new RunExecutor(env);
            PlanAction a = new PlanAction();
            a.Action = "run";
            a.Args["command"] = "vc_redist.exe /quiet";
            a.Args["forceRestartOnSuccess"] = "true";
            a.Args["successCodes"] = "0";

            InstallContext ctx = new InstallContext();
            ActionResult r = exec.Execute(a, ctx);

            Assert.False(r.Success);
            Assert.Equal(string.Empty, ctx.Get("__restartRequired", null) ?? string.Empty);
        }

        private sealed class FakeExitEnv : IActionEnvironment
        {
            public int ExitCode { get; set; }
            public ProcessRunResult RunProcess(string file, string arguments, string workingDir)
            {
                return new ProcessRunResult(ExitCode, "fake");
            }
            public void SetRegistryValue(string path, string name, string value) { }
            public void DeleteRegistryValue(string path, string name, bool throwOnMissing) { }
            public void DeleteRegistryKey(string path) { }
        }
    }
}
