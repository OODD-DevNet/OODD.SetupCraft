using System.Windows;
using System.Windows.Controls;
using SetupCraft.Studio.Ui;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// Studio 视觉一致性回归：primary / secondary / ghost 三种按钮必须等高、同字号、同内边距。
    /// 用户明确抱怨"primary 和 default 按钮大小不一样"，此处钉死度量，防止以后各面板各自为政。
    /// </summary>
    public class StudioUiConsistencyTests
    {
        [Fact]
        public void AllButtonVariants_ShareSameMetrics()
        {
            Sta.Run(delegate
            {
                Button primary = StudioUi.PrimaryButton("构建出包", null);
                Button secondary = StudioUi.SmallButton("取消", null, 60);
                Button ghost = StudioUi.GhostButton("保存", null, 60);

                Assert.Equal(StudioUi.ButtonHeight, primary.Height);
                Assert.Equal(StudioUi.ButtonHeight, secondary.Height);
                Assert.Equal(StudioUi.ButtonHeight, ghost.Height);
                Assert.Equal(primary.Height, secondary.Height);
                Assert.Equal(primary.Height, ghost.Height);

                Assert.Equal(StudioUi.ButtonFontSize, primary.FontSize);
                Assert.Equal(StudioUi.ButtonFontSize, secondary.FontSize);
                Assert.Equal(StudioUi.ButtonFontSize, ghost.FontSize);

                Assert.Equal(StudioUi.ButtonPaddingX, ((Thickness)primary.Padding).Left);
                Assert.Equal(StudioUi.ButtonPaddingX, ((Thickness)secondary.Padding).Left);
                Assert.Equal(StudioUi.ButtonPaddingX, ((Thickness)ghost.Padding).Left);

                // 圆角来自共享 ControlTemplate（视觉一致性），三种变体各自缓存但结构等价
                Assert.NotNull(primary.Template);
                Assert.NotNull(secondary.Template);
                Assert.NotNull(ghost.Template);
            });
        }

        [Fact]
        public void Input_HeightMatchesButton_NoRaggedRows()
        {
            Sta.Run(delegate
            {
                TextBox input = StudioUi.Input("test");
                Button button = StudioUi.PrimaryButton("确定", null);
                Assert.Equal(button.Height, input.Height);
            });
        }
    }
}
