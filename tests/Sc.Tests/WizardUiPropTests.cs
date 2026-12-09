using System.Reflection;
using System.Windows.Controls;
using SetupCraft.Launcher.Wpf;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// U20：用户 Demo 实测"点按钮页面没变化"根因——安装向导 UiSetProp 写 Text 漏了 TextBlock。
    /// </summary>
    public class WizardUiPropTests
    {
        [Fact]
        public void UiSetProp_Text_WritesScTextBlock()
        {
            Sta.Run(delegate
            {
                TextBlock block = new TextBlock { Text = "【未执行】" };
                MethodInfo method = typeof(WizardWindow).GetMethod("ApplyUiProp",
                    BindingFlags.Static | BindingFlags.NonPublic);
                Assert.NotNull(method);
                method.Invoke(null, new object[] { block, "Text", "【已执行】内联 Lua 运行成功" });
                Assert.Equal("【已执行】内联 Lua 运行成功", block.Text);
            });
        }

        [Fact]
        public void UiSetProp_Text_StillWritesContentControlAndTextBox()
        {
            Sta.Run(delegate
            {
                MethodInfo method = typeof(WizardWindow).GetMethod("ApplyUiProp",
                    BindingFlags.Static | BindingFlags.NonPublic);
                Assert.NotNull(method);

                Label label = new Label { Content = "before" };
                method.Invoke(null, new object[] { label, "Text", "after" });
                Assert.Equal("after", label.Content);

                TextBox text = new TextBox { Text = "before" };
                method.Invoke(null, new object[] { text, "Text", "after" });
                Assert.Equal("after", text.Text);
            });
        }
    }
}
