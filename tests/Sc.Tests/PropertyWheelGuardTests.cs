using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SetupCraft.Studio.Panels;
using SetupCraft.Studio.Ui;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// U19：滚动属性列表时鼠标滑过数字框/下拉框，不应误改属性、连带让画布选中态抖动。
    /// </summary>
    public class PropertyWheelGuardTests
    {
        private static MouseWheelEventArgs Wheel(int delta)
        {
            return new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta)
            {
                RoutedEvent = UIElement.PreviewMouseWheelEvent
            };
        }

        [Fact]
        public void NumberBox_WheelRequiresFocusOrExplicitEnable()
        {
            Sta.Run(delegate
            {
                NumberBox nb = new NumberBox(10, 0, 100, 1);
                FieldInfo field = typeof(NumberBox).GetField("_tb", BindingFlags.Instance | BindingFlags.NonPublic);
                TextBox tb = (TextBox)field.GetValue(nb);

                tb.RaiseEvent(Wheel(120));
                Assert.Equal(10, nb.Value, 5); // 未聚焦：滚轮交回属性列表

                nb.WheelEnabled = true;       // 宿主显式启用（headless 下确定性的焦点替身）
                tb.RaiseEvent(Wheel(120));
                Assert.Equal(11, nb.Value, 5); // 聚焦/显式启用后：滚轮步进数值
            });
        }

        [Fact]
        public void ComboBox_WheelGuard_OnlyEngagesWhenUnfocused()
        {
            Sta.Run(delegate
            {
                ComboBox cb = new ComboBox();
                cb.Items.Add("A");
                cb.Items.Add("B");
                Window win = new Window { Content = cb, Width = 220, Height = 90 };
                win.Show();
                try
                {
                    Assert.True(PropertyPanel.ShouldScrollInsteadOfChange(cb));
                    cb.Focus();
                    Assert.False(PropertyPanel.ShouldScrollInsteadOfChange(cb));
                    Assert.False(PropertyPanel.ShouldScrollInsteadOfChange(new StackPanel()));
                }
                finally
                {
                    win.Close();
                }
            });
        }
    }
}
