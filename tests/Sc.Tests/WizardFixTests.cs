using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Controls;
using SetupCraft.Core.Context;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Launcher.Wpf;
using SetupCraft.Studio.Project;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.UI.Wpf.Builder;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 安装向导交互缺陷回归：变量展开 / 许可门禁 / 组件页导航 / 安装路径联动。
    /// 这些是产品通用能力，不是某个工程（如 CrossPrint）的专属逻辑。
    /// </summary>
    public class WizardFixTests
    {
        [Fact]
        public void ScBuilder_InstallDir_VariableExpands_AndFollowsPathEdit()
        {
            Sta.Run(delegate
            {
                PageModel page = new PageModel();
                page.DesignWidth = 640; page.DesignHeight = 440;
                page.Elements.Add(new PageElement
                {
                    Id = "confirm", Type = ElementTypes.Label,
                    Text = "安装位置：{InstallDir}", X = 0, Y = 0, Width = 400, Height = 30
                });
                PageElement path = new PageElement
                {
                    Id = "pathBox", Type = ElementTypes.TextBox,
                    Binding = "InstallPath", WriteVar = "InstallPath",
                    X = 0, Y = 40, Width = 300, Height = 32
                };
                page.Elements.Add(path);

                ScPageContext ctx = new ScPageContext();
                ctx.InstallPath = @"C:\Program Files\Demo";
                ctx.SetVariable("InstallDir", ctx.InstallPath);
                ctx.NextCommand = new ScDelegateCommand(delegate(object o) { });

                ScBuilder builder = new ScBuilder(ctx, BuiltInThemes.Light());
                Canvas root = builder.Build(page);

                Label lbl = Assert.IsType<Label>(root.Children[0]);
                Assert.Equal("安装位置：C:\\Program Files\\Demo", lbl.Content);

                // 模拟用户改路径：TextBox.TextChanged 应同步 InstallDir 变量
                TextBox tb = Assert.IsType<TextBox>(root.Children[1]);
                tb.Text = @"D:\Apps\NewDemo";
                Assert.Equal(@"D:\Apps\NewDemo", ctx.InstallPath);
                Assert.Equal(@"D:\Apps\NewDemo", ctx.GetVariable("InstallDir"));
            });
        }

        [Fact]
        public void ComponentPage_HasInlineBackInstall_NoFloatingBarNeeded()
        {
            List<FeatureModel> features = new List<FeatureModel>();
            features.Add(new FeatureModel { Id = "core", Name = "核心程序", Required = true });
            features.Add(new FeatureModel { Id = "shortcut", Name = "快捷方式" });

            PageModel page = StudioBuildService.BuildComponentSelectionPage(features);
            bool hasBack = false, hasInstall = false;
            foreach (PageElement e in page.Elements)
            {
                if (e.Type == ElementTypes.Button && e.Variant == "back") hasBack = true;
                if (e.Type == ElementTypes.Button && e.Variant == "install") hasInstall = true;
            }
            Assert.True(hasBack, "组件页应自带上一步按钮（避免宿主兜底条悬浮）");
            Assert.True(hasInstall, "组件页应自带立即安装按钮（选完组件即安装，装完继续后续页）");
            Assert.Equal(2, page.Elements.FindAll(delegate(PageElement e) { return e.Type == ElementTypes.CheckBox; }).Count);
        }

        [Fact]
        public void SetupRuntime_LoadsVariables_AndGatesLicense()
        {
            string work = Path.Combine(Path.GetTempPath(), "sc-wizardfix-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                // 构造一个含许可页（带 LicenseAccepted 勾选框）+ 变量 SupportSite 的工程
                StudioProject p = new StudioProject();
                p.AppName = "DemoApp"; p.AppVersion = "1.0.0"; p.Publisher = "Acme";
                p.Variables["SupportSite"] = "https://example.com";

                PageModel lic = new PageModel();
                lic.Id = "license"; lic.Title = "许可"; lic.DesignWidth = 640; lic.DesignHeight = 440;
                lic.Elements.Add(new PageElement
                {
                    Id = "accept", Type = ElementTypes.CheckBox,
                    Binding = "LicenseAccepted", WriteVar = "LicenseAccepted",
                    Text = "我同意", X = 20, Y = 100, Width = 300, Height = 32
                });
                lic.Elements.Add(new PageElement
                {
                    Id = "site", Type = ElementTypes.Label,
                    Text = "官网：{SupportSite}", X = 20, Y = 40, Width = 400, Height = 30
                });
                p.Pages.Add(lic);

                File.WriteAllText(Path.Combine(work, "MANIFEST.json"),
                    StudioBuildService.BuildManifestForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "PAGES.json"),
                    StudioBuildService.PagesJsonForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "THEME.json"), "{\"preset\":\"Light\"}", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "bootstrap.info"),
                    "payloadDir=" + Path.Combine(work, "payload") + Environment.NewLine +
                    "silent=false" + Environment.NewLine, new UTF8Encoding(false));

                SetupRuntime rt = SetupRuntime.Load(work);

                // 工程变量灌入页面上下文：SupportSite / InstallDir 均可展开
                Assert.Equal("https://example.com", rt.Context.GetVariable("SupportSite"));
                Assert.Equal(rt.Context.InstallPath, rt.Context.GetVariable("InstallDir"));

                // 许可门禁：默认未勾选 -> Next 不可用
                Assert.True(rt.LicenseGateBlocking, "含许可页时默认应阻止前进");
                Assert.False(rt.Context.NextCommand.CanExecute(null), "未勾选同意时 NextCommand 应不可执行");

                // 勾选后门禁解除
                rt.Context.LicenseAccepted = true;
                rt.Context.SetVariable("LicenseAccepted", true);
                Assert.False(rt.LicenseGateBlocking, "勾选同意后应解除门禁");
                Assert.True(rt.Context.NextCommand.CanExecute(null), "勾选同意后 NextCommand 应可执行");
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        [Fact]
        public void SetupRuntime_WelcomePageBeforeLicense_IsNotGated()
        {
            string work = Path.Combine(Path.GetTempPath(), "sc-wizardfix-wb-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                StudioProject p = new StudioProject();
                p.AppName = "DemoApp"; p.AppVersion = "1.0"; p.Publisher = "Acme";
                // 欢迎页(索引0) 在许可页(索引1)之前
                PageModel welcome = new PageModel();
                welcome.Id = "welcome"; welcome.DesignWidth = 640; welcome.DesignHeight = 440;
                welcome.Elements.Add(new PageElement
                {
                    Id = "nextBtn", Type = ElementTypes.Button, Text = "下一步",
                    Variant = "next", X = 0, Y = 0, Width = 96, Height = 40
                });
                p.Pages.Add(welcome);
                PageModel lic = new PageModel();
                lic.Id = "license"; lic.DesignWidth = 640; lic.DesignHeight = 440;
                lic.Elements.Add(new PageElement
                {
                    Id = "accept", Type = ElementTypes.CheckBox, Text = "我同意",
                    Binding = "LicenseAccepted", WriteVar = "LicenseAccepted",
                    X = 0, Y = 0, Width = 300, Height = 32
                });
                p.Pages.Add(lic);

                File.WriteAllText(Path.Combine(work, "MANIFEST.json"),
                    StudioBuildService.BuildManifestForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "PAGES.json"),
                    StudioBuildService.PagesJsonForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "bootstrap.info"),
                    "silent=false" + Environment.NewLine, new UTF8Encoding(false));

                SetupRuntime rt = SetupRuntime.Load(work);
                // 欢迎页：即使未勾选协议，下一步也应可用（用户还没看到协议）
                Assert.Equal(0, rt.CurrentPageIndex);
                Assert.False(rt.LicenseGateBlocking);
                Assert.True(rt.Context.NextCommand.CanExecute(null));

                // 前进到许可页：此时未勾选应被拦
                rt.Context.NextCommand.Execute(null);
                Assert.Equal(1, rt.CurrentPageIndex);
                Assert.True(rt.LicenseGateBlocking);
                Assert.False(rt.Context.NextCommand.CanExecute(null));
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        [Fact]
        public void Finish_OnLastPageInWizard_TriggersInstall_ForFinishOnlyLastPage()
        {
            // U31：复现用户模板与内置 Standard 模板的缺陷——4 页向导最后一页只有 finishBtn，
            // confirm 页的 next 只翻页不安装。点 finishBtn 应在 Wizard 末页补触发安装。
            string work = Path.Combine(Path.GetTempPath(), "sc-finish-trigger-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                StudioProject p = new StudioProject();
                p.AppName = "DemoApp"; p.AppVersion = "1.0"; p.Publisher = "Acme";

                PageModel confirm = new PageModel();
                confirm.Id = "confirm"; confirm.DesignWidth = 640; confirm.DesignHeight = 440;
                confirm.Elements.Add(new PageElement { Id = "nextBtn", Type = ElementTypes.Button, Text = "下一步", Variant = "next", X = 400, Y = 340, Width = 96, Height = 40 });
                p.Pages.Add(confirm);

                PageModel finish = new PageModel();
                finish.Id = "finish"; finish.DesignWidth = 640; finish.DesignHeight = 440;
                finish.Elements.Add(new PageElement { Id = "finishBtn", Type = ElementTypes.Button, Text = "完成", Variant = "finish", X = 460, Y = 330, Width = 96, Height = 40 });
                p.Pages.Add(finish);

                File.WriteAllText(Path.Combine(work, "MANIFEST.json"), StudioBuildService.BuildManifestForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "PAGES.json"), StudioBuildService.PagesJsonForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "THEME.json"), "{\"preset\":\"Light\"}", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "bootstrap.info"), "silent=false" + Environment.NewLine, new UTF8Encoding(false));

                SetupRuntime rt = SetupRuntime.Load(work);
                Assert.Equal(InstallPhase.Wizard, rt.Context.Phase);
                Assert.Equal(2, rt.Pages.Count);

                // 点在 confirm 页的 next：不是末页，只翻页，不安装
                rt.Context.NextCommand.Execute(null);
                Assert.Equal(1, rt.CurrentPageIndex);
                Assert.True(rt.IsLastPage);
                Assert.Equal(InstallPhase.Wizard, rt.Context.Phase);

                // 点 finish 页的完成按钮（FinishCommand → Finish()）：应触发安装
                rt.Context.FinishCommand.Execute(null);
                Assert.True(rt.Context.Phase == InstallPhase.Installing ||
                            rt.Context.Phase == InstallPhase.Succeeded ||
                            rt.Context.Phase == InstallPhase.Failed,
                    "末页 finishBtn 点击应触发安装，Phase 离开 Wizard");
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        [Fact]
        public void InstallVariant_TriggersInstallThenContinuesToLaterPages()
        {
            // U32：install variant 按钮在中间页触发安装；装成功后回 Wizard 继续走配置页；
            // 只有走到真正的末页才进宿主完成页（不重复安装）。
            string work = Path.Combine(Path.GetTempPath(), "sc-install-variant-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                StudioProject p = new StudioProject();
                p.AppName = "DemoApp"; p.AppVersion = "1.0"; p.Publisher = "Acme";

                PageModel confirm = new PageModel();
                confirm.Id = "confirm"; confirm.DesignWidth = 640; confirm.DesignHeight = 440;
                confirm.Elements.Add(new PageElement { Id = "installBtn", Type = ElementTypes.Button, Text = "开始安装", Variant = "install", X = 400, Y = 340, Width = 96, Height = 40 });
                p.Pages.Add(confirm);

                PageModel config = new PageModel();
                config.Id = "postconfig"; config.DesignWidth = 640; config.DesignHeight = 440;
                config.Elements.Add(new PageElement { Id = "nextBtn", Type = ElementTypes.Button, Text = "下一步", Variant = "next", X = 400, Y = 340, Width = 96, Height = 40 });
                p.Pages.Add(config);

                PageModel finish = new PageModel();
                finish.Id = "finish"; finish.DesignWidth = 640; finish.DesignHeight = 440;
                finish.Elements.Add(new PageElement { Id = "finishBtn", Type = ElementTypes.Button, Text = "完成", Variant = "finish", X = 460, Y = 330, Width = 96, Height = 40 });
                p.Pages.Add(finish);

                string installTarget = Path.Combine(work, "target");
                Directory.CreateDirectory(installTarget);
                File.WriteAllText(Path.Combine(work, "MANIFEST.json"), StudioBuildService.BuildManifestForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "PAGES.json"), StudioBuildService.PagesJsonForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "THEME.json"), "{\"preset\":\"Light\"}", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "bootstrap.info"), "silent=false" + Environment.NewLine + "dirOverride=" + installTarget + Environment.NewLine, new UTF8Encoding(false));

                SetupRuntime rt = SetupRuntime.Load(work);
                Assert.Equal(3, rt.Pages.Count);
                Assert.Equal(0, rt.CurrentPageIndex);
                Assert.NotNull(rt.Context.InstallCommand);

                // 点 install variant：立即安装（安装无 payload，成功）
                rt.Context.InstallCommand.Execute(null);
                // 装成功后应回到 Wizard 并前进到配置页，不进宿主完成页
                Assert.Equal(InstallPhase.Wizard, rt.Context.Phase);
                Assert.Equal(1, rt.CurrentPageIndex);
                Assert.Equal("postconfig", rt.CurrentPage.Id);

                // 配置页点下一步 → 翻到 finish 页（不是安装）
                rt.Context.NextCommand.Execute(null);
                Assert.Equal(2, rt.CurrentPageIndex);
                Assert.Equal("finish", rt.CurrentPage.Id);
                Assert.Equal(InstallPhase.Wizard, rt.Context.Phase);

                // finish 页点完成 → 只进完成态，绝不重复安装
                rt.Context.FinishCommand.Execute(null);
                Assert.Equal(InstallPhase.Succeeded, rt.Context.Phase);
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        [Fact]
        public void Finish_AfterMidwayInstall_RequestsClose_NotSecondCompletionPage()
        {
            // 用户截图回归：组件页 install 装完 → 回 Wizard 到 finish 页 → 点「完成」又弹出宿主「安装完成」页。
            // 根因是 Finish() 对 _installDoneInWizard 仍走 ShowCompletion()（Phase=Succeeded → ApplyPhase 渲染第二完成页 + 兜底导航条）。
            // 修复后：有 UI 宿主订阅 CloseRequested 时只请求关窗，Phase 保持 Wizard，不再弹第二完成页。
            string work = Path.Combine(Path.GetTempPath(), "sc-finish-close-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                StudioProject p = new StudioProject();
                p.AppName = "DemoApp"; p.AppVersion = "1.0"; p.Publisher = "Acme";

                PageModel confirm = new PageModel();
                confirm.Id = "confirm"; confirm.DesignWidth = 640; confirm.DesignHeight = 440;
                confirm.Elements.Add(new PageElement { Id = "installBtn", Type = ElementTypes.Button, Text = "立即安装", Variant = "install", X = 400, Y = 340, Width = 96, Height = 40 });
                p.Pages.Add(confirm);

                PageModel finish = new PageModel();
                finish.Id = "finish"; finish.DesignWidth = 640; finish.DesignHeight = 440;
                finish.Elements.Add(new PageElement { Id = "finishBtn", Type = ElementTypes.Button, Text = "完成", Variant = "finish", X = 460, Y = 330, Width = 96, Height = 40 });
                p.Pages.Add(finish);

                string installTarget = Path.Combine(work, "target");
                Directory.CreateDirectory(installTarget);
                File.WriteAllText(Path.Combine(work, "MANIFEST.json"), StudioBuildService.BuildManifestForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "PAGES.json"), StudioBuildService.PagesJsonForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "THEME.json"), "{\"preset\":\"Light\"}", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "bootstrap.info"), "silent=false" + Environment.NewLine + "dirOverride=" + installTarget + Environment.NewLine, new UTF8Encoding(false));

                SetupRuntime rt = SetupRuntime.Load(work);
                Assert.Equal(2, rt.Pages.Count);

                // 组件页立即安装 → 装成功回 Wizard 并前进到 finish 页
                rt.Context.InstallCommand.Execute(null);
                Assert.Equal(1, rt.CurrentPageIndex);
                Assert.Equal("finish", rt.CurrentPage.Id);
                Assert.Equal(InstallPhase.Wizard, rt.Context.Phase);

                // 模拟 UI 宿主订阅关窗事件（WizardWindow 真实行为）
                int closeCount = 0;
                rt.CloseRequested += delegate(object s, EventArgs e) { closeCount++; };

                rt.Context.FinishCommand.Execute(null);
                Assert.True(closeCount == 1, "finish 应请求宿主关窗一次");
                Assert.True(rt.Context.Phase == InstallPhase.Wizard, "不应进入 Succeeded 弹第二个宿主完成页");
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        [Fact]
        public void SetupRuntime_NoLicensePage_NoGate()
        {
            string work = Path.Combine(Path.GetTempPath(), "sc-wizardfix-ng-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                StudioProject p = new StudioProject();
                p.AppName = "NoLicense"; p.AppVersion = "1.0"; p.Publisher = "Acme";
                PageModel welcome = new PageModel();
                welcome.Id = "welcome"; welcome.DesignWidth = 640; welcome.DesignHeight = 440;
                welcome.Elements.Add(new PageElement
                {
                    Id = "btn", Type = ElementTypes.Button, Text = "安装",
                    Variant = "next", X = 0, Y = 0, Width = 96, Height = 40
                });
                p.Pages.Add(welcome);

                File.WriteAllText(Path.Combine(work, "MANIFEST.json"),
                    StudioBuildService.BuildManifestForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "PAGES.json"),
                    StudioBuildService.PagesJsonForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "bootstrap.info"),
                    "silent=false" + Environment.NewLine, new UTF8Encoding(false));

                SetupRuntime rt = SetupRuntime.Load(work);
                Assert.False(rt.LicenseGateBlocking, "无许可页的工程不应设置许可门禁");
                Assert.True(rt.Context.NextCommand.CanExecute(null));
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }
    }
}
