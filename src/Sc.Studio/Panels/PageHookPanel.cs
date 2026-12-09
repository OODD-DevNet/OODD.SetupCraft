using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 页面钩子编辑器（页面进入/离开时机）。与「生命周期」Tab 的安装期钩子分开：
    /// 页面钩子挂在 PageModel.Hooks，导航时由 PageHookEngine 触发；ProjectSerializer 持久化到 pages[].hooks。
    /// </summary>
    public sealed class PageHookPanel : UserControl
    {
        private readonly StudioViewModel _vm;
        private readonly ListBox _list;
        private readonly TextBlock _pageName;

        public PageHookPanel(StudioViewModel vm)
        {
            _vm = vm;
            DockPanel root = new DockPanel { Background = Brushes.White };

            _pageName = new TextBlock
            {
                Text = "", FontSize = 10,
                Foreground = StudioUi.B(StudioUi.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Border header = StudioUi.PanelHeader("页面钩子", StudioUi.ActionHead, "");
            ((Grid)header.Child).Children.Add(_pageName);
            Grid.SetColumn(_pageName, 1);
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
            _vm.CurrentPageChanged += delegate(object s, EventArgs e) { Refresh(); };
            _vm.ProjectChanged += delegate(object s, EventArgs e) { Refresh(); };
            Refresh();
        }

        private void Refresh()
        {
            _list.Items.Clear();
            PageModel page = _vm.CurrentPage;
            _pageName.Text = page == null ? "（未选择页面）" : page.Title;
            if (page == null) return;
            foreach (PageHook h in page.Hooks ?? new List<PageHook>())
            {
                StackPanel cell = new StackPanel();
                cell.Children.Add(new TextBlock
                {
                    Text = h.Point + (h.ContinueOnError ? "  (忽略失败)" : ""),
                    FontSize = 12, Foreground = StudioUi.B(StudioUi.Ink)
                });
                cell.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrEmpty(h.When) ? h.Command : ("[" + h.When + "] " + h.Command),
                    FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted),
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
        }

        private PageHook Selected()
        {
            ListBoxItem item = _list.SelectedItem as ListBoxItem;
            return item == null ? null : item.Tag as PageHook;
        }

        private List<SetupCraft.Core.Install.ScriptEntry> ScriptsOfProject()
        {
            return _vm.Project == null ? new List<SetupCraft.Core.Install.ScriptEntry>() : _vm.Project.Scripts;
        }

        private void OnAdd(object sender, RoutedEventArgs e)
        {
            if (_vm.CurrentPage == null) return;
            PageHook h = new PageHook
            {
                Id = "ph-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                Point = PageHookPoints.BeforeEnter,
                Command = "cmd.exe /c echo before-enter"
            };
            PageHookDialog dlg = new PageHookDialog(h, ScriptsOfProject()) { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true)
            {
                _vm.CurrentPage.Hooks.Add(h);
                _vm.NotifyProjectChanged();
                Refresh();
            }
        }

        private void OnEdit(object sender, RoutedEventArgs e)
        {
            PageHook h = Selected();
            if (h == null) return;
            PageHookDialog dlg = new PageHookDialog(h, ScriptsOfProject()) { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true) { _vm.NotifyProjectChanged(); Refresh(); }
        }

        private void OnDelete(object sender, RoutedEventArgs e)
        {
            if (_vm.CurrentPage == null) return;
            PageHook h = Selected();
            if (h == null) return;
            _vm.CurrentPage.Hooks.Remove(h);
            _vm.NotifyProjectChanged();
            Refresh();
        }
    }

    /// <summary>页面钩子编辑对话框：时机 / 命令 / 条件 / 忽略失败。</summary>
    internal sealed class PageHookDialog : Window
    {
        private readonly PageHook _hook;
        private readonly List<SetupCraft.Core.Install.ScriptEntry> _scripts;
        private readonly ComboBox _point;
        private readonly ComboBox _kind;
        private readonly ComboBox _scriptRef;
        private readonly TextBox _command;
        private readonly TextBox _when;
        private readonly CheckBox _ignore;

        public PageHookDialog(PageHook hook, List<SetupCraft.Core.Install.ScriptEntry> scripts)
        {
            _hook = hook;
            _scripts = scripts ?? new List<SetupCraft.Core.Install.ScriptEntry>();
            Title = "页面钩子 — " + hook.Id;
            Width = 480;
            Height = 380;
            MinWidth = 400;
            MinHeight = 300;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = StudioUi.B(StudioUi.Shell);

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Border header = StudioUi.PanelHeader("页面钩子", StudioUi.ActionHead, hook.Id);
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            StackPanel body = new StackPanel { Margin = new Thickness(16, 12, 16, 8) };
            body.Children.Add(StudioUi.Hint("页面钩子在导航时执行；before 钩子失败会阻止进入/离开当前页。"));
            _point = new ComboBox { ItemsSource = PageHookPoints.All(), Text = hook.Point, Height = 26 };
            body.Children.Add(StudioUi.FieldRow("时机", _point));
            _kind = new ComboBox { Height = 26 };
            _kind.Items.Add("cmd（命令行）");
            _kind.Items.Add("lua（执行 Lua 脚本）");
            _kind.SelectedIndex = string.Equals(hook.Kind, "lua", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            _kind.SelectionChanged += OnKindChanged;
            body.Children.Add(StudioUi.FieldRow("类型", _kind));
            _scriptRef = new ComboBox { Height = 26 };
            _scriptRef.Items.Add("（内联编写，不使用工程脚本）");
            foreach (SetupCraft.Core.Install.ScriptEntry s in _scripts)
                if (s != null && !string.IsNullOrEmpty(s.Name)) _scriptRef.Items.Add(s.Name);
            _scriptRef.SelectedIndex = 0;
            if (!string.IsNullOrEmpty(hook.ScriptRef))
            {
                for (int i = 0; i < _scriptRef.Items.Count; i++)
                    if (string.Equals(_scriptRef.Items[i] as string, hook.ScriptRef, StringComparison.OrdinalIgnoreCase))
                    { _scriptRef.SelectedIndex = i; break; }
            }
            _scriptRef.SelectionChanged += OnScriptRefChanged;
            body.Children.Add(StudioUi.FieldRow("引用脚本（在「Lua 脚本」页编辑）", _scriptRef));
            _when = StudioUi.Input(hook.When);
            _when.Tag = "为空=总是触发；支持 PlanCondition 表达式";
            ToolTipService.SetToolTip(_when, _when.Tag);
            body.Children.Add(StudioUi.FieldRow("条件 (when)", _when));
            _command = StudioUi.Input(string.IsNullOrEmpty(hook.ScriptRef) ? hook.Command : SourceOf(hook.ScriptRef));
            _command.AcceptsReturn = true;
            _command.TextWrapping = TextWrapping.Wrap;
            _command.Height = 120;
            _command.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _command.IsReadOnly = !string.IsNullOrEmpty(hook.ScriptRef);
            body.Children.Add(StudioUi.FieldRow("命令 / Lua 源码（引用时只读）", _command));
            _ignore = new CheckBox
            {
                Content = "失败也继续导航（不勾选时 before 钩子失败将阻止导航）",
                IsChecked = hook.ContinueOnError,
                Margin = new Thickness(84, 4, 0, 0),
                Foreground = StudioUi.B(StudioUi.Ink)
            };
            body.Children.Add(_ignore);

            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body };
            Grid.SetRow(sv, 1);
            root.Children.Add(sv);

            StackPanel bar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(12, 10, 12, 12)
            };
            bar.Children.Add(StudioUi.SmallButton("取消",
                delegate(object s, RoutedEventArgs e) { DialogResult = false; Close(); }, 60));
            bar.Children.Add(StudioUi.PrimaryButton("确定", OnOk));
            Grid.SetRow(bar, 2);
            root.Children.Add(bar);
            Content = root;
        }

        private string SourceOf(string name)
        {
            foreach (SetupCraft.Core.Install.ScriptEntry s in _scripts)
                if (s != null && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
                    return s.Source ?? string.Empty;
            return string.Empty;
        }

        private void OnKindChanged(object sender, SelectionChangedEventArgs e)
        {
            ApplyRefReadOnly();
        }

        private void OnScriptRefChanged(object sender, SelectionChangedEventArgs e)
        {
            ApplyRefReadOnly();
        }

        private void ApplyRefReadOnly()
        {
            string name = _scriptRef.SelectedItem as string;
            bool inline = string.IsNullOrEmpty(name) || _scriptRef.SelectedIndex == 0;
            _command.IsReadOnly = !inline;
            if (!inline) _command.Text = SourceOf(name);
        }

        private void OnOk(object sender, RoutedEventArgs e)
        {
            _hook.Point = _point.Text ?? string.Empty;
            _hook.When = _when.Text ?? string.Empty;
            _hook.Kind = _kind.SelectedIndex == 1 ? "lua" : "cmd";
            string name = _scriptRef.SelectedItem as string;
            bool inline = string.IsNullOrEmpty(name) || _scriptRef.SelectedIndex == 0;
            _hook.ScriptRef = inline ? string.Empty : name;
            // 引用脚本时不落内联副本，出包按 ScriptRef 展开，脚本改一次所有钩子同步。
            _hook.Command = inline ? (_command.Text ?? string.Empty) : string.Empty;
            _hook.ContinueOnError = _ignore.IsChecked == true;
            DialogResult = true;
            Close();
        }
    }
}
