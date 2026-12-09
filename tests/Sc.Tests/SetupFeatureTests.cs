using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Controls;
using SetupCraft.Core.Context;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Core.Text;
using SetupCraft.Install;
using SetupCraft.Launcher.Wpf;
using SetupCraft.Pack;
using SetupCraft.Studio.Project;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.UI.Wpf.Builder;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 安装器体验批回归：可见目录浏览按钮 / 多语言词表 / 文件级进度 / 后台安装 / I18N 区段。
    /// </summary>
    [Collection("ScLocalization")]
    public class SetupFeatureTests
    {
        [Fact]
        public void ScBuilder_RuntimePathField_HasVisibleBrowseButton()
        {
            Sta.Run(delegate
            {
                PageModel page = new PageModel();
                page.DesignWidth = 640; page.DesignHeight = 440;
                page.Elements.Add(new PageElement
                {
                    Id = "pathBox", Type = ElementTypes.TextBox,
                    Binding = "InstallPath", WriteVar = "InstallPath",
                    X = 56, Y = 204, Width = 528, Height = 40
                });

                ScPageContext ctx = new ScPageContext();
                ctx.InstallPath = @"C:\Program Files\Demo";
                ctx.NextCommand = new ScDelegateCommand(delegate(object o) { });

                ScBuilder builder = new ScBuilder(ctx, BuiltInThemes.Light(), false, true);
                Canvas root = builder.Build(page);

                Assert.Equal(2, root.Children.Count);
                TextBox tb = Assert.IsType<TextBox>(root.Children[0]);
                Button browse = Assert.IsType<Button>(root.Children[1]);
                Assert.Equal("sc:browse", browse.Tag);
                Assert.Equal(ScLocalization.T("install.browse"), browse.Content);
                Assert.True(tb.Width < 528, "浏览按钮必须占据一段宽度，不能覆盖在输入框上");
                Assert.True(Canvas.GetLeft(browse) >= Canvas.GetLeft(tb));
                Assert.True(Canvas.GetLeft(browse) + browse.Width <= 56 + 528);
            });
        }

        [Fact]
        public void ScBuilder_DesignMode_NoBrowseButton()
        {
            Sta.Run(delegate
            {
                PageModel page = new PageModel();
                page.DesignWidth = 640; page.DesignHeight = 440;
                page.Elements.Add(new PageElement
                {
                    Id = "pathBox", Type = ElementTypes.TextBox,
                    Binding = "InstallPath", WriteVar = "InstallPath",
                    X = 0, Y = 0, Width = 300, Height = 32
                });
                ScPageContext ctx = new ScPageContext();
                ctx.NextCommand = new ScDelegateCommand(delegate(object o) { });
                Canvas root = new ScBuilder(ctx, BuiltInThemes.Light()).Build(page);
                Assert.Single(root.Children); // Studio 设计态零变化
            });
        }

        [Fact]
        public void ScLocalization_Languages_And_ProjectTable()
        {
            string original = ScLocalization.CurrentCode;
            try
            {
                Assert.True(ScLocalization.Languages.Count >= 20, "安装器应提供数十种语言供选");
                Assert.True(ScLocalization.SetLanguage("en"));
                Assert.Equal("Next", ScLocalization.T("wizard.next"));
                Assert.True(ScLocalization.SetLanguage("ja"));
                Assert.Equal("次へ", ScLocalization.T("wizard.next"));
                Assert.False(ScLocalization.SetLanguage("no-such-language"));
                Assert.Equal("ja", ScLocalization.CurrentCode);

                ScLocalization.LoadProjectTable("{\"en\":{\"原文\":\"Translated\"}}");
                Assert.Equal("Translated", ScLocalization.Translate("原文"));
                Assert.Equal("未收录原文", ScLocalization.Translate("未收录原文"));
            }
            finally
            {
                ScLocalization.ClearProjectTable();
                ScLocalization.SetLanguage(original);
            }
        }

        [Fact]
        public void CopyFiles_ReportsPerFileProgress_AndKeepsRelativePaths()
        {
            string root = Path.Combine(Path.GetTempPath(), "sc-progress-" + Guid.NewGuid().ToString("N"));
            string src = Path.Combine(root, "src");
            string dst = Path.Combine(root, "dst");
            try
            {
                Directory.CreateDirectory(Path.Combine(src, "sub"));
                File.WriteAllText(Path.Combine(src, "a.txt"), "a");
                File.WriteAllText(Path.Combine(src, "sub", "b.txt"), "b");
                File.WriteAllText(Path.Combine(src, "c.txt"), "c");

                List<string> seen = new List<string>();
                Action<int, int, string> old = CopyFilesExecutor.Progress;
                try
                {
                    CopyFilesExecutor.Progress = delegate(int done, int total, string rel)
                    {
                        Assert.Equal(3, total);
                        seen.Add(done + ":" + rel);
                    };
                    PlanAction a = new PlanAction();
                    a.Id = "copy";
                    a.IdempotencyKey = "copy-1";
                    a.Args["source"] = src;
                    a.Args["target"] = dst;
                    ActionResult r = new CopyFilesExecutor().Execute(a, new InstallContext());
                    Assert.True(r.Success, r.Message);
                }
                finally { CopyFilesExecutor.Progress = old; }

                Assert.Equal(3, seen.Count);
                Assert.True(File.Exists(Path.Combine(dst, "sub", "b.txt")), "子目录相对路径必须保留");
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }

        [Fact]
        public void PackageBuilder_OptionalI18nSection_IsPacked()
        {
            PackageBuilder.Input input = new PackageBuilder.Input();
            input.ManifestJson = "{}";
            input.PagesJson = "{}";
            input.ThemeJson = "{}";
            input.I18nJson = "{\"en\":{\"原文\":\"Text\"}}";
            PackageBuilder builder = new PackageBuilder();
            builder.IncludeStub = false;
            byte[] overlay = builder.Build(input);
            ScContainerReader reader = ScContainerReader.Parse(overlay);
            Assert.True(reader.HasSection(ScContainerFormat.SecI18n));
            Assert.Contains("Text", reader.ReadText(ScContainerFormat.SecI18n, true));
            Assert.True(reader.VerifyAll());
        }

        [Fact]
        public void SetupRuntime_AsyncInstall_CompletesWithoutBlocking()
        {
            string work = Path.Combine(Path.GetTempPath(), "sc-async-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(work);
                StudioProject p = new StudioProject();
                p.AppName = "AsyncDemo"; p.AppVersion = "1.0"; p.Publisher = "Acme";
                File.WriteAllText(Path.Combine(work, "MANIFEST.json"),
                    StudioBuildService.BuildManifestForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "PAGES.json"),
                    StudioBuildService.PagesJsonForTest(p), new UTF8Encoding(false));
                // 隔离安装目录：否则默认落到 Program Files，若 machine 上已有同版本安装，
                // 快照式 repair 会尝试搬移受保护目录而权限拒绝，与本测试（异步不阻塞）无关。
                string installDir = Path.Combine(work, "installed");
                File.WriteAllText(Path.Combine(work, "bootstrap.info"),
                    "dirOverride=" + installDir + Environment.NewLine + "silent=true" + Environment.NewLine,
                    new UTF8Encoding(false));

                SetupRuntime rt = SetupRuntime.Load(work);
                rt.AsyncInstall = true;
                using (ManualResetEvent done = new ManualResetEvent(false))
                {
                    rt.InstallFinished += delegate(object s, InstallEventArgs e) { done.Set(); };
                    rt.StartInstallAsync();
                    Assert.True(done.WaitOne(TimeSpan.FromSeconds(5)), "后台安装应在 5 秒内完成");
                }
                Assert.NotNull(rt.LastOutcome);
                Assert.True(rt.LastOutcome.Success, rt.LastOutcome.Error);
                Assert.Equal(InstallPhase.Succeeded, rt.Context.Phase);
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        [Fact]
        public void InstallLog_静默安装_关键行真实落盘可读回()
        {
            // Issue #12 端到端：此前只有写入方单测 + InstallLogFormat 纯函数，
            // 没有任何"跑完安装后读回 setup-install.log"的用例。此处反射调真实落盘入口。
            string work = Path.Combine(Path.GetTempPath(), "sc-log-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(work);
                StudioProject p = new StudioProject();
                p.AppName = "LogProbe"; p.AppVersion = "1.0"; p.Publisher = "Acme";
                File.WriteAllText(Path.Combine(work, "MANIFEST.json"),
                    StudioBuildService.BuildManifestForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "PAGES.json"),
                    StudioBuildService.PagesJsonForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "bootstrap.info"),
                    "dirOverride=" + Path.Combine(work, "installed") + Environment.NewLine +
                    "silent=true" + Environment.NewLine, new UTF8Encoding(false));

                System.Reflection.MethodInfo m = typeof(SetupCraft.Launcher.Wpf.App).GetMethod(
                    "RunRealSetupCore",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                Assert.NotNull(m);
                int code = (int)m.Invoke(null, new object[] { work });
                Assert.Equal(0, code);

                string logPath = Path.Combine(work, "setup-install.log");
                Assert.True(File.Exists(logPath), "安装结束后 setup-install.log 必须真实落盘");
                string log = File.ReadAllText(logPath, new UTF8Encoding(false));
                Assert.Contains("[INFO][install][-] 结果：成功", log);
                Assert.Contains("退出码 0", log);
                Assert.Contains("[INFO][action][-]", log);
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        [Fact]
        public void SetupRuntime_ReadsPayloadBytesFromBootstrapInfo()
        {
            // S13/Issue #6：bootstrap 写 PAYLOAD 解压后原始大小，launcher 据此做真实磁盘预检。
            string work = Path.Combine(Path.GetTempPath(), "sc-pb-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(work);
                File.WriteAllText(Path.Combine(work, "bootstrap.info"),
                    "silent=true" + Environment.NewLine +
                    "payloadBytes=268435456" + Environment.NewLine, // 256 MB 解压载荷
                    new UTF8Encoding(false));
                SetupRuntime rt = SetupRuntime.Load(work);
                System.Reflection.FieldInfo f = typeof(SetupRuntime).GetField("_payloadBytes",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.NotNull(f);
                Assert.Equal(268435456L, (long)f.GetValue(rt));
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        [Fact]
        public void DiskSpacePolicy_UsesUncompressedPayload_BlocksWhenInsufficient()
        {
            // 包 1.6MB 但解压载荷 256MB：真实预检应判不足（×2=512MB > 可用 100MB），
            // 旧口径用包大小则误判充足——这是本修复要钉死的核心。
            long compressedPackage = 1600000;
            long uncompressedPayload = 268435456;
            long available = 100 * 1024 * 1024;
            Assert.True(DiskSpacePolicy.Check(compressedPackage, available).Enough); // 旧口径会误放行
            DiskSpacePolicy.CheckResult real = DiskSpacePolicy.Check(uncompressedPayload, available);
            Assert.False(real.Enough);
            Assert.Contains("磁盘空间不足", real.Message);
            Assert.Contains("MB", real.Message);
        }
    }
}
