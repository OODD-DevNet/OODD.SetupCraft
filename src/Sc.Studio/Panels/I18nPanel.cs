using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Core.Text;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 多语言翻译面板：用户自建语种、逐句填写译文。
    /// 数据落在 StudioProject.I18n，随 setupcraft.json 保存，构建时直接写进 setup.exe 的 I18N 区段——
    /// 交付目录只有一个安装文件，没有 i18n.json 附件。
    /// 源句自动从所有页面文案抽取，用户只需填译文；也支持自定义补充源句。
    /// </summary>
    public sealed class I18nPanel : UserControl
    {
        private readonly StudioViewModel _vm;
        private readonly ListBox _langList;
        private readonly Button _removeLanguageButton;
        private readonly StackPanel _rows;
        private readonly TextBlock _hint;
        private string _currentLang;
        private bool _loading;

        private static readonly string[] PresetLanguages = BuildPresetLanguages();

        private static string[] BuildPresetLanguages()
        {
            IList<ScLanguageInfo> builtin = ScLocalization.Languages;
            string[] codes = new string[builtin.Count];
            for (int i = 0; i < builtin.Count; i++) codes[i] = builtin[i].Code;
            return codes;
        }

        public I18nPanel(StudioViewModel vm)
        {
            _vm = vm;
            Grid root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // 左：语种列表 + 新增
            DockPanel left = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)) };
            StackPanel addBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 6, 6, 4) };
            addBar.Children.Add(StudioUi.SmallButton("+ 语种", OnAddLanguage, 62));
            _removeLanguageButton = StudioUi.IconButton("✕", "删除当前语种", OnRemoveLanguage);
            addBar.Children.Add(_removeLanguageButton);
            DockPanel.SetDock(addBar, Dock.Top);
            left.Children.Add(addBar);
            _langList = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
            _langList.SelectionChanged += delegate(object s, SelectionChangedEventArgs e) { OnLangSelected(); };
            left.Children.Add(_langList);
            Grid.SetColumn(left, 0);
            root.Children.Add(left);

            // 右：源句 → 译文 表格
            DockPanel right = new DockPanel { Background = Brushes.White };
            Border header = StudioUi.PanelHeader("多语言翻译", StudioUi.ActionHead, "写入 I18N 区段");
            DockPanel.SetDock(header, Dock.Top);
            right.Children.Add(header);
            _hint = new TextBlock
            {
                Text = "选择左侧语种后填写译文；源句自动取自所有页面文案。留空的句子显示原文。",
                FontSize = 11, Foreground = StudioUi.B(StudioUi.Muted),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 8, 12, 4)
            };
            DockPanel.SetDock(_hint, Dock.Top);
            right.Children.Add(_hint);
            // WrapPanel 而非横向 StackPanel：窄栏/高 DPI 下按钮自动换行，不会被裁掉。
            WrapPanel toolBar = new WrapPanel { Margin = new Thickness(12, 2, 12, 6) };
            toolBar.Children.Add(StudioUi.SmallButton("+ 自定义句子", OnAddPhrase, 96));
            toolBar.Children.Add(StudioUi.SmallButton("抽取页面文案", OnCollectFromPages, 100));
            DockPanel.SetDock(toolBar, Dock.Top);
            right.Children.Add(toolBar);
            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _rows = new StackPanel { Margin = new Thickness(12, 0, 12, 12) };
            sv.Content = _rows;
            right.Children.Add(sv);
            Grid.SetColumn(right, 1);
            root.Children.Add(right);

            Content = root;
            _vm.ProjectChanged += delegate(object s, EventArgs e) { Load(); };
            Load();
        }

        private void Load()
        {
            _loading = true;
            try
            {
                _langList.Items.Clear();
                _rows.Children.Clear();
                _removeLanguageButton.IsEnabled = false;
                if (_vm.Project == null) return;
                List<string> langs = new List<string>(_vm.Project.I18n.Keys);
                langs.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string lang in langs)
                {
                    ListBoxItem item = new ListBoxItem { Content = lang, Tag = lang };
                    item.Padding = new Thickness(10, 6, 10, 6);
                    _langList.Items.Add(item);
                }
                if (langs.Count > 0)
                {
                    string keep = langs.Contains(_currentLang) ? _currentLang : langs[0];
                    // 程序化 SelectedItem 触发的 SelectionChanged 被 _loading 守卫吃掉，
                    // 必须在这里同步 _currentLang，否则两个工具条按钮永远 early-return。
                    _currentLang = keep;
                    foreach (ListBoxItem item in _langList.Items)
                        if (string.Equals((string)item.Tag, keep, StringComparison.OrdinalIgnoreCase))
                        { _langList.SelectedItem = item; break; }
                }
                else _currentLang = null;
                _removeLanguageButton.IsEnabled = !string.IsNullOrEmpty(_currentLang);
                RenderRows();
            }
            finally { _loading = false; }
        }

        private void OnLangSelected()
        {
            if (_loading) return;
            ListBoxItem item = _langList.SelectedItem as ListBoxItem;
            _currentLang = item == null ? null : (string)item.Tag;
            _removeLanguageButton.IsEnabled = !string.IsNullOrEmpty(_currentLang);
            RenderRows();
        }

        private void RenderRows()
        {
            _rows.Children.Clear();
            if (string.IsNullOrEmpty(_currentLang) || _vm.Project == null)
            {
                _hint.Text = "还没有语种。点左上「+ 语种」新建一个，例如 en / ja / zh-TW。";
                return;
            }
            _hint.Text = "正在编辑 [" + _currentLang + "] 的译文。源句自动取自页面文案；留空显示原文。";
            Dictionary<string, string> table;
            if (!_vm.Project.I18n.TryGetValue(_currentLang, out table))
            {
                table = new Dictionary<string, string>(StringComparer.Ordinal);
                _vm.Project.I18n[_currentLang] = table;
            }
            List<string> keys = new List<string>(table.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string src in keys) AddRow(src, table[src]);
        }

        private void AddRow(string source, string translation)
        {
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            TextBox srcBox = StudioUi.Input(source);
            TextBox valBox = StudioUi.Input(translation);
            srcBox.ToolTip = "源句（页面上的原文）";
            valBox.ToolTip = "译文（留空显示原文）";
            string oldSource = source;
            EventHandler commit = delegate(object s, EventArgs e)
            {
                if (_loading || string.IsNullOrEmpty(_currentLang) || _vm.Project == null) return;
                Dictionary<string, string> table = _vm.Project.I18n[_currentLang];
                string newSrc = (srcBox.Text ?? string.Empty).Trim();
                if (!string.Equals(oldSource, newSrc, StringComparison.Ordinal) && table.ContainsKey(oldSource))
                    table.Remove(oldSource);
                if (!string.IsNullOrEmpty(newSrc)) table[newSrc] = valBox.Text ?? string.Empty;
                oldSource = newSrc;
            };
            srcBox.LostFocus += delegate(object s, RoutedEventArgs e) { commit(s, e); };
            valBox.LostFocus += delegate(object s, RoutedEventArgs e) { commit(s, e); };
            Button del = StudioUi.IconButton("✕", "删除该句", delegate(object s, RoutedEventArgs e)
            {
                if (!string.IsNullOrEmpty(_currentLang) && _vm.Project != null)
                {
                    Dictionary<string, string> table;
                    if (_vm.Project.I18n.TryGetValue(_currentLang, out table)) table.Remove(oldSource);
                }
                _rows.Children.Remove(row);
            });
            Grid.SetColumn(srcBox, 0);
            Grid.SetColumn(valBox, 1);
            Grid.SetColumn(del, 2);
            row.Children.Add(srcBox);
            row.Children.Add(valBox);
            row.Children.Add(del);
            row.Margin = new Thickness(0, 0, 0, 4);
            _rows.Children.Add(row);
        }

        private void OnAddLanguage(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null) return;
            string code = PromptLanguageCode();
            if (string.IsNullOrEmpty(code)) return;
            if (_vm.Project.I18n.ContainsKey(code))
            {
                MessageBox.Show("语种 " + code + " 已存在。", "多语言", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _vm.Project.I18n[code] = new Dictionary<string, string>(StringComparer.Ordinal);
            Load();
            foreach (ListBoxItem item in _langList.Items)
                if (string.Equals((string)item.Tag, code, StringComparison.OrdinalIgnoreCase))
                { _langList.SelectedItem = item; break; }
        }

        private void OnRemoveLanguage(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null || string.IsNullOrEmpty(_currentLang)) return;
            string code = _currentLang;
            MessageBoxResult answer = MessageBox.Show(
                "确定删除语种 " + code + " 吗？该语种的译文会一并移除。",
                "删除语种", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer == MessageBoxResult.Yes) RemoveLanguageCore(code);
        }

        /// <summary>删除语种的核心逻辑；不弹窗，便于测试与非 UI 入口复用。</summary>
        private bool RemoveLanguageCore(string code)
        {
            if (_vm.Project == null || string.IsNullOrEmpty(code)) return false;
            if (!_vm.Project.I18n.Remove(code)) return false;
            // 删除当前语种后必须清空，否则 RenderRows 会按旧 _currentLang 自动重建空表。
            _currentLang = null;
            _vm.NotifyProjectChanged();
            return true;
        }

        private string PromptLanguageCode()
        {
            // 预置常用语种下拉 + 可手输（避免再引一个对话框工程）
            Window owner = Window.GetWindow(this);
            ComboBox cb = new ComboBox { IsEditable = true, Height = StudioUi.ButtonHeight, FontSize = StudioUi.ButtonFontSize };
            foreach (string p in PresetLanguages) cb.Items.Add(p);
            cb.SelectedIndex = 0;
            Grid g = new Grid { Margin = new Thickness(14) };
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = "语种代码（如 en / ja / zh-TW）：", FontSize = 12, Margin = new Thickness(0, 0, 0, 6) });
            Grid.SetRow(cb, 1);
            g.Children.Add(cb);
            Window dlg = new Window
            {
                Title = "新增语种", Width = 300, Height = 150,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize, Content = g
            };
            if (owner != null) dlg.Owner = owner;
            StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            bar.Children.Add(StudioUi.SmallButton("取消", delegate(object s, RoutedEventArgs e) { dlg.DialogResult = false; }, 56));
            bar.Children.Add(StudioUi.PrimaryButton("确定", delegate(object s, RoutedEventArgs e) { dlg.DialogResult = true; }));
            Grid.SetRow(bar, 2);
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(bar);
            bool? r = dlg.ShowDialog();
            if (r != true) return null;
            string code = (cb.Text ?? string.Empty).Trim();
            return code;
        }

        private void OnAddPhrase(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_currentLang)) return;
            AddRow(string.Empty, string.Empty);
        }

        /// <summary>从所有页面元素文案抽取源句，作为待翻译行（已有译文不覆盖）。返回新增条数。</summary>
        private int CollectFromPagesCore()
        {
            if (_vm.Project == null || string.IsNullOrEmpty(_currentLang)) return 0;
            Dictionary<string, string> table = _vm.Project.I18n[_currentLang];
            int added = 0;
            // E11：安装页 + 卸载页都要抽取（旧代码只扫 Pages，卸载页设计的文案永远收不到）。
            List<SetupCraft.Core.Model.PageModel> allPages = new List<SetupCraft.Core.Model.PageModel>();
            if (_vm.Project.Pages != null) allPages.AddRange(_vm.Project.Pages);
            if (_vm.Project.UninstallPages != null) allPages.AddRange(_vm.Project.UninstallPages);
            foreach (SetupCraft.Core.Model.PageModel page in allPages)
            {
                if (page == null || page.Elements == null) continue;
                foreach (SetupCraft.Core.Model.PageElement el in page.Elements)
                {
                    string text = (el.Text ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(text)) continue;
                    if (table.ContainsKey(text)) continue;
                    table[text] = string.Empty;
                    added++;
                }
            }
            RenderRows();
            return added;
        }

        private void OnCollectFromPages(object sender, RoutedEventArgs e)
        {
            MessageBox.Show("已抽取 " + CollectFromPagesCore() + " 条页面文案。", "多语言", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
