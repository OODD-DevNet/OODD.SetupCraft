using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 打包文件面板：管理要装进安装包的文件/文件夹。支持多选、右键菜单、美化列表。
    /// 每项是一个源绝对路径；构建时 StudioBuildService 物化为 payload，运行时装到目标机。
    /// </summary>
    public sealed class PayloadPanel : UserControl
    {
        private readonly StudioViewModel _vm;
        private readonly ListBox _list;
        private readonly TextBlock _count;
        // Issue #32：分架构 payload（键=架构，值=分号分隔的源目录）
        private readonly TextBox _archX64, _archX86, _archArm64;

        public PayloadPanel(StudioViewModel vm)
        {
            _vm = vm;
            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border head = StudioUi.PanelHeader("打包文件 / Files", StudioUi.ActionHead, "多选·可拖放·右键操作");
            _count = new TextBlock { Text = "0 个", FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted) };
            ((Grid)head.Child).Children.Add(_count);
            Grid.SetRow(head, 0);
            root.Children.Add(head);

            WrapPanel bar = new WrapPanel { Margin = new Thickness(8, 8, 8, 6) };
            Button addBoth = StudioUi.SmallButton("+ 添加文件/文件夹", OnAddBoth, 150);
            Button remove = StudioUi.SmallButton("移除", OnRemove, 60);
            addBoth.Margin = new Thickness(0, 0, 6, 0);
            bar.Children.Add(addBoth);
            bar.Children.Add(remove);
            bar.Children.Add(new TextBlock
            {
                Text = "一次可同时勾选多个文件与文件夹；也可直接从资源管理器拖入（支持混合）",
                FontSize = 11,
                Foreground = StudioUi.B(StudioUi.Muted),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            });
            Grid.SetRow(bar, 1);
            root.Children.Add(bar);

            _list = new ListBox
            {
                Margin = new Thickness(8, 0, 8, 8),
                BorderThickness = new Thickness(1),
                BorderBrush = StudioUi.B(StudioUi.Line),
                Background = Brushes.White,
                SelectionMode = SelectionMode.Extended,
                ItemContainerStyle = PayloadItemStyle()
            };
            _list.ContextMenu = BuildContextMenu();
            _list.AllowDrop = true;
            _list.PreviewDragOver += OnPayloadDragOver;
            _list.Drop += OnPayloadDrop;
            Grid.SetRow(_list, 2);
            root.Children.Add(_list);

            // Issue #32：分架构覆盖区（可折叠，默认收起；留空=用上方通用源）
            Expander archBox = new Expander
            {
                Header = "分架构 payload（可选，x64 / x86 / arm64）",
                Margin = new Thickness(8, 0, 8, 8),
                Foreground = StudioUi.B(StudioUi.Ink),
                IsExpanded = false
            };
            StackPanel archBody = new StackPanel { Margin = new Thickness(8, 6, 4, 6) };
            archBody.Children.Add(StudioUi.Hint("为特定架构指定源目录（多个用分号分隔）。构建时用环境变量 OODD_BUILD_ARCH 选择；留空的架构回退上方通用源。"));
            _archX64 = StudioUi.Input("");
            _archX86 = StudioUi.Input("");
            _archArm64 = StudioUi.Input("");
            archBody.Children.Add(StudioUi.FieldRow("x64 源", _archX64));
            archBody.Children.Add(StudioUi.FieldRow("x86 源", _archX86));
            archBody.Children.Add(StudioUi.FieldRow("arm64 源", _archArm64));
            archBody.Children.Add(StudioUi.SmallButton("保存分架构设置", OnSaveArch, 130));
            archBox.Content = archBody;
            Grid.SetRow(archBox, 3);
            root.Children.Add(archBox);

            Content = root;
            Refresh();
        }

        private void OnSaveArch(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null) return;
            _vm.Project.PayloadByArch.Clear();
            if (!string.IsNullOrWhiteSpace(_archX64.Text)) _vm.Project.PayloadByArch["x64"] = _archX64.Text.Trim();
            if (!string.IsNullOrWhiteSpace(_archX86.Text)) _vm.Project.PayloadByArch["x86"] = _archX86.Text.Trim();
            if (!string.IsNullOrWhiteSpace(_archArm64.Text)) _vm.Project.PayloadByArch["arm64"] = _archArm64.Text.Trim();
            _vm.NotifyProjectChanged();
        }

        private static Style PayloadItemStyle()
        {
            const string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{x:Type ListBoxItem}'>" +
                "  <Setter Property='Padding' Value='10,7,10,7'/><Setter Property='FontSize' Value='12'/>" +
                "  <Setter Property='BorderThickness' Value='0,0,0,1'/><Setter Property='BorderBrush' Value='#EDF1F6'/>" +
                "  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type ListBoxItem}'>" +
                "    <Border x:Name='Bd' Background='Transparent' BorderBrush='{TemplateBinding BorderBrush}' " +
                "      BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}' Cursor='Hand'>" +
                "      <ContentPresenter VerticalAlignment='Center'/></Border>" +
                "    <ControlTemplate.Triggers>" +
                "      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bd' Property='Background' Value='#F1F5F9'/></Trigger>" +
                "      <Trigger Property='IsSelected' Value='True'>" +
                "        <Setter TargetName='Bd' Property='Background' Value='#DBEAFE'/>" +
                "        <Setter TargetName='Bd' Property='BorderBrush' Value='#93C5FD'/></Trigger>" +
                "    </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        private ContextMenu BuildContextMenu()
        {
            ContextMenu menu = new ContextMenu();
            menu.Items.Add(MenuItem("打开所在文件夹", delegate { OpenInExplorer(); }));
            menu.Items.Add(MenuItem("复制完整路径", delegate { CopyPaths(); }));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem("移除选中项 (Delete)", OnRemove));
            return menu;
        }

        private static MenuItem MenuItem(string header, RoutedEventHandler click)
        {
            MenuItem item = new MenuItem { Header = header };
            item.Click += click;
            return item;
        }

        /// <summary>每项显示：图标 + 文件名（粗体）+ 完整路径（灰色小字）。</summary>
        private static Border BuildRow(string path)
        {
            bool isDir = Directory.Exists(path);
            string glyph = isDir ? "▣" : "▤";
            string name = isDir ? new DirectoryInfo(path).Name : Path.GetFileName(path);
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock icon = new TextBlock
            {
                Text = glyph, FontSize = 16, Foreground = StudioUi.B(StudioUi.Brand),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0)
            };
            Grid.SetColumn(icon, 0);
            g.Children.Add(icon);
            StackPanel texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock
            {
                Text = name, FontSize = 12, FontWeight = FontWeights.SemiBold,
                Foreground = StudioUi.B(StudioUi.Ink), TextTrimming = TextTrimming.CharacterEllipsis
            });
            texts.Children.Add(new TextBlock
            {
                Text = path, FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0)
            });
            Grid.SetColumn(texts, 1);
            g.Children.Add(texts);
            return new Border { Child = g, ToolTip = path };
        }

        public void Refresh()
        {
            _list.Items.Clear();
            if (_vm.Project == null)
            {
                _count.Text = "0 个";
                _archX64.Text = _archX86.Text = _archArm64.Text = string.Empty;
                return;
            }
            foreach (string p in _vm.Project.PayloadSources)
                _list.Items.Add(BuildRow(p));
            _count.Text = _vm.Project.PayloadSources.Count + " 个";
            string v;
            _archX64.Text = _vm.Project.PayloadByArch.TryGetValue("x64", out v) ? v : string.Empty;
            _archX86.Text = _vm.Project.PayloadByArch.TryGetValue("x86", out v) ? v : string.Empty;
            _archArm64.Text = _vm.Project.PayloadByArch.TryGetValue("arm64", out v) ? v : string.Empty;
        }

        private List<string> SelectedPaths()
        {
            List<string> result = new List<string>();
            if (_vm.Project == null) return result;
            foreach (object item in _list.SelectedItems)
            {
                Border b = item as Border;
                string path = b == null ? null : b.ToolTip as string;
                if (path != null && _vm.Project.PayloadSources.Contains(path)) result.Add(path);
            }
            return result;
        }

        private void OnAddBoth(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null) return;
            string[] picked = MultiFolderPicker.PickFilesAndFolders(Window.GetWindow(this), "选择要打包的文件/文件夹（可同时多选）");
            AddPayloadPaths(picked);
        }

        private void OnPayloadDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnPayloadDrop(object sender, DragEventArgs e)
        {
            if (_vm.Project == null || !e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Handled = true;
                return;
            }
            string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            AddPayloadPaths(paths);
            e.Handled = true;
        }

        private void AddPayloadPaths(IEnumerable<string> paths)
        {
            if (_vm.Project == null || paths == null) return;
            int added = PayloadSourcePaths.AddDistinct(_vm.Project.PayloadSources, paths);
            if (added == 0) return;
            Refresh();
            _vm.NotifyProjectChanged();
        }

        private void OnRemove(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null) return;
            List<string> paths = SelectedPaths();
            if (paths.Count == 0) return;
            foreach (string p in paths) _vm.Project.PayloadSources.Remove(p);
            Refresh();
            _vm.NotifyProjectChanged();
        }

        private void OpenInExplorer()
        {
            List<string> paths = SelectedPaths();
            if (paths.Count == 0) return;
            try
            {
                string p = paths[0];
                if (File.Exists(p)) System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + p + "\"");
                else if (Directory.Exists(p)) System.Diagnostics.Process.Start("explorer.exe", "\"" + p + "\"");
            }
            catch { }
        }

        private void CopyPaths()
        {
            List<string> paths = SelectedPaths();
            if (paths.Count == 0) return;
            try { Clipboard.SetText(string.Join(Environment.NewLine, paths)); } catch { }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Delete) { OnRemove(null, null); e.Handled = true; }
        }
    }
}
