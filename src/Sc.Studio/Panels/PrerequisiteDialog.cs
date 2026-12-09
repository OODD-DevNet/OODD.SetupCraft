using System;
using System.Windows;
using System.Windows.Controls;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 外部依赖编辑对话框（v1.3.4）：Id / 名称 / when 检测条件 / 载荷相对路径 /
    /// 安装命令 / 成功码 / 安装后需重启。直接把字段写回传入的活 Prerequisite 对象。
    /// </summary>
    public sealed class PrerequisiteDialog : Window
    {
        private readonly Prerequisite _pre;
        private readonly TextBox _id, _name, _when, _payload, _command, _success;
        private readonly CheckBox _restart;

        public PrerequisiteDialog(Prerequisite pre)
        {
            _pre = pre;
            Title = "编辑外部依赖";
            Width = 600;
            MinWidth = 520;
            SizeToContent = SizeToContent.Height;
            MinHeight = 360;
            MaxHeight = 700;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = StudioUi.B(StudioUi.Shell);

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border header = StudioUi.PanelHeader("依赖 · " + (string.IsNullOrEmpty(pre.Id) ? "新依赖" : pre.Id), StudioUi.ActionHead, "");
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            StackPanel body = new StackPanel { Margin = new Thickness(16, 12, 16, 8) };
            _id = StudioUi.Input(pre.Id);
            _name = StudioUi.Input(pre.Name);
            _when = StudioUi.Input(pre.When);
            _payload = StudioUi.Input(pre.PayloadPath);
            _command = StudioUi.Input(pre.InstallCommand);
            _success = StudioUi.Input(pre.SuccessCodes);
            _restart = new CheckBox
            {
                Content = "安装成功后标记需要重启（适配 VC++/.NET 依赖返回 0 但仍需重启）",
                IsChecked = pre.RequiresRestart,
                Margin = new Thickness(0, 6, 0, 6)
            };
            body.Children.Add(StudioUi.FieldRow("Id", _id));
            body.Children.Add(StudioUi.FieldRow("名称", _name));
            body.Children.Add(StudioUi.FieldRow("检测条件", _when));
            body.Children.Add(StudioUi.FieldRow("载荷路径", _payload));
            body.Children.Add(StudioUi.FieldRow("安装命令", _command));
            body.Children.Add(StudioUi.FieldRow("成功码", _success));
            body.Children.Add(_restart);
            body.Children.Add(StudioUi.Hint(
                "检测条件（when）：留空=总是安装；如 VcRedistInstalled != true。"
                + " 条件变量须由前置探测动作/页面脚本提供，构建期不检测目标机。"));
            body.Children.Add(StudioUi.Hint(
                "载荷路径：相对 PAYLOAD 根（如 redist\\vc.exe），空=外链命令不纳入载荷。"
                + " 其首段目录名须与「打包文件」里的源目录名一致（CopyTree 以源目录名落 PAYLOAD），否则运行时找不到文件。"));
            body.Children.Add(StudioUi.Hint(
                "安装命令支持 {InstallDir}/{PayloadDir} 占位符；成功码默认 0,3010（3010=需重启）。"));
            sv.Content = body;
            Grid.SetRow(sv, 1);
            root.Children.Add(sv);

            StackPanel bar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(12, 10, 12, 12)
            };
            bar.Children.Add(StudioUi.SmallButton("取消", delegate(object s, RoutedEventArgs e) { DialogResult = false; Close(); }, 60));
            bar.Children.Add(StudioUi.PrimaryButton("确定", OnOk));
            Grid.SetRow(bar, 2);
            root.Children.Add(bar);

            Content = root;
        }

        private void OnOk(object sender, RoutedEventArgs e)
        {
            _pre.Id = (_id.Text ?? string.Empty).Trim();
            _pre.Name = (_name.Text ?? string.Empty).Trim();
            _pre.When = (_when.Text ?? string.Empty).Trim();
            _pre.PayloadPath = (_payload.Text ?? string.Empty).Trim();
            _pre.InstallCommand = (_command.Text ?? string.Empty).Trim();
            _pre.SuccessCodes = (_success.Text ?? string.Empty).Trim();
            if (_pre.SuccessCodes.Length == 0) _pre.SuccessCodes = "0,3010";
            _pre.RequiresRestart = _restart.IsChecked == true;
            DialogResult = true;
            Close();
        }
    }
}
