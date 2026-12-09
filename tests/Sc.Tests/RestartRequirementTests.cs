using System;
using SetupCraft.Core.Install;
using SetupCraft.Launcher.Wpf;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// v1.1 S09：重启标记统一消费——两类来源（run 返回 3010 / onLocked=pendingReboot）
    /// 都据实设置 outcome.RestartRequired（→ 退出码 3010 + 完成页提示）。
    /// 此前两类标记只登记到 ctx 却无消费方，"提示重启"从未生效。
    /// </summary>
    public class RestartRequirementTests
    {
        [Fact]
        public void 无标记_不要求重启()
        {
            InstallOutcome o = new InstallOutcome();
            o.Success = true;
            InstallContext ctx = new InstallContext();
            SetupRuntime.ApplyRestartRequirement(o, ctx);
            Assert.False(o.RestartRequired);
            Assert.Equal(ExitCodes.Success, o.ToExitCode());
        }

        [Fact]
        public void Run动作3010标记_要求重启_退出码3010()
        {
            InstallOutcome o = new InstallOutcome();
            o.Success = true;
            InstallContext ctx = new InstallContext();
            ctx.Set("__restartRequired", "true");
            SetupRuntime.ApplyRestartRequirement(o, ctx);
            Assert.True(o.RestartRequired);
            Assert.Equal(3010, o.ToExitCode());
            Assert.Equal("成功但需重启", ExitCodes.Describe(o.ToExitCode()));
        }

        [Fact]
        public void PendingReboot登记_要求重启()
        {
            InstallOutcome o = new InstallOutcome();
            o.Success = true;
            InstallContext ctx = new InstallContext();
            ctx.Set(SetupCraft.Install.LockedFilePolicy.PendingRebootKey,
                @"C:\src\app.exe=>C:\dst\app.exe");
            SetupRuntime.ApplyRestartRequirement(o, ctx);
            Assert.True(o.RestartRequired);
            Assert.Equal(3010, o.ToExitCode());
            Assert.Contains("1 个被占用文件", o.Log[0]);
        }

        [Fact]
        public void 两类标记同时存在_只记一次重启要求_日志含两类()
        {
            InstallOutcome o = new InstallOutcome();
            o.Success = true;
            InstallContext ctx = new InstallContext();
            ctx.Set("__restartRequired", "true");
            ctx.Set(SetupCraft.Install.LockedFilePolicy.PendingRebootKey, "a=>b;c=>d");
            SetupRuntime.ApplyRestartRequirement(o, ctx);
            Assert.True(o.RestartRequired);
            Assert.Single(o.Log); // 一次性设置，非空日志只加 pending 一条
            Assert.Contains("2 个被占用文件", o.Log[0]);
        }

        [Fact]
        public void 多依赖分别要求重启_计数与来源清单落到Outcome_日志含汇总()
        {
            InstallOutcome o = new InstallOutcome();
            o.Success = true;
            InstallContext ctx = new InstallContext();
            ctx.Set("__restartRequired", "true");
            ctx.Set("__restartCount", "2");
            ctx.Set("__restartReasons", "dep-vc;dep-dotnet");
            SetupRuntime.ApplyRestartRequirement(o, ctx);
            Assert.True(o.RestartRequired);
            Assert.Equal(2, o.RestartCount);
            Assert.Equal(new string[] { "dep-vc", "dep-dotnet" }, o.RestartReasons);
            Assert.Contains("2 个安装动作分别要求重启", o.Log[o.Log.Count - 1]);
            Assert.Equal(3010, o.ToExitCode());
        }

        [Fact]
        public void 安装失败时_不因重启标记改变失败语义()
        {
            InstallOutcome o = new InstallOutcome();
            o.Success = false; // 失败
            InstallContext ctx = new InstallContext();
            ctx.Set("__restartRequired", "true");
            SetupRuntime.ApplyRestartRequirement(o, ctx);
            Assert.False(o.RestartRequired); // 失败优先，不标重启
            Assert.Equal(ExitCodes.GenericFailure, o.ToExitCode());
        }
    }
}
