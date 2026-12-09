using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 工程资源库：导入图片等静态资源，data URI 自包含进 setupcraft.json；
    /// 页面控件通过 Props["Source"]="res:key" 引用，出包时展开为内嵌 data URI。
    /// </summary>
    public sealed class ResourcePanel : UserControl
    {
        private readonly StudioViewModel _vm;
        private readonly ListBox _list;
        private readonly TextBox _key, _name, _mime;
        private readonly Border _preview;
        private ResourceEntry _selected;

        public ResourcePanel(StudioViewModel vm)
        {
            _vm = vm;
            _list = new ListBox { SelectionMode = SelectionMode.Single, Margin = new Thickness(0, 6, 0, 0) };
            _list.SelectionChanged += delegate(object s, SelectionChangedEventArgs e) { LoadSelected(); };

            DockPanel root = new DockPanel { Background = Brushes.White };
            Border header = StudioUi.PanelHeader("资源库", StudioUi.ActionHead, "图片 / 文本 / 许可协议 · 供控件与脚本引用");
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            StackPanel left = new StackPanel();
            StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 8, 8, 0) };
            bar.Children.Add(StudioUi.SmallButton("+ 导入资源", OnImport, 88));
            bar.Children.Add(StudioUi.SmallButton("移除", OnRemove, 60));
            left.Children.Add(bar);
            left.Children.Add(_list);
            left.Width = 246;
            DockPanel.SetDock(left, Dock.Left);
            root.Children.Add(left);

            StackPanel right = new StackPanel { Margin = new Thickness(16, 12, 16, 12) };
            right.Children.Add(new TextBlock
            {
                Text = "资源详情",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = StudioUi.B(StudioUi.Ink),
                Margin = new Thickness(0, 0, 0, 8)
            });
            right.Children.Add(StudioUi.Hint("导入图片/文本/许可协议等静态资源后自动存进工程；图片控件在“图片来源”字段点“▾ 资源”引用，文本可用 res:Key 被脚本/许可协议读取。每个文件上限 4 MB。"));
            _preview = new Border
            {
                Width = 320,
                Height = 180,
                Background = StudioUi.B(StudioUi.Surface),
                BorderBrush = StudioUi.B(StudioUi.Line),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 10, 0, 10)
            };
            right.Children.Add(_preview);
            _key = StudioUi.Input("");
            _name = StudioUi.Input("");
            _mime = StudioUi.Input("");
            _mime.IsReadOnly = true;
            right.Children.Add(StudioUi.FieldRow("资源 Key", _key));
            right.Children.Add(StudioUi.FieldRow("显示名称", _name));
            right.Children.Add(StudioUi.FieldRow("MIME", _mime));
            StackPanel applyBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            applyBar.Children.Add(StudioUi.SmallButton("应用名称/Key", OnApply, 110));
            applyBar.Children.Add(StudioUi.SmallButton("复制引用", OnCopyRef, 84));
            right.Children.Add(applyBar);
            right.Children.Add(StudioUi.Hint("引用写法：res:Key。出包时自动展开为内嵌图片，不会释放到目标安装目录。"));
            root.Children.Add(right);

            Content = root;
            _vm.ProjectChanged += delegate(object s, EventArgs e) { Refresh(); };
            Refresh();
        }

        private void Refresh()
        {
            string keep = _selected == null ? null : _selected.Key;
            _list.Items.Clear();
            if (_vm.Project != null && _vm.Project.Resources != null)
                foreach (ResourceEntry r in _vm.Project.Resources)
                    _list.Items.Add(r);
            if (keep != null)
                foreach (object item in _list.Items)
                {
                    ResourceEntry r = item as ResourceEntry;
                    if (r != null && string.Equals(r.Key, keep, StringComparison.OrdinalIgnoreCase))
                    { _list.SelectedItem = item; break; }
                }
            if (_list.SelectedItem == null && _list.Items.Count > 0) _list.SelectedIndex = 0;
            if (_list.Items.Count == 0) LoadSelected();
        }

        private void LoadSelected()
        {
            _selected = _list.SelectedItem as ResourceEntry;
            _key.Text = _selected == null ? string.Empty : _selected.Key;
            _name.Text = _selected == null ? string.Empty : _selected.Name;
            _mime.Text = _selected == null ? string.Empty : _selected.Mime;
            _preview.Child = null;
            if (_selected == null || string.IsNullOrEmpty(_selected.DataBase64)) return;
            if (_selected.IsText)
            {
                TextBox txt = new TextBox
                {
                    Text = _selected.ReadText(),
                    IsReadOnly = true,
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11,
                    Margin = new Thickness(8),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0)
                };
                _preview.Child = txt;
                return;
            }
            try
            {
                byte[] bytes = Convert.FromBase64String(_selected.DataBase64);
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    BitmapImage bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    if (bmp.CanFreeze) bmp.Freeze();
                    Image img = new Image { Source = bmp, Stretch = Stretch.Uniform, Margin = new Thickness(8) };
                    _preview.Child = img;
                }
            }
            catch { }
        }

        private void OnImport(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null) return;
            Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "导入静态资源（图片 / 文本 / 许可协议等）",
                Filter = "图片 (*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico)|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico|" +
                         "文本 (*.txt;*.md;*.json;*.xml;*.csv;*.html;*.htm;*.lic;*.ini)|*.txt;*.md;*.json;*.xml;*.csv;*.html;*.htm;*.lic;*.ini|" +
                         "所有文件 (*.*)|*.*",
                Multiselect = true
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            int added = 0;
            foreach (string path in dlg.FileNames)
            {
                FileInfo fi = new FileInfo(path);
                if (fi.Length > 4L * 1024 * 1024) continue;
                string baseKey = SafeKey(Path.GetFileNameWithoutExtension(path));
                string key = baseKey;
                int n = 2;
                while (ContainsKey(key)) key = baseKey + "-" + n++;
                _vm.Project.Resources.Add(new ResourceEntry
                {
                    Key = key,
                    Name = Path.GetFileName(path),
                    Mime = ResourceEntry.MimeOf(path),
                    DataBase64 = Convert.ToBase64String(File.ReadAllBytes(path))
                });
                added++;
            }
            if (added == 0) return;
            _vm.NotifyProjectChanged();
        }

        private void OnRemove(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null || _selected == null) return;
            _vm.Project.Resources.Remove(_selected);
            _selected = null;
            _vm.NotifyProjectChanged();
        }

        private void OnApply(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null || _selected == null) return;
            string newKey = SafeKey(_key.Text);
            if (string.IsNullOrEmpty(newKey)) { MessageBox.Show("资源 Key 不能为空。", "资源库", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            if (!string.Equals(newKey, _selected.Key, StringComparison.OrdinalIgnoreCase) && ContainsKey(newKey))
            { MessageBox.Show("资源 Key 已存在。", "资源库", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            _selected.Key = newKey;
            _selected.Name = _name.Text;
            _vm.NotifyProjectChanged();
        }

        private void OnCopyRef(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            try { Clipboard.SetText("res:" + _selected.Key); }
            catch { }
            MessageBox.Show("已复制引用：" + "res:" + _selected.Key, "资源库", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private bool ContainsKey(string key)
        {
            foreach (ResourceEntry r in _vm.Project.Resources)
                if (r != null && string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string SafeKey(string raw)
        {
            string s = raw ?? string.Empty;
            string result = string.Empty;
            foreach (char ch in s)
                result += (char.IsLetterOrDigit(ch) || ch == '_' || ch == '-') ? ch : '-';
            return result.Trim('-');
        }
    }
}
