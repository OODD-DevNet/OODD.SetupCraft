using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Templates;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Wizard
{
    /// <summary>
    /// 5 步新建向导（docs/05 §5.2）。每一步都有默认值，用户一路"下一步"也能出可用包。
    /// ① 选模板 → ② 填信息 → ③ 选文件(可跳过) → ④ 选主题 → ⑤ 收尾。
    /// 产出 StudioProject（开箱即用的成品）。
    /// </summary>
    public sealed class NewProjectWizard : Window
    {
        private readonly BuiltinTemplates.TemplateInfo[] _templates = BuiltinTemplates.All();
        private int _step;
        private readonly StackPanel _body;
        private readonly Button _prev, _next;
        private readonly TextBlock _title;

        // 步骤控件
        private readonly ListBox _templateList;
        private readonly TextBox _appName, _appVersion, _publisher;
        private readonly ListBox _payloadList;
        private readonly List<string> _payloads = new List<string>();
        private readonly ListBox _themeList;
        private readonly CheckBox _shortcut, _uninstaller;

        public StudioProject Result { get; private set; }
        public bool Accepted { get; private set; }

        public NewProjectWizard()
        {
            Title = "新建安装包 · 5 步向导";
            Width = 560;
            Height = 440;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _title = new TextBlock { Text = "第 1 步 / 共 5 步 · 选择模板", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(20, 16, 20, 12) };
            Grid.SetRow(_title, 0);
            root.Children.Add(_title);

            _body = new StackPanel { Margin = new Thickness(20, 4, 20, 4) };
            Grid.SetRow(_body, 1);
            root.Children.Add(_body);

            _templateList = new ListBox { Height = 200, DisplayMemberPath = "Name" };
            foreach (BuiltinTemplates.TemplateInfo t in _templates) _templateList.Items.Add(t);
            _templateList.SelectedIndex = 1;

            _appName = StudioUi.Input("我的应用");
            _appVersion = StudioUi.Input("1.0.0");
            _publisher = StudioUi.Input("我的公司");
            _payloadList = new ListBox { Height = 140, AllowDrop = true };
            _payloadList.PreviewDragOver += OnPayloadDragOver;
            _payloadList.Drop += OnPayloadDrop;
            _themeList = new ListBox { Height = 180 };
            foreach (string n in BuiltInThemes.AllNames()) _themeList.Items.Add(n);
            _themeList.SelectedIndex = 0;
            _shortcut = new CheckBox { Content = "创建桌面快捷方式", IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };
            _uninstaller = new CheckBox { Content = "创建卸载程序", IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };

            StackPanel bar = new StackPanel();
            bar.Orientation = Orientation.Horizontal;
            bar.HorizontalAlignment = HorizontalAlignment.Right;
            bar.Margin = new Thickness(20, 12, 20, 16);
            // 上一步=次要 / 下一步=主操作，但两者尺寸完全一致（StudioUi 统一按钮度量）
            _prev = StudioUi.SmallButton("上一步", OnPrev, 90);
            _next = StudioUi.PrimaryButton("下一步", OnNext);
            _next.MinWidth = 90;
            _next.Margin = new Thickness(0);
            bar.Children.Add(_prev);
            bar.Children.Add(_next);
            Grid.SetRow(bar, 2);
            root.Children.Add(bar);

            Content = root;
            ShowStep();
        }

        private void ShowStep()
        {
            _body.Children.Clear();
            _title.Text = "第 " + (_step + 1) + " 步 / 共 5 步 · " + StepName();
            _prev.IsEnabled = _step > 0;
            _next.Content = _step == 4 ? "完成" : "下一步";

            switch (_step)
            {
                case 0:
                    _body.Children.Add(Label("选择一个模板（默认：标准向导）。每套都是开箱即用的成品。"));
                    _body.Children.Add(_templateList);
                    break;
                case 1:
                    _body.Children.Add(Label("产品信息（默认值可直接用）："));
                    _body.Children.Add(Field("产品名", _appName));
                    _body.Children.Add(Field("版本", _appVersion));
                    _body.Children.Add(Field("发布者", _publisher));
                    break;
                case 2:
                    _body.Children.Add(Label("添加要打包的程序文件/文件夹（一次可同时勾选多个文件与文件夹；也可直接拖到列表里，支持混合）："));
                    StackPanel fileBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                    Button addBoth = StudioUi.SmallButton("添加文件/文件夹", OnAddBoth, 150);
                    Button delFile = StudioUi.SmallButton("移除", OnRemovePayload, 60);
                    fileBtns.Children.Add(addBoth);
                    fileBtns.Children.Add(delFile);
                    _body.Children.Add(fileBtns);
                    _body.Children.Add(_payloadList);
                    break;
                case 3:
                    _body.Children.Add(Label("选择主题（默认第 1 套）："));
                    _body.Children.Add(_themeList);
                    break;
                case 4:
                    _body.Children.Add(Label("收尾选项（默认全部勾选）："));
                    _body.Children.Add(_shortcut);
                    _body.Children.Add(_uninstaller);
                    _body.Children.Add(Label("点击“完成”即创建工程；随后点击“构建”即可出包。"));
                    break;
            }
        }

        private string StepName()
        {
            return new string[] { "选择模板", "填写信息", "选择文件", "选择主题", "收尾" }[_step];
        }

        private static TextBlock Label(string text)
        {
            return new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
        }

        private static StackPanel Field(string label, Control input)
        {
            StackPanel s = new StackPanel { Margin = new Thickness(0, 2, 0, 8) };
            s.Children.Add(new TextBlock { Text = label, FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
            s.Children.Add(input);
            return s;
        }

        private void OnAddBoth(object sender, RoutedEventArgs e)
        {
            AddPayloadPaths(MultiFolderPicker.PickFilesAndFolders(this, "选择要打包的文件/文件夹（可同时多选）"));
        }

        private void OnPayloadDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnPayloadDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                AddPayloadPaths(e.Data.GetData(DataFormats.FileDrop) as string[]);
            e.Handled = true;
        }

        private void AddPayloadPaths(IEnumerable<string> paths)
        {
            if (PayloadSourcePaths.AddDistinct(_payloads, paths) > 0) RefreshPayloadList();
        }

        private void OnRemovePayload(object sender, RoutedEventArgs e)
        {
            string sel = _payloadList.SelectedItem as string;
            if (sel != null) { _payloads.Remove(sel); RefreshPayloadList(); }
        }

        private void AddPayload(string path)
        {
            if (PayloadSourcePaths.AddDistinct(_payloads, new string[] { path }) > 0) RefreshPayloadList();
        }

        private void RefreshPayloadList()
        {
            _payloadList.Items.Clear();
            foreach (string p in _payloads) _payloadList.Items.Add(p);
        }

        private void OnPrev(object sender, RoutedEventArgs e)
        {
            if (_step > 0) { _step--; ShowStep(); }
        }

        private void OnNext(object sender, RoutedEventArgs e)
        {
            if (_step < 4) { _step++; ShowStep(); return; }
            Finish();
        }

        private void Finish()
        {
            BuiltinTemplates.TemplateInfo t = _templateList.SelectedItem as BuiltinTemplates.TemplateInfo;
            StudioProject p = BuiltinTemplates.Create(t != null ? t.Id : "standard");
            p.AppName = string.IsNullOrWhiteSpace(_appName.Text) ? "我的应用" : _appName.Text.Trim();
            p.AppVersion = string.IsNullOrWhiteSpace(_appVersion.Text) ? "1.0.0" : _appVersion.Text.Trim();
            p.Publisher = string.IsNullOrWhiteSpace(_publisher.Text) ? "我的公司" : _publisher.Text.Trim();
            p.ThemeName = _themeList.SelectedItem as string ?? "Light";
            p.CreateShortcut = _shortcut.IsChecked == true;
            p.CreateUninstaller = _uninstaller.IsChecked == true;
            // 待打包文件写入工程；copyFiles.source 保持 "payload" 占位符，出包时物化，运行时正确解析
            foreach (string src in _payloads) p.PayloadSources.Add(src);
            if (p.PayloadSources.Count > 0)
            {
                bool hasCopy = false;
                foreach (InstallAction a in p.Actions)
                    if (a.Kind == ActionKinds.CopyFiles) { hasCopy = true; a.Params["source"] = "payload"; }
                if (!hasCopy)
                {
                    InstallAction ca = new InstallAction();
                    ca.Id = "a-copy"; ca.Kind = ActionKinds.CopyFiles;
                    ca.Params["source"] = "payload"; ca.Params["target"] = "{InstallDir}";
                    p.Actions.Add(ca);
                }
            }
            Result = p;
            Accepted = true;
            DialogResult = true;
            Close();
        }
    }
}
