using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using SetupCraft.Core.Model;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 左栏上半：页面流树（PAGES / 显示）。增删页、重排、选中切换。
    /// 重构版：清晰标题条 + 独立按钮行 + 带序号/标题的列表项，解决原按钮拥挤、文字截断。
    /// 与下方动作树是两棵独立的树（"显示≠安装"的 UI 级落实）。
    /// </summary>
    public sealed class PageTreePanel : UserControl
    {
        private readonly StudioViewModel _vm;
        private readonly ListBox _list;
        private readonly TextBlock _count;
        private readonly ComboBox _pageSet;
        private bool _loadingPageSet;

        public event EventHandler PageSelectionRequested;

        public PageTreePanel(StudioViewModel vm)
        {
            _vm = vm;
            DockPanel root = new DockPanel { Background = Brushes.White };

            _count = new TextBlock { Text = "", FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted) };
            Border header = StudioUi.PanelHeader("页面流 · 显示", StudioUi.PageHead, "");
            ((Grid)header.Child).Children.Add(_count);
            Grid.SetColumn(_count, 1);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            // 顶部操作收拢为一个"新建"图标按钮（放右上角），不再一排大按钮挤占宽度
            StackPanel bar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(8, 4, 8, 2)
            };
            // v2.1：安装页 / 卸载页 双集合——卸载页也可在 Studio 里 WYSIWYG 自定义。
            _pageSet = new ComboBox { Width = 92, Margin = new Thickness(0, 0, 6, 0), FontSize = 11 };
            _pageSet.Items.Add("安装页");
            _pageSet.Items.Add("卸载页");
            _pageSet.SelectedIndex = 0;
            _pageSet.SelectionChanged += delegate(object s, SelectionChangedEventArgs e)
            {
                if (_loadingPageSet) return;
                _vm.SetActivePageSet(_pageSet.SelectedIndex == 1
                    ? StudioViewModel.PageSetUninstall : StudioViewModel.PageSetInstall);
            };
            bar.Children.Add(_pageSet);
            bar.Children.Add(StudioUi.IconButton("+", "新建页面", OnAddPage));
            bar.Children.Add(StudioUi.IconButton("↑", "上移页面", delegate(object s, RoutedEventArgs e) { MovePage(-1); }));
            bar.Children.Add(StudioUi.IconButton("↓", "下移页面", delegate(object s, RoutedEventArgs e) { MovePage(1); }));
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);

            _list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.White, Padding = new Thickness(0, 0, 0, 8) };
            _list.SelectionChanged += OnSelect;
            root.Children.Add(_list);

            Content = root;
            _vm.ProjectChanged += delegate(object s, EventArgs e) { Refresh(); };
            _vm.CurrentPageChanged += delegate(object s, EventArgs e) { SyncSelection(); };
            Refresh();
        }

        private void Refresh()
        {
            _list.Items.Clear();
            if (_vm.Project == null) return;
            _loadingPageSet = true;
            try { _pageSet.SelectedIndex = _vm.ActivePageSet == StudioViewModel.PageSetUninstall ? 1 : 0; }
            finally { _loadingPageSet = false; }
            System.Collections.Generic.IList<PageModel> pages = _vm.Pages;
            if (pages == null) return;
            int i = 1;
            foreach (PageModel p in pages)
            {
                PageModel captured = p;
                // hover 行内直接给 ↑↓✎✕ 小图标；点击即选中该页再执行，语义与顶部按钮一致
                ListBoxItem item = StudioUi.HoverActionRowEx(
                    i.ToString("D2"), p.Title, string.Empty,
                    new StudioUi.ActionDef("↑", "上移", delegate(object s, RoutedEventArgs e)
                    {
                        _vm.SetCurrentPage(captured); MovePage(-1);
                    }),
                    new StudioUi.ActionDef("↓", "下移", delegate(object s, RoutedEventArgs e)
                    {
                        _vm.SetCurrentPage(captured); MovePage(1);
                    }),
                    new StudioUi.ActionDef("✎", "重命名", delegate(object s, RoutedEventArgs e)
                    {
                        Window owner = Window.GetWindow(this);
                        string name = StudioUi.PromptText(owner, "重命名页面", captured.Title, delegate(string candidate)
                        {
                            if (string.IsNullOrWhiteSpace(candidate)) return "页面名称不能为空。";
                            foreach (PageModel other in pages)
                                if (!ReferenceEquals(other, captured) &&
                                    string.Equals(other.Title, candidate, StringComparison.OrdinalIgnoreCase))
                                    return "已有同名页面：" + candidate;
                            return null;
                        });
                        if (!string.IsNullOrEmpty(name) && !string.Equals(name, captured.Title, StringComparison.Ordinal))
                            _vm.Execute(new RenamePageCommand(captured, name));
                    }),
                    new StudioUi.ActionDef("✕", "删除", delegate(object s, RoutedEventArgs e)
                    {
                        _vm.Execute(new DeletePageCommand(pages, captured));
                        if (_vm.CurrentPage == null || ReferenceEquals(_vm.CurrentPage, captured))
                            _vm.SetCurrentPage(pages.Count > 0 ? pages[0] : null);
                    }));
                item.Tag = p;
                _list.Items.Add(item);
                i++;
            }
            _count.Text = pages.Count + " 页";
            SyncSelection();
        }

        private void SyncSelection()
        {
            if (_vm.CurrentPage == null) return;
            foreach (object o in _list.Items)
            {
                ListBoxItem item = o as ListBoxItem;
                if (item != null && ReferenceEquals(item.Tag, _vm.CurrentPage) && !item.IsSelected)
                {
                    _list.SelectionChanged -= OnSelect;
                    _list.SelectedItem = item;
                    _list.SelectionChanged += OnSelect;
                    break;
                }
            }
        }

        private void OnSelect(object sender, SelectionChangedEventArgs e)
        {
            ListBoxItem item = _list.SelectedItem as ListBoxItem;
            PageModel p = item == null ? null : item.Tag as PageModel;
            if (p != null && !ReferenceEquals(p, _vm.CurrentPage)) _vm.SetCurrentPage(p);
            if (PageSelectionRequested != null) PageSelectionRequested(this, EventArgs.Empty);
        }

        private void OnAddPage(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null) return;
            System.Collections.Generic.IList<PageModel> pages = _vm.Pages;
            if (pages == null) return;
            PageModel p = new PageModel();
            p.Id = "page-" + (pages.Count + 1);
            p.Title = "新页面 " + (pages.Count + 1);
            _vm.Execute(new AddPageCommand(pages, p));
            _vm.SetCurrentPage(p);
        }

        private void OnDeletePage(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null || _vm.CurrentPage == null) return;
            System.Collections.Generic.IList<PageModel> pages = _vm.Pages;
            if (pages == null) return;
            PageModel p = _vm.CurrentPage;
            _vm.Execute(new DeletePageCommand(pages, p));
            _vm.SetCurrentPage(pages.Count > 0 ? pages[0] : null);
        }

        private void MovePage(int delta)
        {
            if (_vm.Project == null || _vm.CurrentPage == null) return;
            System.Collections.Generic.IList<PageModel> pages = _vm.Pages;
            if (pages == null) return;
            int i = pages.IndexOf(_vm.CurrentPage);
            _vm.Execute(new MovePageCommand(pages, _vm.CurrentPage, i + delta));
        }
    }
}
