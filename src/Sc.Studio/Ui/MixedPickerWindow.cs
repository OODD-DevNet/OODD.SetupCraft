using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SetupCraft.Studio.Ui
{
    /// <summary>
    /// 文件/文件夹混选窗口（U29）：解决标准 OpenFileDialog「双击文件夹只能进入、无法勾选文件夹本身」。
    /// 列表里每个目录项（文件与文件夹）都带复选框；双击文件夹进入浏览，但已勾选路径跨目录累积保留；
    /// 底部实时显示已选数量，可直接移除单项/清空；支持从资源管理器拖入文件/文件夹。
    /// </summary>
    public sealed class MixedPickerWindow : Window
    {
        private readonly MixedPathPickerModel _model = new MixedPathPickerModel();
        private readonly TextBox _address;
        private readonly ListBox _list;
        private readonly TreeView _tree;
        private readonly TextBlock _summary;
        private string _current;
        private bool _syncingTree;

        /// <summary>确定的选择结果（绝对路径）。取消或未选择时为空数组。</summary>
        public string[] SelectedPaths { get; private set; }

        public MixedPickerWindow(Window owner, string title, string initialDir)
        {
            SelectedPaths = new string[0];
            Title = string.IsNullOrEmpty(title) ? "选择文件或文件夹" : title;
            Width = 760;
            Height = 540;
            MinWidth = 560;
            MinHeight = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Owner = owner;
            Background = StudioUi.B(StudioUi.Shell);

            _address = StudioUi.Input(string.Empty);
            _address.Margin = new Thickness(6, 0, 6, 0);
            _address.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { Go(); e.Handled = true; }
            };
            _list = new ListBox
            {
                Background = Brushes.White,
                BorderBrush = StudioUi.B(StudioUi.Line),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(12, 6, 12, 6)
            };
            _tree = new TreeView
            {
                Background = Brushes.White,
                BorderBrush = StudioUi.B(StudioUi.Line),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(12, 6, 4, 6),
                MinWidth = 150
            };
            _tree.AddHandler(TreeViewItem.ExpandedEvent, new RoutedEventHandler(OnTreeExpanded));
            _tree.SelectedItemChanged += OnTreeSelected;
            _summary = new TextBlock
            {
                Text = "已选 0 项",
                FontSize = 11,
                Foreground = StudioUi.B(StudioUi.Muted),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 6, 0)
            };
            AllowDrop = true;
            Drop += OnDrop;
            DragOver += OnDragOver;

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border header = StudioUi.PanelHeader(title ?? "选择文件或文件夹", StudioUi.PageHead,
                "勾选文件/文件夹 · 双击文件夹进入 · 可跨目录累积");
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            Grid nav = BuildNav();
            Grid.SetRow(nav, 1);
            root.Children.Add(nav);

            Grid content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(_tree, 0);
            content.Children.Add(_tree);
            Grid splitter = new Grid { Background = StudioUi.B(StudioUi.Line), Margin = new Thickness(0, 6, 0, 6) };
            Grid.SetColumn(splitter, 1);
            content.Children.Add(splitter);
            Grid.SetColumn(_list, 2);
            content.Children.Add(_list);
            Grid.SetRow(content, 2);
            root.Children.Add(content);

            Grid footer = BuildFooter();
            Grid.SetRow(footer, 3);
            root.Children.Add(footer);

            StackPanel bar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(12, 8, 12, 12)
            };
            bar.Children.Add(StudioUi.SmallButton("取消", delegate(object s, RoutedEventArgs e)
            {
                DialogResult = false;
                Close();
            }, 64));
            bar.Children.Add(StudioUi.PrimaryButton("确定（" + _model.SelectedCount + "）", OnOk));
            Grid.SetRow(bar, 4);
            root.Children.Add(bar);

            Content = root;

            BuildTreeRoots();
            _current = ResolveInitialDir(initialDir);
            LoadDirectory(_current);
        }

        // ── 左侧目录树：按需加载（展开时才枚举子目录），避免一次性递归整棵树卡顿 ──
        private void BuildTreeRoots()
        {
            TreeViewItem rootItem = new TreeViewItem
            {
                Header = "此电脑",
                Tag = null,
                IsExpanded = true,
                Foreground = StudioUi.B(StudioUi.Ink),
                FontSize = 12
            };
            // 占位节点保证「此电脑」可展开；首次展开时由 OnTreeExpanded 换成真实驱动器。
            rootItem.Items.Add(new TreeViewItem { Header = "加载中…", Tag = new object() });
            _tree.Items.Add(rootItem);
        }

        private static TreeViewItem MakeTreeItem(string fullPath, string header)
        {
            TreeViewItem item = new TreeViewItem
            {
                Header = header,
                Tag = fullPath,
                Foreground = StudioUi.B(StudioUi.Ink),
                FontSize = 12
            };
            // 占位子节点让有子目录的节点显示展开箭头；展开时再填充真实内容。
            item.Items.Add(new TreeViewItem { Header = "加载中…", Tag = new object() });
            return item;
        }

        private void FillChildren(TreeViewItem parent, string fullPath)
        {
            parent.Items.Clear();
            if (fullPath == null)
            {
                foreach (string drive in MixedPathPickerModel.ListDrives())
                    parent.Items.Add(MakeTreeItem(drive, drive));
                return;
            }
            foreach (string sub in MixedPathPickerModel.ListSubDirectories(fullPath))
                parent.Items.Add(MakeTreeItem(sub, Path.GetFileName(sub)));
        }

        private void OnTreeExpanded(object sender, RoutedEventArgs e)
        {
            TreeViewItem item = e.OriginalSource as TreeViewItem;
            if (item == null) return;
            string fullPath = item.Tag as string;
            // Tag 为 null=此电脑根节点；Tag 为 object 占位=还没填过；Tag 为 string=真实目录
            if (item.Tag is string || item.Tag == null)
            {
                if (item.Items.Count == 1 && (item.Items[0] as TreeViewItem) != null &&
                    ((TreeViewItem)item.Items[0]).Tag is object)
                    FillChildren(item, fullPath);
            }
        }

        private void OnTreeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (_syncingTree) return;
            TreeViewItem item = e.NewValue as TreeViewItem;
            if (item == null) return;
            string fullPath = item.Tag as string;
            if (string.IsNullOrEmpty(fullPath) || !Directory.Exists(fullPath)) return;
            LoadDirectory(fullPath);
        }

        /// <summary>地址栏/列表导航后，把目录树同步展开到对应节点（不反向触发导航）。</summary>
        private void SyncTreeToCurrent(string dir)
        {
            if (_tree.Items.Count == 0) return;
            _syncingTree = true;
            try
            {
                TreeViewItem rootItem = _tree.Items[0] as TreeViewItem;
                if (rootItem == null) return;
                if (rootItem.Items.Count == 1 && (rootItem.Items[0] as TreeViewItem) != null &&
                    ((TreeViewItem)rootItem.Items[0]).Tag is object)
                    FillChildren(rootItem, null);

                string normalized = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                TreeViewItem current = rootItem;
                // 逐级从根走到目标：C:\ → C:\Program Files → ...
                string drive = Path.GetPathRoot(normalized);
                foreach (TreeViewItem child in rootItem.Items)
                {
                    string childPath = child.Tag as string;
                    if (childPath != null && string.Equals(childPath.TrimEnd('\\'), drive.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    { current = child; current.IsExpanded = true; break; }
                }
                if (string.Equals(normalized, drive.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                { current.IsSelected = true; return; }

                string rest = normalized.Substring(drive.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string[] parts = rest.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string cumulative = drive;
                foreach (string part in parts)
                {
                    if (string.IsNullOrEmpty(part)) continue;
                    cumulative = Path.Combine(cumulative, part);
                    TreeViewItem found = null;
                    foreach (TreeViewItem child in current.Items)
                    {
                        string childPath = child.Tag as string;
                        if (childPath != null && string.Equals(childPath, cumulative, StringComparison.OrdinalIgnoreCase))
                        { found = child; break; }
                    }
                    if (found == null) break;
                    current = found;
                    current.IsExpanded = true;
                }
                current.IsSelected = true;
            }
            finally { _syncingTree = false; }
        }

        private static string ResolveInitialDir(string initialDir)
        {
            if (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir)) return initialDir;
            string cwd = Environment.CurrentDirectory;
            if (!string.IsNullOrEmpty(cwd) && Directory.Exists(cwd)) return cwd;
            string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (!string.IsNullOrEmpty(desk) && Directory.Exists(desk)) return desk;
            return Path.GetPathRoot(Path.GetFullPath("."));
        }

        private Grid BuildNav()
        {
            Grid g = new Grid();
            g.Margin = new Thickness(12, 10, 12, 2);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock label = new TextBlock { Text = "位置", FontSize = 11, Foreground = StudioUi.B(StudioUi.Muted), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0) };
            Grid.SetColumn(label, 0);
            g.Children.Add(label);
            Grid.SetColumn(_address, 1);
            g.Children.Add(_address);

            Button up = StudioUi.SmallButton("↑ 上级", delegate(object s, RoutedEventArgs e)
            {
                string parent = null;
                try { parent = Directory.GetParent(_current) == null ? null : Directory.GetParent(_current).FullName; }
                catch (Exception) { }
                if (!string.IsNullOrEmpty(parent)) LoadDirectory(parent);
            }, 64);
            Grid.SetColumn(up, 2);
            g.Children.Add(up);

            Button go = StudioUi.SmallButton("前往", delegate(object s, RoutedEventArgs e) { Go(); }, 52);
            Grid.SetColumn(go, 3);
            g.Children.Add(go);

            Button refresh = StudioUi.SmallButton("刷新", delegate(object s, RoutedEventArgs e) { LoadDirectory(_current); }, 52);
            Grid.SetColumn(refresh, 4);
            g.Children.Add(refresh);
            return g;
        }

        private Grid BuildFooter()
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid.SetColumn(_summary, 0);
            g.Children.Add(_summary);
            Button clear = StudioUi.GhostButton("清空已选", delegate(object s, RoutedEventArgs e)
            {
                _model.Clear();
                RefreshSummary();
                RefreshRowChecks();
            }, 70);
            Grid.SetColumn(clear, 1);
            g.Children.Add(clear);
            return g;
        }

        private void Go()
        {
            string p = (_address.Text ?? string.Empty).Trim();
            if (p.Length == 0) return;
            if (!Directory.Exists(p) && File.Exists(p))
            {
                try { p = Path.GetDirectoryName(Path.GetFullPath(p)); }
                catch (Exception) { }
            }
            if (Directory.Exists(p)) LoadDirectory(p);
            else _summary.Text = "路径不存在：" + p;
        }

        private void LoadDirectory(string dir)
        {
            try { _current = Path.GetFullPath(dir); }
            catch (Exception) { _current = dir; }
            _address.Text = _current;
            _list.Items.Clear();
            List<MixedPathPickerModel.Entry> entries = MixedPathPickerModel.ListEntries(_current);
            foreach (MixedPathPickerModel.Entry e in entries)
                _list.Items.Add(BuildRow(e));
            if (entries.Count == 0)
                _list.Items.Add(new TextBlock { Text = "（此目录无内容，可点「↑ 上级」或在上方输入其它路径）", FontSize = 11, Foreground = StudioUi.B(StudioUi.Muted), Margin = new Thickness(10, 8, 0, 0) });
            RefreshSummary();
            SyncTreeToCurrent(_current);
        }

        private Border BuildRow(MixedPathPickerModel.Entry entry)
        {
            CheckBox cb = new CheckBox
            {
                IsChecked = _model.IsSelected(entry.Path),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 6, 0),
                Tag = entry
            };
            cb.Click += delegate(object s, RoutedEventArgs e)
            {
                _model.Toggle(entry.Path, cb.IsChecked);
                RefreshSummary();
            };
            cb.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };

            TextBlock icon = new TextBlock
            {
                Text = entry.IsDirectory ? "\uE8B7" : "\uE8A5",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 15,
                Foreground = StudioUi.B(entry.IsDirectory ? StudioUi.Brand : StudioUi.Muted),
                VerticalAlignment = VerticalAlignment.Center,
                Width = 22
            };
            TextBlock name = new TextBlock
            {
                Text = entry.Name + (entry.IsDirectory ? "  \\" : string.Empty),
                FontSize = 12,
                Foreground = StudioUi.B(StudioUi.Ink),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(cb);
            Grid.SetColumn(cb, 0);
            g.Children.Add(icon);
            Grid.SetColumn(icon, 1);
            g.Children.Add(name);
            Grid.SetColumn(name, 2);

            Border row = new Border
            {
                Child = g,
                Padding = new Thickness(4, 6, 4, 6),
                BorderBrush = StudioUi.B(StudioUi.Line),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Background = Brushes.Transparent,
                Tag = entry
            };
            row.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.OriginalSource is CheckBox) return;
                if (e.ClickCount == 2 && entry.IsDirectory && Directory.Exists(entry.Path))
                    LoadDirectory(entry.Path);
            };
            return row;
        }

        private void RefreshRowChecks()
        {
            foreach (object item in _list.Items)
            {
                Border row = item as Border;
                if (row == null) continue;
                MixedPathPickerModel.Entry e = row.Tag as MixedPathPickerModel.Entry;
                if (e == null) continue;
                CheckBox cb = FindCheckBox(row);
                if (cb != null) cb.IsChecked = _model.IsSelected(e.Path);
            }
        }

        private static CheckBox FindCheckBox(DependencyObject parent)
        {
            if (parent == null) return null;
            int n = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < n; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                CheckBox cb = child as CheckBox;
                if (cb != null) return cb;
                cb = FindCheckBox(child);
                if (cb != null) return cb;
            }
            return null;
        }

        private void RefreshSummary()
        {
            _summary.Text = "已选 " + _model.SelectedCount + " 项" +
                (_model.SelectedCount > 0 ? "（切换目录后仍保留，点「清空已选」可全部取消）" : "（勾选文件或文件夹，双击文件夹可进入浏览）");
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null) return;
            foreach (string p in paths)
                if (!string.IsNullOrWhiteSpace(p) && (File.Exists(p) || Directory.Exists(p)))
                    _model.Toggle(p, true);
            RefreshSummary();
            RefreshRowChecks();
        }

        private void OnOk(object sender, RoutedEventArgs e)
        {
            SelectedPaths = _model.Snapshot();
            DialogResult = true;
            Close();
        }
    }
}
