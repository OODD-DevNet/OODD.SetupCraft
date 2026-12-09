using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Core.Events;
using SetupCraft.Core.Model;
using SetupCraft.Studio.Canvas;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 事件编辑页（属性编辑 Tab 内的「事件」子页）：
    ///  - 选中元素 → 编辑 PageElement.Events（created/loaded/shown/interacted/hidden/destroyed）；
    ///  - 未选中元素 → 编辑 PageModel.Events（pageEntered/pageLeft）。
    /// 数据直接挂模型，随 ProjectSerializer 往返到 PAGES 与卸载页 JSON，无需额外持久化。
    /// 与 PageHookPanel 同构：直接改集合 + NotifyProjectChanged（无命令栈，保持仓库既有做法）。
    /// </summary>
    public sealed class EventPanel : UserControl
    {
        private readonly StudioViewModel _vm;
        private readonly StudioCanvas _canvas;
        private readonly ListBox _list;
        private readonly TextBlock _scope;

        public EventPanel(StudioViewModel vm, StudioCanvas canvas)
        {
            _vm = vm;
            _canvas = canvas;

            DockPanel root = new DockPanel { Background = Brushes.White };
            _scope = new TextBlock
            {
                Text = "", FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Border header = StudioUi.PanelHeader("事件", StudioUi.ActionHead, "");
            ((Grid)header.Child).Children.Add(_scope);
            Grid.SetColumn(_scope, 1);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 6) };
            bar.Children.Add(StudioUi.SmallButton("+ 事件", OnAdd, 58));
            bar.Children.Add(StudioUi.SmallButton("编辑", OnEdit, 44));
            bar.Children.Add(StudioUi.SmallButton("删除", OnDelete, 44));
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);

            _list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.White };
            _list.MouseDoubleClick += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) { OnEdit(s, null); };
            root.Children.Add(_list);

            TextBlock hint = StudioUi.Hint("事件在运行时由统一派发器执行：组件事件随控件生命周期触发，页面事件在切页时触发。Lua 可调用 UiSetProp/UiGetProp/UiSetVisible/UiSetEnabled/SetVar/Log 等 API。");
            DockPanel.SetDock(hint, Dock.Bottom);
            root.Children.Add(hint);

            Content = root;
            _canvas.SelectionChanged += delegate(object s, EventArgs e) { Refresh(); };
            _vm.CurrentPageChanged += delegate(object s, EventArgs e) { Refresh(); };
            _vm.ProjectChanged += delegate(object s, EventArgs e) { Refresh(); };
            Refresh();
        }

        private List<EventBinding> CurrentList()
        {
            PageElement el = _canvas.SelectedElement;
            if (el != null) return el.Events;
            PageModel page = _vm.CurrentPage;
            return page == null ? null : page.Events;
        }

        private void Refresh()
        {
            _list.Items.Clear();
            List<EventBinding> list = CurrentList();
            PageElement el = _canvas.SelectedElement;
            _scope.Text = el != null
                ? "元素 " + (string.IsNullOrEmpty(el.Id) ? el.Type : el.Id) + " · " + el.Type
                : (_vm.CurrentPage == null ? "（未选择页面）" : "页面 " + _vm.CurrentPage.Title + " · pageEntered/pageLeft");
            if (list == null) return;
            foreach (EventBinding b in list)
            {
                StackPanel cell = new StackPanel();
                cell.Children.Add(new TextBlock
                {
                    Text = b.Event + " · " + ComponentLifecycle.Describe(b.Event) + "（" + b.Actions.Count + " 个动作）",
                    FontSize = 12, Foreground = StudioUi.B(StudioUi.Ink),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                string summary = "";
                if (b.Actions.Count > 0)
                {
                    summary = (b.Actions[0].Kind ?? "") + ": " + (b.Actions[0].Content ?? "");
                    summary = summary.Replace("\r", " ").Replace("\n", " ");
                    if (summary.Length > 72) summary = summary.Substring(0, 72) + "…";
                }
                cell.Children.Add(new TextBlock
                {
                    Text = summary, FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted),
                    TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0)
                });
                ListBoxItem item = new ListBoxItem
                {
                    Content = cell, Tag = b, Padding = new Thickness(10, 5, 8, 5),
                    BorderBrush = StudioUi.B(StudioUi.Line), BorderThickness = new Thickness(0, 0, 0, 1)
                };
                item.Resources.Add(SystemColors.HighlightBrushKey, StudioUi.B(StudioUi.ActionHead));
                _list.Items.Add(item);
            }
        }

        private EventBinding Selected()
        {
            ListBoxItem item = _list.SelectedItem as ListBoxItem;
            return item == null ? null : item.Tag as EventBinding;
        }

        private void OnAdd(object sender, RoutedEventArgs e)
        {
            List<EventBinding> list = CurrentList();
            if (list == null) return;
            EventBinding b = new EventBinding();
            EventDialog dlg = new EventDialog(b, _canvas.SelectedElement == null,
                _vm.Project == null ? null : _vm.Project.Scripts, VariableCatalog.Names(_vm.Project)) { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true)
            {
                list.Add(b);
                _vm.NotifyProjectChanged();
                Refresh();
            }
        }

        private void OnEdit(object sender, RoutedEventArgs e)
        {
            EventBinding b = Selected();
            if (b == null) return;
            EventDialog dlg = new EventDialog(b, _canvas.SelectedElement == null,
                _vm.Project == null ? null : _vm.Project.Scripts, VariableCatalog.Names(_vm.Project)) { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true)
            {
                _vm.NotifyProjectChanged();
                Refresh();
            }
        }

        private void OnDelete(object sender, RoutedEventArgs e)
        {
            List<EventBinding> list = CurrentList();
            EventBinding b = Selected();
            if (list == null || b == null) return;
            list.Remove(b);
            _vm.NotifyProjectChanged();
            Refresh();
        }
    }

    /// <summary>U18：事件对话框的展示规则（纯函数，便于回归锁定"什么时候显示什么"）。</summary>
    public static class EventDialogLayout
    {
        /// <summary>下拉项文案：原始事件名 + 人话解释，写回模型时仍取原始名。</summary>
        public static string EventOption(string name)
        {
            return name + " — " + ComponentLifecycle.Describe(name);
        }

        /// <summary>只有 Lua 动作才有"引用工程脚本"概念；cmd / powershell 必须内联命令。</summary>
        public static bool IsScriptRefApplicable(string kind)
        {
            return string.Equals(kind, EventActionKinds.Lua, StringComparison.OrdinalIgnoreCase);
        }

        public static string ContentLabel(string kind)
        {
            if (string.Equals(kind, EventActionKinds.Cmd, StringComparison.OrdinalIgnoreCase)) return "命令行";
            if (string.Equals(kind, EventActionKinds.PowerShell, StringComparison.OrdinalIgnoreCase)) return "PowerShell 脚本";
            return "Lua 脚本";
        }

        public static string ContentHint(string kind, bool referenced)
        {
            if (!IsScriptRefApplicable(kind))
                return "此处直接填写运行时执行的命令 / 脚本；可使用 {变量} 占位符。此处不支持引用「Lua 脚本」页的脚本。";
            return referenced
                ? "内容来自「Lua 脚本」页引用的脚本，只读；改脚本后所有引用它的事件在下次出包自动同步。"
                : "可直接写 Lua（UiSetProp('id','Text','值')、UiGetProp、UiSetVisible、UiSetEnabled、SetVar、Log 等），或在上方的「引用脚本」选工程脚本，避免多处重复粘贴。";
        }

        public static Visibility ShowWhen(bool condition)
        {
            return condition ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>事件绑定对话框：事件名 + 动作序列（lua/cmd/powershell），脚本内容多行编辑。</summary>
    public sealed class EventDialog : Window
    {
        /// <summary>下拉项：显示带解释的 Label，写回模型用原始 Name。</summary>
        private sealed class EventOptionItem
        {
            public string Name { get; set; }
            public string Label { get; set; }
            public override string ToString() { return Label; }
        }

        private readonly EventBinding _binding;
        private readonly bool _pageLevel;
        private readonly ComboBox _event;
        private readonly ListBox _actions;
        private readonly ComboBox _kind;
        private readonly ComboBox _scriptRef;
        private readonly List<SetupCraft.Core.Install.ScriptEntry> _scripts;
        private readonly string[] _variables;
        private readonly TextBox _content;
        private readonly TextBox _timeout;
        private readonly TextBox _when;
        private readonly TextBox _rollback;
        private readonly CheckBox _continueOnError;
        private readonly CheckBox _rollbackOnFailure;
        private readonly Grid _scriptRefRow;
        private readonly TextBlock _contentLabelText;
        private readonly TextBlock _contentHintText;
        private readonly StackPanel _actionEditor;
        private readonly TextBlock _noActionHint;
        private readonly Grid _rollbackRow;
        private EventAction _current;

        /// <summary>U18：供测试/宿主观察动态布局状态（不需要真的弹出模态框）。</summary>
        public Grid ScriptRefRow { get { return _scriptRefRow; } }
        public Grid RollbackRow { get { return _rollbackRow; } }
        public StackPanel ActionEditor { get { return _actionEditor; } }
        public TextBlock NoActionHint { get { return _noActionHint; } }
        public string ContentLabelText { get { return _contentLabelText.Text; } }
        public string ContentHintText { get { return _contentHintText.Text; } }
        public string ContentText { get { return _content.Text; } }
        public bool ContentReadOnly { get { return _content.IsReadOnly; } }
        public string ActionKind
        {
            get { return _kind.SelectedItem as string; }
            set { if (_kind.Items.Contains(value)) _kind.SelectedItem = value; }
        }
        public bool HasAction { get { return _current != null; } }

        public EventDialog(EventBinding binding, bool pageLevel, List<SetupCraft.Core.Install.ScriptEntry> scripts, IEnumerable<string> variables = null)
        {
            _binding = binding;
            _pageLevel = pageLevel;
            _scripts = scripts ?? new List<SetupCraft.Core.Install.ScriptEntry>();
            _variables = variables == null ? ProjectValidator.KnownVariableNames() : new List<string>(variables).ToArray();
            Title = "事件 — " + (string.IsNullOrEmpty(binding.Event) ? "新事件" : binding.Event);
            Width = 640;
            Height = 560;
            MinWidth = 520;
            MinHeight = 420;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = StudioUi.B(StudioUi.Shell);

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Border header = StudioUi.PanelHeader("事件动作", StudioUi.ActionHead, binding.Event ?? "");
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            StackPanel body = new StackPanel { Margin = new Thickness(14, 10, 14, 8) };
            body.Children.Add(StudioUi.Hint(_pageLevel
                ? "页面事件在导航切页时派发；下拉项已标注每个事件的含义。"
                : "组件事件随控件生命周期派发；下拉项已标注每个事件的含义。"));
            // U18：下拉显示「事件名 — 含义」；SelectedValue 仍是原始事件名，模型零污染。
            _event = new ComboBox
            {
                Height = 26, FontSize = 12, IsEditable = false,
                DisplayMemberPath = "Label", SelectedValuePath = "Name"
            };
            foreach (string name in _pageLevel
                ? new string[] { ComponentLifecycle.PageEntered, ComponentLifecycle.PageLeft }
                : ComponentLifecycle.ComponentOrder)
                _event.Items.Add(new EventOptionItem { Name = name, Label = EventDialogLayout.EventOption(name) });
            _event.SelectedValue = binding.Event ?? (_pageLevel ? ComponentLifecycle.PageEntered : ComponentLifecycle.Interacted);
            if (_event.SelectedValue == null && _event.Items.Count > 0) _event.SelectedIndex = 0;
            body.Children.Add(StudioUi.FieldRow("事件", _event));

            body.Children.Add(StudioUi.SectionTitle("动作（按列表顺序执行）"));
            StackPanel actionBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            actionBar.Children.Add(StudioUi.SmallButton("+ Lua 脚本", OnAddLua, 88));
            actionBar.Children.Add(StudioUi.SmallButton("+ 命令", OnAddCmd, 68));
            actionBar.Children.Add(StudioUi.SmallButton("删除动作", OnDeleteAction, 78));
            body.Children.Add(actionBar);
            _actions = new ListBox { Height = 88, BorderThickness = new Thickness(1), BorderBrush = StudioUi.B(StudioUi.Line), Background = Brushes.White };
            _actions.SelectionChanged += OnActionSelect;
            body.Children.Add(_actions);

            // U18：无动作时只显示引导语；有动作才展开动作内容，避免一堆空白输入框。
            _noActionHint = StudioUi.Hint("尚无动作：请先点上方「+ Lua 脚本」或「+ 命令」新增，再选中它编辑内容。");
            body.Children.Add(_noActionHint);
            _actionEditor = new StackPanel();
            body.Children.Add(_actionEditor);
            _actionEditor.Children.Add(StudioUi.SectionTitle("动作内容"));
            _kind = new ComboBox { Height = 24, FontSize = 12 };
            foreach (string k in EventActionKinds.All) _kind.Items.Add(k);
            _kind.SelectionChanged += OnKindChanged;
            _actionEditor.Children.Add(StudioUi.FieldRow("类型", _kind));
            _scriptRef = new ComboBox { Height = 24, FontSize = 12 };
            _scriptRef.Items.Add("（内联编写，不使用工程脚本）");
            foreach (SetupCraft.Core.Install.ScriptEntry s in _scripts)
                if (s != null && !string.IsNullOrEmpty(s.Name)) _scriptRef.Items.Add(s.Name);
            _scriptRef.SelectedIndex = 0;
            _scriptRef.SelectionChanged += OnScriptRefChanged;
            _scriptRefRow = StudioUi.FieldRow("引用脚本（Lua）", _scriptRef);
            _actionEditor.Children.Add(_scriptRefRow);
            _content = new TextBox
            {
                AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, Height = 148,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Consolas"), FontSize = 12
            };
            Grid contentRow = new Grid();
            contentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
            contentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _contentLabelText = new TextBlock
            {
                Text = "Lua 脚本", FontSize = 12, Foreground = StudioUi.B(StudioUi.Muted),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid contentEditor = StudioFieldEditors.Variable(_content, _variables, true);
            Grid.SetColumn(_contentLabelText, 0);
            Grid.SetColumn(contentEditor, 1);
            contentRow.Children.Add(_contentLabelText);
            contentRow.Children.Add(contentEditor);
            _actionEditor.Children.Add(contentRow);
            _contentHintText = StudioUi.Hint("");
            _actionEditor.Children.Add(_contentHintText);
            _timeout = StudioUi.Input("0");
            _when = StudioUi.Input("");
            _rollback = StudioUi.Input("");
            _rollback.TextChanged += delegate(object s, TextChangedEventArgs e) { UpdateDynamicLayout(); };
            _actionEditor.Children.Add(StudioUi.FieldRow("超时 ms（0=默认）", _timeout));
            _actionEditor.Children.Add(StudioUi.FieldRow("条件 when", StudioFieldEditors.Variable(_when, _variables, true)));
            _rollbackRow = StudioUi.FieldRow("回滚脚本 / 命令", StudioFieldEditors.Variable(_rollback, _variables, true));
            _actionEditor.Children.Add(_rollbackRow);
            _continueOnError = new CheckBox { Content = "失败也继续后续动作", IsChecked = true, Foreground = StudioUi.B(StudioUi.Ink), Margin = new Thickness(84, 2, 0, 2) };
            _rollbackOnFailure = new CheckBox { Content = "失败时回滚已成功动作", Foreground = StudioUi.B(StudioUi.Ink), Margin = new Thickness(84, 2, 0, 2) };
            _rollbackOnFailure.Checked += delegate(object s, RoutedEventArgs e) { UpdateDynamicLayout(); };
            _rollbackOnFailure.Unchecked += delegate(object s, RoutedEventArgs e) { UpdateDynamicLayout(); };
            _actionEditor.Children.Add(_continueOnError);
            _actionEditor.Children.Add(_rollbackOnFailure);

            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body };
            Grid.SetRow(sv, 1);
            root.Children.Add(sv);

            StackPanel bar = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(12, 10, 12, 12)
            };
            bar.Children.Add(StudioUi.SmallButton("取消",
                delegate(object s, RoutedEventArgs e) { DialogResult = false; Close(); }, 60));
            bar.Children.Add(StudioUi.PrimaryButton("确定", OnOk));
            Grid.SetRow(bar, 2);
            root.Children.Add(bar);
            Content = root;

            LoadActions();
            if (_binding.Actions.Count > 0) _actions.SelectedIndex = 0;
            UpdateDynamicLayout();
        }

        private void LoadActions()
        {
            _actions.Items.Clear();
            foreach (EventAction a in _binding.Actions)
            {
                string content = string.IsNullOrEmpty(a.ScriptRef)
                    ? (a.Content ?? "").Replace("\r", " ").Replace("\n", " ")
                    : "引用脚本：" + a.ScriptRef;
                if (content.Length > 64) content = content.Substring(0, 64) + "…";
                ListBoxItem item = new ListBoxItem
                {
                    Content = a.Kind + ": " + (string.IsNullOrEmpty(content) ? "（空）" : content),
                    Tag = a, Padding = new Thickness(8, 3, 6, 3)
                };
                _actions.Items.Add(item);
            }
        }

        private void OnActionSelect(object sender, SelectionChangedEventArgs e)
        {
            CommitCurrent();
            ListBoxItem item = _actions.SelectedItem as ListBoxItem;
            _current = item == null ? null : item.Tag as EventAction;
            if (_current == null)
            {
                _content.Text = "";
                UpdateDynamicLayout();
                return;
            }
            _kind.SelectedItem = _current.Kind;
            string refName = _current.ScriptRef ?? string.Empty;
            if (string.IsNullOrEmpty(refName)) _scriptRef.SelectedIndex = 0;
            else
            {
                int idx = -1;
                for (int i = 0; i < _scriptRef.Items.Count; i++)
                    if (string.Equals(_scriptRef.Items[i] as string, refName, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
                if (idx >= 0) _scriptRef.SelectedIndex = idx;
                else
                {
                    // 工程里脚本被改名/删除：保留引用名并提示，避免静默变成内联空脚本。
                    _scriptRef.Items.Add(refName);
                    _scriptRef.SelectedIndex = _scriptRef.Items.Count - 1;
                }
            }
            _content.Text = string.IsNullOrEmpty(refName) ? (_current.Content ?? "") : SourceOf(refName);
            _content.IsReadOnly = !string.IsNullOrEmpty(refName);
            _timeout.Text = _current.TimeoutMs.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _when.Text = _current.When ?? "";
            _rollback.Text = _current.Rollback ?? "";
            _continueOnError.IsChecked = _current.ContinueOnError;
            _rollbackOnFailure.IsChecked = _current.RollbackOnFailure;
            UpdateDynamicLayout();
        }

        private string SourceOf(string name)
        {
            foreach (SetupCraft.Core.Install.ScriptEntry s in _scripts)
                if (s != null && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
                    return s.Source ?? string.Empty;
            return string.Empty;
        }

        private void OnScriptRefChanged(object sender, SelectionChangedEventArgs e)
        {
            string name = _scriptRef.SelectedItem as string;
            bool inline = string.IsNullOrEmpty(name) || _scriptRef.SelectedIndex == 0;
            _content.IsReadOnly = !inline;
            _content.Text = inline ? "" : SourceOf(name);
            UpdateDynamicLayout();
        }

        /// <summary>U18：切到 cmd / powershell 时丢弃脚本引用，避免把 Lua 源码带进命令行。</summary>
        private void OnKindChanged(object sender, SelectionChangedEventArgs e)
        {
            string kind = _kind.SelectedItem as string;
            if (!EventDialogLayout.IsScriptRefApplicable(kind) && _scriptRef.SelectedIndex > 0)
            {
                _scriptRef.SelectedIndex = 0;
                _content.Text = "";
            }
            _content.IsReadOnly = false;
            UpdateDynamicLayout();
        }

        /// <summary>U18：按"有无动作 / 动作类型 / 是否引用脚本 / 是否启用回滚"决定各区段显隐与文案。</summary>
        private void UpdateDynamicLayout()
        {
            bool has = _current != null;
            _actionEditor.Visibility = EventDialogLayout.ShowWhen(has);
            _noActionHint.Visibility = EventDialogLayout.ShowWhen(!has);
            if (!has) return;

            string kind = _kind.SelectedItem as string ?? EventActionKinds.Lua;
            bool lua = EventDialogLayout.IsScriptRefApplicable(kind);
            bool inline = _scriptRef.SelectedIndex <= 0;
            _scriptRefRow.Visibility = EventDialogLayout.ShowWhen(lua);
            if (!lua) _content.IsReadOnly = false;
            _contentLabelText.Text = EventDialogLayout.ContentLabel(kind);
            _contentHintText.Text = EventDialogLayout.ContentHint(kind, lua && !inline);
            _rollbackRow.Visibility = EventDialogLayout.ShowWhen(
                _rollbackOnFailure.IsChecked == true || !string.IsNullOrEmpty(_rollback.Text));
        }

        private void CommitCurrent()
        {
            if (_current == null) return;
            _current.Kind = _kind.SelectedItem as string ?? EventActionKinds.Lua;
            string name = _scriptRef.SelectedItem as string;
            bool inline = string.IsNullOrEmpty(name) || _scriptRef.SelectedIndex == 0;
            bool lua = EventDialogLayout.IsScriptRefApplicable(_current.Kind);
            // cmd / powershell 没有"引用工程脚本"语义，脚本引用只在 Lua 下生效。
            _current.ScriptRef = lua && !inline ? name : string.Empty;
            // 引用脚本时 Content 不落内联源码，出包时按 ScriptRef 展开；避免脚本改后副本过期。
            _current.Content = lua && !inline ? string.Empty : (_content.Text ?? "");
            int ms;
            _current.TimeoutMs = int.TryParse(_timeout.Text, out ms) && ms >= 0 ? ms : 0;
            _current.When = _when.Text ?? "";
            _current.Rollback = _rollback.Text ?? "";
            _current.ContinueOnError = _continueOnError.IsChecked == true;
            _current.RollbackOnFailure = _rollbackOnFailure.IsChecked == true;
        }

        private void OnAddLua(object sender, RoutedEventArgs e) { AddAction(EventActionKinds.Lua); }
        private void OnAddCmd(object sender, RoutedEventArgs e) { AddAction(EventActionKinds.Cmd); }

        private void AddAction(string kind)
        {
            CommitCurrent();
            EventAction a = new EventAction
            {
                Id = "act-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                Kind = kind,
                Content = kind == EventActionKinds.Lua ? "Log('hello from Lua')" : "cmd.exe /c echo hello"
            };
            _binding.Actions.Add(a);
            LoadActions();
            _actions.SelectedIndex = _binding.Actions.Count - 1;
        }

        private void OnDeleteAction(object sender, RoutedEventArgs e)
        {
            ListBoxItem item = _actions.SelectedItem as ListBoxItem;
            if (item == null) return;
            EventAction a = item.Tag as EventAction;
            _current = null;
            if (a != null) _binding.Actions.Remove(a);
            LoadActions();
            if (_actions.Items.Count > 0) _actions.SelectedIndex = 0;
            else UpdateDynamicLayout();
        }

        private void OnOk(object sender, RoutedEventArgs e)
        {
            CommitCurrent();
            string evt = (_event.SelectedValue as string ?? "").Trim();
            if (evt.Length == 0)
            {
                MessageBox.Show("请选择事件。", "事件", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _binding.Event = evt;
            DialogResult = true;
            Close();
        }
    }
}
