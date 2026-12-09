using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SetupCraft.Studio.Ui;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// U28：属性面板输入框打字时画布选中不丢失、复制粘贴生效。
    /// 根因：全局 PreviewKeyDown 的焦点判定只看 e.OriginalSource，复合控件里会漏判，
    /// 且 Ctrl+Z/Y 分支在焦点检查之前——导致文本框内的编辑键被画布快捷键抢走。
    /// </summary>
    public class U28KeyboardFocusTests
    {
        private static bool IsTextEditing(DependencyObject o)
        {
            MethodInfo m = typeof(SetupCraft.Studio.Shell.MainWindow).GetMethod("IsTextEditing",
                BindingFlags.Static | BindingFlags.NonPublic);
            return (bool)m.Invoke(null, new object[] { o });
        }

        [Fact]
        public void IsTextEditing_RecognizesAllInputControls()
        {
            Sta.Run(delegate
            {
                Assert.True(IsTextEditing(new TextBox()));
                Assert.True(IsTextEditing(new RichTextBox()));
                Assert.True(IsTextEditing(new ComboBox()));
                Assert.True(IsTextEditing(new PasswordBox()));
                Assert.False(IsTextEditing(new StackPanel()));
                Assert.False(IsTextEditing(new Button()));
            });
        }

        [Fact]
        public void IsTextEditing_CompositeNumberBox_InnerTextBoxRecognized()
        {
            Sta.Run(delegate
            {
                NumberBox nb = new NumberBox(1, -100, 100, 1);
                // 找到内部 TextBox，确认从它自身判定为文本编辑
                TextBox inner = FindFirst<TextBox>(nb);
                Assert.NotNull(inner);
                Assert.True(IsTextEditing(inner));
            });
        }

        private static T FindFirst<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) return null;
            if (root is T) return (T)root;
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                DependencyObject d = child as DependencyObject;
                if (d == null) continue;
                T found = FindFirst<T>(d);
                if (found != null) return found;
            }
            return null;
        }
    }
}
