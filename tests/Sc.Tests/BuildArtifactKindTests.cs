using System;
using System.IO;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Templates;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// U17：用户反馈"输出不应该让用户选择什么类型的包吗，怎么直接就只输出一个 pkg 的包"。
    /// setup.pkg 是依赖缺失时的降级容器，不是可选包型；这里锁定显式选择 + 默认依赖定位修复。
    /// </summary>
    public class BuildArtifactKindTests
    {
        [Fact]
        public void ArtifactKind_LabelsAndFolderHints_AreExplicit()
        {
            Assert.Equal("安装包 setup.exe（默认）",
                StudioBuildService.ArtifactLabel(StudioBuildService.BuildArtifactKind.RunnableExe));
            Assert.Contains("setup.pkg", StudioBuildService.ArtifactLabel(StudioBuildService.BuildArtifactKind.DataPkg));
            Assert.Contains("不可安装", StudioBuildService.ArtifactLabel(StudioBuildService.BuildArtifactKind.DataPkg));
            Assert.Contains("setup.msi", StudioBuildService.ArtifactLabel(StudioBuildService.BuildArtifactKind.RunnableExeWithMsi));

            Assert.Contains("setup.exe", StudioBuildService.ArtifactFolderHint(StudioBuildService.BuildArtifactKind.RunnableExe));
            Assert.Contains("setup.pkg", StudioBuildService.ArtifactFolderHint(StudioBuildService.BuildArtifactKind.DataPkg));
            Assert.Contains("setup.msi", StudioBuildService.ArtifactFolderHint(StudioBuildService.BuildArtifactKind.RunnableExeWithMsi));
        }

        [Fact]
        public void MainWindow_DefaultsToRunnableExe_AndOffersThreeKinds()
        {
            Sta.Run(delegate
            {
                MainWindow win = new MainWindow();
                Assert.NotNull(win.ArtifactKindCombo);
                Assert.Equal(3, win.ArtifactKindCombo.Items.Count);
                Assert.Equal(0, win.ArtifactKindCombo.SelectedIndex);
                Assert.Equal(StudioBuildService.BuildArtifactKind.RunnableExe, win.SelectedArtifactKind);

                win.ArtifactKindCombo.SelectedIndex = 1;
                Assert.Equal(StudioBuildService.BuildArtifactKind.DataPkg, win.SelectedArtifactKind);
                win.ArtifactKindCombo.SelectedIndex = 2;
                Assert.Equal(StudioBuildService.BuildArtifactKind.RunnableExeWithMsi, win.SelectedArtifactKind);
                win.ArtifactKindCombo.SelectedIndex = 0;
            });
        }

        [Fact]
        public void DefaultDependencyResolvers_FindLocalStubAndRuntime()
        {
            string stub = StudioBuildService.ResolveDefaultStub();
            string runtime = StudioBuildService.ResolveDefaultRuntime();
            Assert.False(string.IsNullOrEmpty(stub), "Studio 应能定位 bootstrap stub（发布布局或 Release/Debug）");
            Assert.False(string.IsNullOrEmpty(runtime), "Studio 应能定位 runtime 目录");
            Assert.True(File.Exists(stub));
            Assert.True(File.Exists(Path.Combine(runtime, "SetupCraft.exe")));
        }

        [Fact]
        public void DegradedBuildHint_ExplainsInPlainLanguage_AndNamesMissingParts()
        {
            string hint = StudioBuildService.DegradedBuildHint(true, false, @"C:\Studio");
            // 必须说人话，不再只甩术语 bootstrap/runtime
            Assert.Contains("不能双击安装", hint);
            Assert.Contains("启动引导程序", hint);
            Assert.Contains("怎么办", hint);
            Assert.Contains("SetupCraft.Bootstrap.exe", hint);
            Assert.Contains(@"C:\Studio", hint);
            // 只缺 stub 时点名缺的那一项，不误报缺 runtime
            Assert.DoesNotContain("· 安装器程序", hint);

            string both = StudioBuildService.DegradedBuildHint(true, true, null);
            Assert.Contains("启动引导程序", both);
            Assert.Contains("安装器程序", both);
            Assert.Contains("--stub", both);
        }

        [Fact]
        public void BuildReport_NoApplicationIcon_WarnsInsteadOfClaimingWritten()
        {
            string stub = StudioBuildService.ResolveDefaultStub();
            string runtime = StudioBuildService.ResolveDefaultRuntime();
            if (string.IsNullOrEmpty(stub) || string.IsNullOrEmpty(runtime)) return;

            string outDir = Path.Combine(Path.GetTempPath(), "sc-build-iconreport-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(outDir);
                StudioProject p = BuiltinTemplates.Create("standard");
                p.ApplicationIcon = string.Empty; // 用户漏配图标
                StudioBuildService.Result r = StudioBuildService.Build(p, outDir, stub, runtime, false, null);
                Assert.True(r.Ok, "build failed: " + (r.Message ?? "<null>"));

                string reportPath = Path.Combine(outDir, "_build", "build-report.txt");
                Assert.True(File.Exists(reportPath));
                string report = File.ReadAllText(reportPath);
                Assert.Contains("未设置", report);
                Assert.Contains("安装包图标", report);
                Assert.Contains("控制面板", report);
            }
            finally { try { Directory.Delete(outDir, true); } catch { } }
        }

        [Fact]
        public void Build_WithResolvedDefaults_ProducesRunnableExe_NotDegradedPkg()
        {
            string stub = StudioBuildService.ResolveDefaultStub();
            string runtime = StudioBuildService.ResolveDefaultRuntime();
            if (string.IsNullOrEmpty(stub) || string.IsNullOrEmpty(runtime)) return; // 环境无依赖时由上一例报错

            string outDir = Path.Combine(Path.GetTempPath(), "sc-build-runnable-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(outDir);
                StudioProject p = BuiltinTemplates.Create("standard");
                StudioBuildService.Result r = StudioBuildService.Build(p, outDir, stub, runtime, false, null);
                Assert.True(r.Ok, r.Message);
                Assert.True(r.Runnable, "默认依赖齐全时应出可运行 setup.exe，而不是降级 setup.pkg");
                Assert.True(File.Exists(Path.Combine(outDir, "setup.exe")));
            }
            finally
            {
                try { Directory.Delete(outDir, true); } catch { }
            }
        }

        [Fact]
        public void ResolveBrandIconBytes_UnsetOrInvalid_FallsBackWithClearWarning()
        {
            StudioProject p = new StudioProject();

            // 未设置：回退内置默认，但必须提示控制面板图标来源（用户曾因此误以为 logo 丢失）
            p.ApplicationIcon = string.Empty;
            string warning;
            byte[] icon = StudioBuildService.ResolveBrandIconBytes(p, out warning);
            Assert.NotNull(icon);
            Assert.Contains("未设置", warning);
            Assert.Contains("安装包图标", warning);
            Assert.Contains("控制面板", warning);

            // 文件不存在：明确告警
            p.ApplicationIcon = Path.Combine(Path.GetTempPath(), "missing-" + Guid.NewGuid().ToString("N") + ".ico");
            icon = StudioBuildService.ResolveBrandIconBytes(p, out warning);
            Assert.NotNull(icon);
            Assert.Contains("文件不存在", warning);

            // PNG 伪装 .ico：必须被识别为非法并告警（PeIconWriter.ParseIcon 只认真 ICO）
            string fake = Path.Combine(Path.GetTempPath(), "fake-" + Guid.NewGuid().ToString("N") + ".ico");
            try
            {
                File.WriteAllBytes(fake, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 });
                p.ApplicationIcon = fake;
                icon = StudioBuildService.ResolveBrandIconBytes(p, out warning);
                Assert.NotNull(icon);
                Assert.Contains("不是有效的 .ico", warning);
            }
            finally { try { File.Delete(fake); } catch { } }
        }

        [Fact]
        public void ResolveBrandIconBytes_ValidIco_ReturnsSourceBytesWithoutWarning()
        {
            byte[] ico = SetupCraft.Pack.PeIconWriter.GetDefaultIcon();
            Assert.NotNull(ico);
            string path = Path.Combine(Path.GetTempPath(), "brand-" + Guid.NewGuid().ToString("N") + ".ico");
            try
            {
                File.WriteAllBytes(path, ico);
                StudioProject p = new StudioProject();
                p.ApplicationIcon = path;
                string warning;
                byte[] result = StudioBuildService.ResolveBrandIconBytes(p, out warning);
                Assert.Null(warning);
                Assert.Equal(ico.Length, result.Length);
                for (int i = 0; i < ico.Length; i++) Assert.Equal(ico[i], result[i]);
            }
            finally { try { File.Delete(path); } catch { } }
        }
    }
}
