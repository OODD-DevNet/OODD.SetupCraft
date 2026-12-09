using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Core.Plan;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 生命周期钩子面板（安装前/后、每步前后、失败、回滚前后）。
    /// 钩子声明落在 StudioProject.Hooks（setupcraft.json / MANIFEST），运行时由 RunHookExecutor 执行。
    /// </summary>
    public sealed class HookPanel : UserControl
    {
        private readonly StudioViewModel _vm;
        private readonly ListBox _list;
        private readonly TextBlock _count;

        public HookPanel(StudioViewModel vm)
        {
            _vm = vm;
            DockPanel root = new DockPanel { Background = Brushes.White };

            _count = new TextBlock { Text = "", FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted) };
            Border header = StudioUi.PanelHeader("生命周期钩子", StudioUi.ActionHead, "");
            ((Grid)header.Child).Children.Add(_count);
            Grid.SetColumn(_count, 1);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 6) };
            bar.Children.Add(StudioUi.SmallButton("+ 钩子", OnAdd, 58));
            bar.Children.Add(StudioUi.SmallButton("编辑", OnEdit, 44));
            bar.Children.Add(StudioUi.SmallButton("删除", OnDelete, 44));
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);

            _list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.White };
            _list.MouseDoubleClick += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) { OnEdit(s, null); };
            root.Children.Add(_list);

            Content = root;
            _vm.ProjectChanged += delegate(object s, EventArgs e) { Refresh(); };
            Refresh();
        }

        private void Refresh()
        {
            _list.Items.Clear();
            if (_vm.Project == null) return;
            foreach (HookDef h in _vm.Project.Hooks)
            {
                StackPanel cell = new StackPanel();
                cell.Children.Add(new TextBlock
                {
                    Text = h.Point + (h.ContinueOnError ? "  (忽略失败)" : "") + (h.TimeoutMs > 0 ? "  (超时" + h.TimeoutMs + "ms)" : ""),
                    FontSize = 12,
                    Foreground = StudioUi.B(StudioUi.Ink)
                });
                cell.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrEmpty(h.ActionFilter) ? h.Command : ("[" + h.ActionFilter + "] " + h.Command),
                    FontSize = 10,
                    Foreground = StudioUi.B(StudioUi.Muted),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                ListBoxItem item = new ListBoxItem();
                item.Content = cell;
                item.Tag = h;
                item.Padding = new Thickness(10, 5, 8, 5);
                item.BorderBrush = StudioUi.B(StudioUi.Line);
                item.BorderThickness = new Thickness(0, 0, 0, 1);
                item.Resources.Add(SystemColors.HighlightBrushKey, StudioUi.B(StudioUi.ActionHead));
                _list.Items.Add(item);
            }
            _count.Text = _vm.Project.Hooks.Count + " 个";
        }

        private HookDef Selected()
        {
            ListBoxItem item = _list.SelectedItem as ListBoxItem;
            return item == null ? null : item.Tag as HookDef;
        }

        private void OnAdd(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null) return;
            HookDef h = new HookDef
            {
                Id = "hook-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                Point = HookPoints.BeforeInstall,
                Command = "cmd.exe /c echo before-install"
            };
            HookDialog dlg = new HookDialog(h) { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true) { _vm.Project.Hooks.Add(h); Refresh(); }
        }

        private void OnEdit(object sender, RoutedEventArgs e)
        {
            HookDef h = Selected();
            if (h == null) return;
            HookDialog dlg = new HookDialog(h) { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true) Refresh();
        }

        private void OnDelete(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null) return;
            HookDef h = Selected();
            if (h == null) return;
            _vm.Project.Hooks.Remove(h);
            Refresh();
        }
    }
}
