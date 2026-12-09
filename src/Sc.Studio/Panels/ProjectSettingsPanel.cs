using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Core.Install;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 工程属性面板：左侧 5 类导航（产品/安装/卸载/控制面板/发布签名），右侧只显示当前一类。
    /// v2.3 整理：此前 8 个分区 + 每段长说明全堆在一个滚动条里，视觉噪音大；现在
    /// 详细解释收进控件 ToolTip，保存栏固定在底部不随内容滚动。
    /// 直接改 StudioProject 活对象（非命令型编辑，与 PayloadPanel/HookPanel 同口径），
    /// 保存时 NotifyProjectChanged 让各面板与标题栏同步。
    /// </summary>
    public sealed class ProjectSettingsPanel : UserControl
    {
        private readonly StudioViewModel _vm;
        private readonly TextBox _appName, _appVersion, _publisher, _installDirHint, _applicationIcon;
        private readonly CheckBox _createShortcut, _createUninstaller;
        private readonly CheckBox _appendDirNameOnBrowse;
        // v1.3.1：升级策略
        private readonly ComboBox _upgradePolicy;
        // v2.0：组件级增量维护
        private readonly CheckBox _enableComponentModify, _showModifyInControlPanel, _confirmOnUninstall, _enableUninstallWizard;
        // 控制面板「程序和功能」展示元数据
        private readonly TextBox _supportUrl, _helpUrl, _updateUrl;
        private readonly TextBox _license, _cert, _password, _timestamp;
        // v1.2.5：双签名 / 签名后完整性自检
        private readonly CheckBox _dualSign, _verifyAfter;
        // Issue #5：完成后运行程序（Path 为空=不启用）
        private readonly TextBox _runAfterPath, _runAfterArgs, _runAfterWorkDir;
        private readonly ListBox _nav;
        private readonly ContentControl _pageHost;
        private readonly List<StackPanel> _pages;
        private bool _loading;

        public ProjectSettingsPanel(StudioViewModel vm)
        {
            _vm = vm;

            // ---- 控件先全部建好（字段全部 readonly），再造页面塞进去 ----
            _appName = StudioUi.Input("");
            _appVersion = StudioUi.Input("");
            _publisher = StudioUi.Input("");
            _installDirHint = StudioUi.Input("");
            _applicationIcon = StudioUi.Input("");
            Tip(_appName, "安装包标题与卸载项显示名。");
            Tip(_appVersion, "版本号，参与升级策略判定与卸载项显示。");
            Tip(_publisher, "发布者，显示在控制面板卸载项与安装包元数据。");
            Tip(_installDirHint, "默认安装目录名（不含父路径）。浏览选择父目录后若开启自动追加，将追加此名称作为最终安装目录。");

            _appendDirNameOnBrowse = Opt("选择父目录后自动追加默认目录名",
                "开启：浏览选 D:\\Installed 会追加成 D:\\Installed\\<默认目录名>；关闭：选到的目录原样作为安装目录。追加内容即上方「默认目录名」，可自由修改。");

            _createShortcut = Opt("创建桌面/开始菜单快捷方式",
                "安装时同时创建桌面与开始菜单快捷方式；目标指向安装目录内的主程序。");
            _createUninstaller = Opt("注册卸载项（uninstall.exe）",
                "写入控制面板「程序和功能」卸载入口；关闭后只能手动运行卸载器。");

            _upgradePolicy = new ComboBox { Width = 280 };
            _upgradePolicy.Items.Add("upgrade — 允许升级，阻止降级");
            _upgradePolicy.Items.Add("force — 允许任意版本覆盖");
            _upgradePolicy.Items.Add("coexist — 已装时建议共存");
            _upgradePolicy.Items.Add("block — 已装即拒绝");
            Tip(_upgradePolicy, "upgrade：允许升级/阻止降级（默认）；force：允许降级；coexist：建议装到不同目录；block：已装即拒绝。");

            _enableComponentModify = Opt("启用组件级增量维护",
                "同版本重装时按 setupcraft-components.json 差异只装变化组件；需先在「组件」页定义组件。");
            _showModifyInControlPanel = Opt("控制面板显示“更改”入口",
                "写入 ARP NoModify=0 与 ModifyPath；需同时启用组件级增量维护。");
            _confirmOnUninstall = Opt("卸载前弹出确认框",
                "控制面板卸载或双击 uninstall.exe 时先确认，默认按钮为「否」防误点；命令行 /S 始终静默。");
            _enableUninstallWizard = Opt("启用卸载导引页面",
                "卸载时显示与安装类似的导引页；关闭后回退旧确认框。命令行 /S 始终静默。");

            _supportUrl = StudioUi.Input("");
            _helpUrl = StudioUi.Input("");
            _updateUrl = StudioUi.Input("");
            Tip(_supportUrl, "控制面板选中产品时底部显示的「支持链接」，留空不显示。");
            Tip(_helpUrl, "控制面板显示的帮助链接，留空不显示。");
            Tip(_updateUrl, "控制面板显示的更新信息链接，留空不显示。");

            _license = StudioUi.Input("");
            _license.AcceptsReturn = true;
            _license.TextWrapping = TextWrapping.Wrap;
            _license.Height = 132;
            _license.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Tip(_license, "留空=安装流程不显示许可步骤；填写后原样显示在许可页。");

            _runAfterPath = StudioUi.Input("");
            _runAfterArgs = StudioUi.Input("");
            _runAfterWorkDir = StudioUi.Input("");
            Tip(_runAfterPath, "安装成功后自动启动的程序；留空=不启用，支持 {InstallDir} 变量。");
            Tip(_runAfterArgs, "传给该程序的命令行参数，支持变量占位符。");
            Tip(_runAfterWorkDir, "启动该程序时的工作目录，支持变量占位符。");

            _cert = StudioUi.Input("");
            _password = StudioUi.Input("");
            _timestamp = StudioUi.Input("");
            Tip(_cert, "Authenticode pfx 路径；留空=不签名（开发期合法）。");
            Tip(_password, "pfx 密码；正式发布建议改用 CLI 参数覆盖。");
            Tip(_timestamp, "时间戳服务器 URL，留空=不打时间戳。");
            _dualSign = Opt("双签名（SHA1 主签 + SHA256 追加）", "兼容旧系统的双签名策略。");
            _verifyAfter = Opt("签名后验签自检", "verify /pa，验签失败即构建失败。");

            // ---- 分类页面 ----
            _pages = new List<StackPanel>
            {
                BuildProductPage(),
                BuildInstallPage(),
                BuildUninstallPage(),
                BuildControlPanelPage(),
                BuildPublishPage()
            };

            DockPanel root = new DockPanel { Background = Brushes.White };
            Border header = StudioUi.PanelHeader("工程设置", StudioUi.ActionHead, "setupcraft.json");
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            // 保存栏在底部固定，不再需要滚到长页面末尾才看得到。
            Border footer = new Border
            {
                Background = Brushes.White,
                BorderBrush = StudioUi.B(StudioUi.Line),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(14, 8, 14, 8)
            };
            StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal };
            bar.Children.Add(StudioUi.PrimaryButton("保存设置", OnSave));
            TextBar(bar, "改动需点保存才写入工程");
            footer.Child = bar;
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            Grid main = new Grid();
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(158) });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _nav = new ListBox
            {
                Style = StudioUi.NavListStyle(),
                BorderThickness = new Thickness(0, 0, 1, 0),
                BorderBrush = StudioUi.B(StudioUi.Line),
                SelectedIndex = 0
            };
            _nav.Items.Add("产品信息");
            _nav.Items.Add("安装行为");
            _nav.Items.Add("卸载与维护");
            _nav.Items.Add("控制面板信息");
            _nav.Items.Add("发布与签名");
            Grid.SetColumn(_nav, 0);
            main.Children.Add(_nav);

            _pageHost = new ContentControl();
            ScrollViewer sv = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _pageHost
            };
            Grid.SetColumn(sv, 1);
            main.Children.Add(sv);
            root.Children.Add(main);

            _nav.SelectionChanged += delegate(object s, SelectionChangedEventArgs e)
            {
                if (_nav.SelectedIndex >= 0 && _nav.SelectedIndex < _pages.Count)
                    _pageHost.Content = _pages[_nav.SelectedIndex];
            };
            _pageHost.Content = _pages[0];
            Content = root;

            _vm.ProjectChanged += delegate(object s, EventArgs e) { Load(); };
            Load();
        }

        // ---------- 分类页构造 ----------

        private StackPanel BuildProductPage()
        {
            StackPanel p = Page("产品信息", "决定安装包标题、默认目录与图标；图标留空时使用内置默认图标。");
            p.Children.Add(StudioUi.FieldRow("产品名", _appName));
            p.Children.Add(StudioUi.FieldRow("版本", _appVersion));
            p.Children.Add(StudioUi.FieldRow("发布者", _publisher));
            p.Children.Add(StudioUi.FieldRow("默认目录名", _installDirHint));
            p.Children.Add(StudioUi.FieldRow("", _appendDirNameOnBrowse));

            p.Children.Add(StudioUi.FieldRow("安装包图标",
                StudioFieldEditors.BrowseFile(_applicationIcon, "选择安装包图标", "图标文件 (*.ico)|*.ico|所有文件 (*.*)|*.*")));
            return p;
        }

        private StackPanel BuildInstallPage()
        {
            StackPanel p = Page("安装行为", "快捷方式、版本升级策略，以及安装完成后的自动启动。");
            p.Children.Add(StudioUi.FieldRow("", _createShortcut));
            p.Children.Add(StudioUi.FieldRow("", _createUninstaller));
            p.Children.Add(StudioUi.FieldRow("升级策略", _upgradePolicy));
            p.Children.Add(StudioUi.SectionTitle("安装完成后运行"));
            p.Children.Add(StudioUi.FieldRow("程序路径",
                StudioFieldEditors.BrowseFile(_runAfterPath, "选择安装后运行的程序", "可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*")));
            p.Children.Add(StudioUi.FieldRow("命令行参数", _runAfterArgs));
            p.Children.Add(StudioUi.FieldRow("工作目录", StudioFieldEditors.BrowseFolder(_runAfterWorkDir, "选择工作目录")));
            return p;
        }

        private StackPanel BuildUninstallPage()
        {
            StackPanel p = Page("卸载与维护", "组件级增量、控制面板更改入口、卸载确认与卸载向导。");
            p.Children.Add(StudioUi.FieldRow("", _enableComponentModify));
            p.Children.Add(StudioUi.FieldRow("", _showModifyInControlPanel));
            p.Children.Add(StudioUi.FieldRow("", _confirmOnUninstall));
            p.Children.Add(StudioUi.FieldRow("", _enableUninstallWizard));
            StackPanel btn = new StackPanel { Orientation = Orientation.Horizontal };
            btn.Children.Add(StudioUi.SmallButton("载入默认卸载页",
                delegate(object s, RoutedEventArgs e) { OnLoadDefaultUninstallPages(); }, 132));
            p.Children.Add(StudioUi.FieldRow("自定义页面", btn));
            Tip(btn, "在左侧「页面流」下拉切到“卸载页”即可像安装页一样编辑；留空则使用内置默认页。");
            return p;
        }

        private StackPanel BuildControlPanelPage()
        {
            StackPanel p = Page("控制面板信息", "「程序和功能」中选中产品时，底部展示的链接；留空不显示。");
            p.Children.Add(StudioUi.FieldRow("支持链接", _supportUrl));
            p.Children.Add(StudioUi.FieldRow("帮助链接", _helpUrl));
            p.Children.Add(StudioUi.FieldRow("更新信息", _updateUrl));
            return p;
        }

        private StackPanel BuildPublishPage()
        {
            StackPanel p = Page("发布与签名", "许可文本与 Authenticode 签名；开发期可不签名。");
            p.Children.Add(StudioUi.SectionTitle("许可协议文本"));
            p.Children.Add(_license);
            p.Children.Add(StudioUi.SectionTitle("Authenticode 签名（可选）"));
            p.Children.Add(StudioUi.FieldRow("证书 pfx",
                StudioFieldEditors.BrowseFile(_cert, "选择 Authenticode pfx 证书", "证书文件 (*.pfx;*.p12)|*.pfx;*.p12|所有文件 (*.*)|*.*")));
            p.Children.Add(StudioUi.FieldRow("证书密码", _password));
            p.Children.Add(StudioUi.FieldRow("时间戳 URL", _timestamp));
            p.Children.Add(StudioUi.FieldRow("", _dualSign));
            p.Children.Add(StudioUi.FieldRow("", _verifyAfter));
            return p;
        }

        // ---------- 小工具 ----------

        private static CheckBox Opt(string text, string tip)
        {
            CheckBox c = new CheckBox
            {
                Content = text,
                Foreground = StudioUi.B(StudioUi.Ink),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 2)
            };
            c.ToolTip = tip;
            return c;
        }

        private static void Tip(FrameworkElement e, string tip) { e.ToolTip = tip; }

        private static StackPanel Page(string title, string subtitle)
        {
            StackPanel p = new StackPanel { Margin = new Thickness(16, 12, 16, 16) };
            p.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = StudioUi.B(StudioUi.Ink),
                Margin = new Thickness(0, 0, 0, 4)
            });
            p.Children.Add(StudioUi.Hint(subtitle));
            return p;
        }

        private static void TextBar(Panel parent, string text)
        {
            parent.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 11,
                Foreground = StudioUi.B(StudioUi.Muted),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            });
        }

        // ---------- 数据绑定（字段与行为保持原样） ----------

        private void Load()
        {
            _loading = true;
            try
            {
                if (_vm.Project == null)
                {
                    _appName.Text = _appVersion.Text = _publisher.Text = _installDirHint.Text = string.Empty;
                    _applicationIcon.Text = string.Empty;
                    _license.Text = _cert.Text = _password.Text = _timestamp.Text = string.Empty;
                    _dualSign.IsChecked = false;
                    _verifyAfter.IsChecked = true;
                    _runAfterPath.Text = _runAfterArgs.Text = _runAfterWorkDir.Text = string.Empty;
                    _createShortcut.IsChecked = _createUninstaller.IsChecked = false;
                    _appendDirNameOnBrowse.IsChecked = true;
                    _upgradePolicy.SelectedIndex = 0;
                    _enableComponentModify.IsChecked = false;
                    _showModifyInControlPanel.IsChecked = false;
                    _confirmOnUninstall.IsChecked = true;
                    _enableUninstallWizard.IsChecked = true;
                    _supportUrl.Text = _helpUrl.Text = _updateUrl.Text = string.Empty;
                    return;
                }
                _appName.Text = _vm.Project.AppName ?? string.Empty;
                _appVersion.Text = _vm.Project.AppVersion ?? string.Empty;
                _publisher.Text = _vm.Project.Publisher ?? string.Empty;
                _installDirHint.Text = _vm.Project.InstallDirHint ?? string.Empty;
                _appendDirNameOnBrowse.IsChecked = _vm.Project.AppendDirNameOnBrowse;
                _applicationIcon.Text = _vm.Project.ApplicationIcon ?? string.Empty;
                _createShortcut.IsChecked = _vm.Project.CreateShortcut;
                _createUninstaller.IsChecked = _vm.Project.CreateUninstaller;
                string up = SetupCraft.Core.Install.InstallVersionStrategies.Normalize(_vm.Project.UpgradePolicy);
                _upgradePolicy.SelectedIndex = up == "force" ? 1 : up == "coexist" ? 2 : up == "block" ? 3 : 0;
                _enableComponentModify.IsChecked = _vm.Project.EnableComponentModify;
                _showModifyInControlPanel.IsChecked = _vm.Project.ShowModifyInControlPanel;
                _confirmOnUninstall.IsChecked = _vm.Project.ConfirmOnUninstall;
                _enableUninstallWizard.IsChecked = _vm.Project.EnableUninstallWizard;
                _supportUrl.Text = _vm.Project.SupportUrl ?? string.Empty;
                _helpUrl.Text = _vm.Project.HelpUrl ?? string.Empty;
                _updateUrl.Text = _vm.Project.UpdateUrl ?? string.Empty;
                string license;
                _license.Text = _vm.Project.Variables.TryGetValue("LicenseText", out license) ? license : string.Empty;
                _cert.Text = _vm.Project.SignCertPath ?? string.Empty;
                _password.Text = _vm.Project.SignPassword ?? string.Empty;
                _timestamp.Text = _vm.Project.SignTimestampUrl ?? string.Empty;
                _dualSign.IsChecked = _vm.Project.SignDualSign;
                _verifyAfter.IsChecked = _vm.Project.SignVerifyAfter;
                _runAfterPath.Text = _vm.Project.RunAfterFinishPath ?? string.Empty;
                _runAfterArgs.Text = _vm.Project.RunAfterFinishArgs ?? string.Empty;
                _runAfterWorkDir.Text = _vm.Project.RunAfterFinishWorkDir ?? string.Empty;
            }
            finally { _loading = false; }
        }

        private void OnBrowseIcon()
        {
            Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
            dlg.Title = "选择安装包图标";
            dlg.Filter = "图标文件 (*.ico)|*.ico|所有文件 (*.*)|*.*";
            string current = _applicationIcon.Text.Trim();
            if (!string.IsNullOrEmpty(current) && File.Exists(current))
            {
                dlg.InitialDirectory = Path.GetDirectoryName(current);
                dlg.FileName = Path.GetFileName(current);
            }
            if (dlg.ShowDialog(Window.GetWindow(this)) == true) _applicationIcon.Text = dlg.FileName;
        }

        private void OnLoadDefaultUninstallPages()
        {
            if (_vm.Project == null) return;
            _vm.Project.UninstallPages = DefaultUninstallPages.Create(
                _vm.Project.AppName, _vm.Project.AppVersion, _vm.Project.UninstallKeepDataText);
            _vm.NotifyProjectChanged();
            MessageBox.Show("已载入默认卸载页。可在左侧「页面流」切到“卸载页”继续编辑。",
                "卸载向导", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void OnSave(object sender, RoutedEventArgs e)
        {
            if (_loading || _vm.Project == null) return;
            _vm.Project.AppName = _appName.Text.Trim();
            _vm.Project.AppVersion = _appVersion.Text.Trim();
            _vm.Project.Publisher = _publisher.Text.Trim();
            _vm.Project.InstallDirHint = _installDirHint.Text.Trim();
            _vm.Project.AppendDirNameOnBrowse = _appendDirNameOnBrowse.IsChecked == true;
            _vm.Project.ApplicationIcon = _applicationIcon.Text.Trim();
            _vm.Project.CreateShortcut = _createShortcut.IsChecked == true;
            _vm.Project.CreateUninstaller = _createUninstaller.IsChecked == true;
            _vm.Project.UpgradePolicy = _upgradePolicy.SelectedIndex == 1 ? "force"
                : _upgradePolicy.SelectedIndex == 2 ? "coexist"
                : _upgradePolicy.SelectedIndex == 3 ? "block" : "upgrade";
            _vm.Project.EnableComponentModify = _enableComponentModify.IsChecked == true;
            _vm.Project.ShowModifyInControlPanel = _showModifyInControlPanel.IsChecked == true;
            _vm.Project.ConfirmOnUninstall = _confirmOnUninstall.IsChecked == true;
            _vm.Project.EnableUninstallWizard = _enableUninstallWizard.IsChecked == true;
            _vm.Project.SupportUrl = _supportUrl.Text.Trim();
            _vm.Project.HelpUrl = _helpUrl.Text.Trim();
            _vm.Project.UpdateUrl = _updateUrl.Text.Trim();
            // 只写 LicenseText；其余动态变量由顶部「工程变量」Tab 独立维护，避免互相清空。
            _vm.Project.Variables["LicenseText"] = _license.Text ?? string.Empty;
            _vm.Project.SignCertPath = _cert.Text.Trim();
            _vm.Project.SignPassword = _password.Text ?? string.Empty;
            _vm.Project.SignTimestampUrl = _timestamp.Text.Trim();
            _vm.Project.SignDualSign = _dualSign.IsChecked == true;
            _vm.Project.SignVerifyAfter = _verifyAfter.IsChecked == true;
            _vm.Project.RunAfterFinishPath = _runAfterPath.Text.Trim();
            _vm.Project.RunAfterFinishArgs = _runAfterArgs.Text ?? string.Empty;
            _vm.Project.RunAfterFinishWorkDir = _runAfterWorkDir.Text.Trim();
            _vm.NotifyProjectChanged();
        }
    }
}
