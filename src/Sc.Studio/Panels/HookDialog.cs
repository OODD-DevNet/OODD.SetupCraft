using System;
using System.Windows;
using System.Windows.Controls;
using SetupCraft.Core.Plan;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>钩子编辑对话框：时机 / 命令 / 条件 / 失败策略 / 动作过滤。</summary>
    public sealed class HookDialog : Window
    {
        private readonly HookDef _hook;
        private readonly ComboBox _point;
        private readonly TextBox _command, _when, _filter, _timeout;
        private readonly CheckBox _continue;

        public HookDialog(HookDef hook)
        {
            _hook = hook;
            Title = "编辑生命周期钩子";
            Width = 520;
            MinWidth = 460;
            // 高度随内容自适应并允许拖动改大小：固定 340 + NoResize 会让底部按钮孤零零悬在空白里
            SizeToContent = SizeToContent.Height;
            MinHeight = 300;
            MaxHeight = 620;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = StudioUi.B(StudioUi.Shell);

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border header = StudioUi.PanelHeader("钩子 · " + hook.Id, StudioUi.ActionHead, "");
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            StackPanel body = new StackPanel { Margin = new Thickness(16, 12, 16, 8) };
            _point = new ComboBox { Height = 26, FontSize = 11 };
            foreach (string p in HookPoints.All()) _point.Items.Add(p);
            _point.SelectedItem = hook.Point;
            _command = StudioUi.Input(hook.Command);
            _when = StudioUi.Input(hook.When);
            _filter = StudioUi.Input(hook.ActionFilter);
            _timeout = StudioUi.Input(hook.TimeoutMs > 0 ? hook.TimeoutMs.ToString() : string.Empty);
            _continue = new CheckBox { Content = "失败时继续安装（否则视为安装失败）", IsChecked = hook.ContinueOnError, Margin = new Thickness(0, 6, 0, 6) };
            body.Children.Add(StudioUi.FieldRow("时机", _point));
            body.Children.Add(StudioUi.FieldRow("命令", _command));
            body.Children.Add(StudioUi.FieldRow("条件", _when));
            body.Children.Add(StudioUi.FieldRow("动作过滤", _filter));
            body.Children.Add(StudioUi.FieldRow("超时(ms)", _timeout));
            body.Children.Add(_continue);
            body.Children.Add(StudioUi.Hint("命令支持 {InstallDir} 等变量；条件如 osIs('windows')；动作过滤只对每步前后生效。超时 0 或留空=不限（适合数分钟的长命令），>0 超时后终止命令并判钩子失败。"));
            sv.Content = body;
            Grid.SetRow(sv, 1);
            root.Children.Add(sv);

            StackPanel bar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(12, 10, 12, 12)
            };
            // Windows 规范：取消在左、主操作在右
            bar.Children.Add(StudioUi.SmallButton("取消", delegate(object s, RoutedEventArgs e) { DialogResult = false; Close(); }, 60));
            bar.Children.Add(StudioUi.PrimaryButton("确定", OnOk));
            Grid.SetRow(bar, 2);
            root.Children.Add(bar);

            Content = root;
        }

        private void OnOk(object sender, RoutedEventArgs e)
        {
            _hook.Point = _point.SelectedItem as string ?? HookPoints.BeforeInstall;
            _hook.Command = _command.Text ?? string.Empty;
            _hook.When = _when.Text ?? string.Empty;
            _hook.ActionFilter = _filter.Text ?? string.Empty;
            int timeout;
            if (!int.TryParse((_timeout.Text ?? string.Empty).Trim(), out timeout) || timeout < 0) timeout = 0;
            _hook.TimeoutMs = timeout;
            _hook.ContinueOnError = _continue.IsChecked == true;
            DialogResult = true;
            Close();
        }
    }
}
