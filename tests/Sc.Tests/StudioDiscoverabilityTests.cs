using System;
using System.Linq;
using System.Windows;
using SetupCraft.Core.Context;
using SetupCraft.Core.Model;
using SetupCraft.Launcher.Wpf;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Templates;
using SetupCraft.UI.Wpf.Builder;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 可发现性/布局回归（用户反馈三连）：
    /// 1. 安装器 chrome 必须内嵌到设计卡片（不能锚在窗口边缘飘出去）
    /// 2. 按钮元素的 Variant（导航动作）必须有可见下拉配置入口
    /// 3. 工程变量表（{SupportSite} 等）必须能在 Studio 里编辑，且大小写不敏感解析
    /// </summary>
    public class StudioDiscoverabilityTests
    {
        // 与 PropertyPanel.AddButtonActionSection 保持同步的选择项
        internal static readonly string[] EditorVariantValues = { "", "next", "back", "cancel", "finish" };

        [Fact]
        public void InstallerChrome_InsetFromWindowEdge_NotFloatingOutside()
        {
            // WizardWindow 的页面 host Margin=20（设计卡片边界）；chrome 内缩必须 > 该值，
            // 否则语言下拉/关闭按钮会落进卡片外的透明区，看起来"飘在窗口外"。
            Assert.True(WizardWindow.ChromeInset > 20,
                "chrome 内缩 " + WizardWindow.ChromeInset + " 不大于页面 host 内缩 20，会飘到卡片外");
        }

        [Fact]
        public void ButtonVariant_Values_AreRecognizedNavActions()
        {
            PageElement btn = new PageElement { Type = ElementTypes.Button, Variant = "next" };
            Assert.True(ScBuilder.IsNavigationElement(btn));
            Assert.True(EditorVariantValues.Contains("next"));
            Assert.True(EditorVariantValues.Contains("back"));
            Assert.True(EditorVariantValues.Contains("cancel"));
            Assert.True(EditorVariantValues.Contains("finish"));
        }

        [Fact]
        public void ProjectVariables_RoundTrip_IncludesSupportSite()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            p.Variables["SupportSite"] = "https://support.contoso.com";
            p.Variables["LicenseText"] = "EULA";

            StudioProject restored = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(p));
            Assert.Equal("https://support.contoso.com", restored.Variables["SupportSite"]);
            Assert.Equal("EULA", restored.Variables["LicenseText"]);
        }

        [Fact]
        public void ContextVariables_AreCaseInsensitive_SoLowercasePlaceholderResolves()
        {
            Sta.Run(delegate
            {
                IScPageContext ctx = new ScPageContext();
                ctx.SetVariable("SupportSite", "https://example.com");
                Assert.Equal("https://example.com", ctx.GetVariable("supportsite"));
                Assert.Equal("https://example.com", ctx.GetVariable("SUPPORTSITE"));
            });
        }

        [Fact]
        public void SetPropertyCommand_EditsVariant_AndUndoRestores()
        {
            PageElement button = new PageElement { Id = "btn", Type = ElementTypes.Button, Variant = string.Empty };
            SetPropertyCommand cmd = new SetPropertyCommand(button, "Variant", "next");
            cmd.Do();
            Assert.Equal("next", button.Variant);
            cmd.Undo();
            Assert.Equal(string.Empty, button.Variant);
        }
    }
}
