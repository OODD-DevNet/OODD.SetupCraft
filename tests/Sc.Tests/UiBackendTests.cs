using System;
using System.Windows.Controls;
using SetupCraft.Core.Context;
using SetupCraft.Core.Model;
using SetupCraft.Core.Serialization;
using SetupCraft.UI.Abstractions.Contracts;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.UI.Wpf.Backend;
using SetupCraft.UI.Wpf.Builder;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// UI 承载体契约与 Sc.Builder 测试。
    /// 验证"UI 只是承载体、可换后端"的架构在代码层成立。
    /// </summary>
    public class UiBackendTests
    {
        [Fact]
        public void BackendRegistry_ResolvesById_CoreUnchangedWhenSwapping()
        {
            ScUiBackendRegistry r = new ScUiBackendRegistry();
            r.Register(new WpfUiBackend());
            Assert.Equal("wpf", r.Resolve("wpf").Id);
            Assert.Null(r.Resolve("avalonia")); // 未注册时返回 null，宿主据此降级
            Assert.Single(r.RegisteredIds());
        }

        [Fact]
        public void WpfBackend_HasExpectedCapabilities()
        {
            WpfUiBackend b = new WpfUiBackend();
            Assert.True(b.IsAvailable);
            Assert.True(b.Capabilities.SupportsIme);       // 自建 TextBox 保 IME
            Assert.True(b.Capabilities.SupportsThemes);
        }

        [Fact]
        public void ScBuilder_BuildsVisualTree_WithAbsolutePositioning()
        {
            Sta.Run(delegate
            {
                string json = "{\"id\":\"p\",\"title\":\"t\",\"designWidth\":640,\"designHeight\":440," +
                    "\"elements\":[" +
                    "{\"type\":\"ScLabel\",\"x\":10,\"y\":20,\"width\":100,\"height\":30,\"text\":\"hi\"}," +
                    "{\"type\":\"ScTextBox\",\"x\":50,\"y\":80,\"width\":200,\"height\":36,\"binding\":\"InstallPath\"}," +
                    "{\"type\":\"ScButton\",\"x\":100,\"y\":200,\"width\":90,\"height\":40,\"text\":\"next\",\"variant\":\"next\"}" +
                    "]}";
                PageModel page = PageModelSerializer.Deserialize(json);
                ScPageContext ctx = new ScPageContext();
                ctx.InstallPath = @"D:\Apps\Demo";
                ctx.NextCommand = new ScDelegateCommand(delegate(object o) { });

                ScBuilder builder = new ScBuilder(ctx, BuiltInThemes.Light());
                Canvas root = builder.Build(page);

                Assert.Equal(3, root.Children.Count);
                Assert.Equal(640, root.Width);
                Assert.Equal(10, Canvas.GetLeft(root.Children[0]));
                Assert.Equal(20, Canvas.GetTop(root.Children[0]));

                TextBox tb = Assert.IsType<TextBox>(root.Children[1]);
                Assert.Equal(@"D:\Apps\Demo", tb.Text); // 绑定求值生效

                Button btn = Assert.IsType<Button>(root.Children[2]);
                Assert.NotNull(btn.Command); // 命令绑定（IScCommand -> ICommand 适配器）
            });
        }

        [Fact]
        public void ScBuilder_RejectsNonWhitelisted_AtBuildTime_O44()
        {
            Sta.Run(delegate
            {
                PageModel p = new PageModel();
                p.Elements.Add(new PageElement { Type = "WebBrowser" });
                ScBuilder builder = new ScBuilder(new ScPageContext(), BuiltInThemes.Light());
                Assert.Throws<UnsupportedElementException>(delegate { builder.Build(p); });
            });
        }

        [Fact]
        public void Themes_AllProvide24Tokens()
        {
            foreach (string name in BuiltInThemes.AllNames())
            {
                ScThemeTokens t = BuiltInThemes.ByName(name);
                Assert.NotNull(t.FontFamily);
                Assert.Equal(24, ScThemeTokens.TokenCount);
            }
            // 深色主题确实改变了表面色
            Assert.NotEqual(BuiltInThemes.Light().Surface, BuiltInThemes.Dark().Surface);
        }
    }
}
