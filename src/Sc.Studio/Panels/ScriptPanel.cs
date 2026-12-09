using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SetupCraft.Core.Install;
using SetupCraft.Scripting;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// Lua 脚本编辑面板：左侧脚本列表 CRUD、中间带行号的大编辑框、右侧规整/试运行。
    /// 脚本随工程往返、随包嵌入 SCRIPTS 区段，安装期由 SetupRuntime 在钩子时机执行。
    /// </summary>
    public sealed class ScriptPanel : UserControl
    {
        private readonly Shell.StudioViewModel _vm;
        private readonly ListBox _list = new ListBox
        {
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            DisplayMemberPath = "Name",
            ItemContainerStyle = ScriptItemStyle()
        };
        private readonly TextBox _editor = new TextBox
        {
            AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"), FontSize = 13,
            TextWrapping = TextWrapping.NoWrap, BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 6, 10, 6), AcceptsTab = true
        };
        private readonly TextBlock _lineNumbers = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"), FontSize = 13,
            TextAlignment = TextAlignment.Right, Foreground = StudioUi.B(StudioUi.Muted),
            Padding = new Thickness(6, 6, 8, 6), VerticalAlignment = VerticalAlignment.Top
        };
        private readonly ScrollViewer _lineScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
        };
        private readonly Border _placeholder;
        private readonly TextBlock _status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly TextBox _nameBox = StudioUi.Input("");
        private readonly TextBox _timeoutBox = StudioUi.Input("");
        private readonly TextBox _memBox = StudioUi.Input("");
        // L1：试运行模式选择（脚本体 / 各生命周期钩子），让"脚本什么时候被调用"可见且可模拟。
        private readonly ComboBox _runMode = new ComboBox
        {
            Margin = new Thickness(0, 0, 0, 4), FontSize = 12
        };
        // L2：静态解析当前脚本定义了哪些 on_xxx 钩子，显式展示"绑定"关系。
        private readonly TextBlock _hooks = new TextBlock
        {
            FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6)
        };
        // U16：Lua API 速查（签名/说明/示例来自 LuaApiRegistry 单一真源，避免手写清单漂移）。
        private readonly TextBox _apiBox = new TextBox
        {
            IsReadOnly = true, AcceptsReturn = true,
            FontFamily = new FontFamily("Consolas"), FontSize = 11,
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderBrush = StudioUi.B(StudioUi.Line), BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 4, 6, 4), MinHeight = 200, MaxHeight = 260
        };
        private bool _loading;

        /// <summary>U16：右侧 API 速查框，供测试与宿主定位；文本由 LuaApiRegistry 生成。</summary>
        public TextBox ApiReferenceBox { get { return _apiBox; } }

        /// <summary>U16：从 API 注册表生成「签名 · 说明 · 示例」速查文本（单一真源）。</summary>
        public static string BuildApiQuickReferenceText()
        {
            StringBuilder sb = new StringBuilder();
            string category = null;
            foreach (LuaApiDescriptor d in LuaApiRegistry.All())
            {
                if (!string.Equals(category, d.Category, StringComparison.Ordinal))
                {
                    category = d.Category;
                    if (sb.Length > 0) sb.AppendLine();
                    sb.Append("【").Append(category).Append("】").AppendLine();
                }
                sb.Append("· ").AppendLine(d.Signature ?? d.Name);
                sb.Append("  ").AppendLine(d.Description ?? string.Empty);
                sb.Append("  示例：").AppendLine(d.Example ?? string.Empty);
            }
            return sb.ToString();
        }

        public ScriptPanel(Shell.StudioViewModel vm)
        {
            _vm = vm;
            _lineScroll.Content = _lineNumbers;
            _placeholder = BuildPlaceholder();
            _runMode.Items.Add("脚本体（直接执行）");
            _runMode.Items.Add("on_load（加载/启动）");
            _runMode.Items.Add("on_page（向导翻页）");
            _runMode.Items.Add("on_before_install（安装前）");
            _runMode.Items.Add("on_after_install（安装后）");
            _runMode.SelectedIndex = 0;
            BuildLayout();
            LoadFromModel();
            _vm.ProjectChanged += delegate(object s, EventArgs e) { LoadFromModel(); };
        }

        private static Style ScriptItemStyle()
        {
            const string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{x:Type ListBoxItem}'>" +
                "  <Setter Property='Padding' Value='10,8,10,8'/><Setter Property='FontSize' Value='12'/>" +
                "  <Setter Property='BorderThickness' Value='0,0,0,1'/><Setter Property='BorderBrush' Value='#E8EDF4'/>" +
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

        private static Border BuildPlaceholder()
        {
            TextBlock t = new TextBlock
            {
                Text = "请创建 Lua 脚本\n\n点击左侧「+ 新增」新建一段脚本，即可在此编辑。",
                FontSize = 13, Foreground = StudioUi.B(StudioUi.Muted),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap
            };
            return new Border { Background = Brushes.White, Child = t };
        }

        private void BuildLayout()
        {
            Grid root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });

            DockPanel left = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)) };
            Border leftHead = StudioUi.PanelHeader("脚本列表", StudioUi.ActionHead, "双击改名");
            DockPanel.SetDock(leftHead, Dock.Top);
            left.Children.Add(leftHead);
            WrapPanel crud = new WrapPanel { Margin = new Thickness(6, 6, 6, 4) };
            crud.Children.Add(StudioUi.SmallButton("+ 新增", delegate { AddScript(); }, 62));
            crud.Children.Add(StudioUi.SmallButton("重命名", delegate { RenameScript(); }, 64));
            crud.Children.Add(StudioUi.SmallButton("删除", delegate { RemoveScript(); }, 50));
            DockPanel.SetDock(crud, Dock.Top);
            left.Children.Add(crud);
            _list.SelectionChanged += delegate(object s, SelectionChangedEventArgs e) { LoadEditor(); };
            _list.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e) { RenameScript(); };
            left.Children.Add(_list);
            Grid.SetColumn(left, 0);
            root.Children.Add(left);
            root.Children.Add(VerticalSplitter(1));

            DockPanel mid = new DockPanel { Background = Brushes.White };
            Border midHead = StudioUi.PanelHeader("脚本编辑", StudioUi.PageHead, "Lua · 沙箱执行");
            DockPanel.SetDock(midHead, Dock.Top);
            mid.Children.Add(midHead);
            Grid editorGrid = new Grid();
            editorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            editorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Border gutter = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF7, 0xFA)),
                BorderBrush = StudioUi.B(StudioUi.Line), BorderThickness = new Thickness(0, 0, 1, 0),
                Child = _lineScroll
            };
            Grid.SetColumn(gutter, 0);
            editorGrid.Children.Add(gutter);
            Grid.SetColumn(_editor, 1);
            editorGrid.Children.Add(_editor);
            Grid.SetColumnSpan(_placeholder, 2);
            editorGrid.Children.Add(_placeholder);
            _editor.TextChanged += delegate(object s, TextChangedEventArgs e) { UpdateLineNumbers(); SaveEditor(); };
            _editor.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(
                delegate(object s, ScrollChangedEventArgs e) { _lineScroll.ScrollToVerticalOffset(e.VerticalOffset); }));
            mid.Children.Add(editorGrid);
            Grid.SetColumn(mid, 2);
            root.Children.Add(mid);
            root.Children.Add(VerticalSplitter(3));

            DockPanel right = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)) };
            Border rightHead = StudioUi.PanelHeader("脚本操作", StudioUi.ActionHead, "规整·试运行");
            DockPanel.SetDock(rightHead, Dock.Top);
            right.Children.Add(rightHead);
            StackPanel ops = new StackPanel { Margin = new Thickness(10, 10, 10, 6) };
            ops.Children.Add(new TextBlock { Text = "脚本名", FontSize = 11, Foreground = StudioUi.B(StudioUi.Muted), Margin = new Thickness(0, 0, 0, 3) });
            _nameBox.Margin = new Thickness(0, 0, 0, 6);
            _nameBox.LostFocus += delegate(object s, RoutedEventArgs e) { RenameScriptViaBox(); };
            ops.Children.Add(_nameBox);
            ops.Children.Add(StudioUi.SmallButton("✓ 保存名称", delegate { RenameScriptViaBox(); }, 88));
            ops.Children.Add(new TextBlock { Text = "超时(ms，0=默认2秒)", FontSize = 11, Foreground = StudioUi.B(StudioUi.Muted), Margin = new Thickness(0, 4, 0, 3) });
            _timeoutBox.Margin = new Thickness(0, 0, 0, 4);
            _timeoutBox.LostFocus += delegate(object s, RoutedEventArgs e) { SaveLimits(); };
            ops.Children.Add(_timeoutBox);
            ops.Children.Add(new TextBlock { Text = "内存上限(MB，0=默认128，-1=不限)", FontSize = 11, Foreground = StudioUi.B(StudioUi.Muted), Margin = new Thickness(0, 2, 0, 3) });
            _memBox.Margin = new Thickness(0, 0, 0, 6);
            _memBox.LostFocus += delegate(object s, RoutedEventArgs e) { SaveLimits(); };
            ops.Children.Add(_memBox);
            ops.Children.Add(StudioUi.SmallButton("≡ 规整缩进", delegate { TidyScript(); }, 88));
            ops.Children.Add(new TextBlock { Text = "试运行方式", FontSize = 11, Foreground = StudioUi.B(StudioUi.Muted), Margin = new Thickness(0, 6, 0, 3) });
            ops.Children.Add(_runMode);
            ops.Children.Add(StudioUi.SmallButton("▷ 试运行", delegate { TryRun(); }, 88));
            ops.Children.Add(_hooks);
            ops.Children.Add(new TextBlock
            {
                Text = "脚本里定义的 on_xxx 函数会由安装器在这些时机自动调用：\n"
                     + "· on_load：脚本加载后（可初始化变量）\n"
                     + "· on_page：向导每次翻页\n"
                     + "· on_before_install：安装前（写变量/请求能力，可影响安装计划）\n"
                     + "· on_after_install：安装完成后\n\n"
                     + "白名单 API 共 " + LuaApiRegistry.Count + " 项，完整参数签名、说明与示例见下方「API 速查」。"
                     + " 超时/内存上限见上方输入框（进程内 soft 限制）。",
                FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted), TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 6)
            });
            ops.Children.Add(_status);
            ops.Children.Add(new TextBlock
            {
                Text = "API 速查（签名 · 说明 · 示例，可复制）",
                FontSize = 11, FontWeight = FontWeights.SemiBold,
                Foreground = StudioUi.B(StudioUi.PageHead),
                Margin = new Thickness(0, 10, 0, 4)
            });
            _apiBox.Text = BuildApiQuickReferenceText();
            ops.Children.Add(_apiBox);
            ScrollViewer rightSv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = ops };
            right.Children.Add(rightSv);
            Grid.SetColumn(right, 4);
            root.Children.Add(right);
            Content = root;
        }

        private static GridSplitter VerticalSplitter(int column)
        {
            GridSplitter sp = new GridSplitter
            {
                Width = 6, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                Background = StudioUi.B(StudioUi.Line), Cursor = Cursors.SizeWE,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext
            };
            Grid.SetColumn(sp, column);
            return sp;
        }

        private void UpdateLineNumbers()
        {
            string text = _editor.Text ?? string.Empty;
            int lines = 1;
            for (int i = 0; i < text.Length; i++) if (text[i] == '\n') lines++;
            StringBuilder sb = new StringBuilder(lines * 4);
            for (int i = 1; i <= lines; i++) sb.Append(i).Append('\n');
            _lineNumbers.Text = sb.ToString();
        }

        private List<ScriptEntry> Scripts
        {
            get { return _vm.Project == null ? new List<ScriptEntry>() : _vm.Project.Scripts; }
        }

        private void LoadFromModel()
        {
            _loading = true;
            _list.Items.Clear();
            foreach (ScriptEntry s in Scripts) _list.Items.Add(s);
            if (_list.Items.Count > 0) _list.SelectedIndex = 0;
            _loading = false;
            LoadEditor();
        }

        private ScriptEntry Current { get { return _list.SelectedItem as ScriptEntry; } }

        private void LoadEditor()
        {
            if (_loading) return;
            ScriptEntry s = Current;
            bool has = s != null;
            _editor.IsEnabled = has;
            _placeholder.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            _editor.Text = has ? (s.Source ?? string.Empty) : string.Empty;
            _nameBox.Text = has ? (s.Name ?? string.Empty) : string.Empty;
            _timeoutBox.Text = has && s.TimeoutMs > 0 ? s.TimeoutMs.ToString() : string.Empty;
            _memBox.Text = has && s.MaxMemoryMb != 0 ? s.MaxMemoryMb.ToString() : string.Empty;
            UpdateLineNumbers();
            UpdateHooksDisplay();
            _status.Text = has ? "脚本：" + (s.Name ?? "") + "（源码输入即时保存）" : "尚无脚本。点击左侧「+ 新增」创建。";
        }

        /// <summary>L2：静态解析当前源码定义的 on_xxx 钩子，让"这段脚本绑定了哪些事件"在界面上可见。</summary>
        private void UpdateHooksDisplay()
        {
            ScriptEntry s = Current;
            if (s == null) { _hooks.Text = "已定义钩子：（无脚本）"; return; }
            List<string> found = ScriptHookParser.Parse((_editor.Text ?? s.Source ?? string.Empty));
            _hooks.Text = found.Count == 0
                ? "已定义钩子：无 —— 上方列出的 on_xxx 函数才会被安装器在对应时机自动调用。"
                : "已定义钩子：" + string.Join("、", found.ToArray());
        }

        private void RenameScript()
        {
            if (_loading) return;
            ScriptEntry s = Current;
            if (s == null) { _status.Text = "请先选中一个脚本再改名。"; return; }
            string input = StudioUi.PromptText(Window.GetWindow(this), "重命名 Lua 脚本", s.Name ?? "",
                delegate(string v) { return string.IsNullOrEmpty((v ?? "").Trim()) ? "名称不能为空。" : null; });
            if (input == null) return;
            string name = input.Trim();
            if (string.Equals(name, s.Name, StringComparison.Ordinal)) return;
            s.Name = name;
            _nameBox.Text = name;
            _list.Items.Refresh();
            _vm.NotifyProjectChanged();
            _status.Text = "已重命名为：" + name;
        }

        private void RenameScriptViaBox()
        {
            if (_loading) return;
            ScriptEntry s = Current;
            if (s == null) return;
            string name = (_nameBox.Text ?? "").Trim();
            if (name.Length == 0 || string.Equals(name, s.Name, StringComparison.Ordinal)) return;
            s.Name = name;
            _list.Items.Refresh();
            _vm.NotifyProjectChanged();
            _status.Text = "已重命名为：" + name;
        }

        private void SaveLimits()
        {
            if (_loading) return;
            ScriptEntry s = Current;
            if (s == null) return;
            int to, mem;
            if (!int.TryParse((_timeoutBox.Text ?? "").Trim(), out to) || to < 0) to = 0;
            if (!int.TryParse((_memBox.Text ?? "").Trim(), out mem)) mem = 0;
            if (s.TimeoutMs == to && s.MaxMemoryMb == mem) return;
            s.TimeoutMs = to;
            s.MaxMemoryMb = mem;
            _vm.NotifyProjectChanged();
            _status.Text = "护栏已更新：超时 " + (to > 0 ? to + "ms" : "默认2秒")
                         + "，内存 " + (mem < 0 ? "不限" : (mem == 0 ? "默认128MB" : mem + "MB"));
        }

        private void TidyScript()
        {
            if (_loading) return;
            if (Current == null) { _status.Text = "请先创建脚本。"; return; }
            string[] lines = (_editor.Text ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            StringBuilder sb = new StringBuilder();
            int depth = 0;
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.StartsWith("end", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("else", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("elseif", StringComparison.OrdinalIgnoreCase))
                    depth = Math.Max(0, depth - 1);
                sb.Append(line.Length > 0 ? new string(' ', depth * 2) + line : string.Empty).Append("\r\n");
                bool opens = line.StartsWith("function ", StringComparison.OrdinalIgnoreCase) ||
                             line.StartsWith("if ", StringComparison.OrdinalIgnoreCase) ||
                             line.StartsWith("for ", StringComparison.OrdinalIgnoreCase) ||
                             line.StartsWith("while ", StringComparison.OrdinalIgnoreCase) ||
                             line.StartsWith("do", StringComparison.OrdinalIgnoreCase);
                bool endsInline = line.EndsWith(" end", StringComparison.OrdinalIgnoreCase) ||
                                  line.Equals("end", StringComparison.OrdinalIgnoreCase);
                if (opens && !endsInline && !line.StartsWith("else", StringComparison.OrdinalIgnoreCase)) depth++;
            }
            _editor.Text = sb.ToString();
            _status.Text = "已规整缩进（2 空格/层）。";
        }

        private void SaveEditor()
        {
            if (_loading) return;
            ScriptEntry s = Current;
            if (s != null) s.Source = _editor.Text ?? string.Empty;
            UpdateHooksDisplay();
        }

        private void AddScript()
        {
            ScriptEntry s = new ScriptEntry { Name = NextName(), Source = DefaultSource };
            Scripts.Add(s);
            _loading = true;
            _list.Items.Add(s);
            _list.SelectedItem = s;
            _loading = false;
            LoadEditor();
            _vm.NotifyProjectChanged();
            _status.Text = "已新增脚本 " + s.Name;
        }

        private string NextName()
        {
            int i = 1;
            while (true)
            {
                string candidate = "脚本 " + i;
                bool used = false;
                foreach (ScriptEntry s in Scripts)
                    if (string.Equals(s.Name, candidate, StringComparison.OrdinalIgnoreCase)) { used = true; break; }
                if (!used) return candidate;
                i++;
            }
        }

        private void RemoveScript()
        {
            ScriptEntry s = Current;
            if (s == null) { _status.Text = "请先选中一个脚本。"; return; }
            Scripts.Remove(s);
            LoadFromModel();
            _vm.NotifyProjectChanged();
            _status.Text = "已删除脚本 " + s.Name;
        }

        private void TryRun()
        {
            if (Current == null) { _status.Text = "请先创建脚本。"; return; }
            string source = _editor.Text ?? string.Empty;
            StringBuilder logs = new StringBuilder();
            Dictionary<string, string> vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            LuaHostApi api = new LuaHostApi();
            api.Log = delegate(string m) { logs.Append(m).Append(" | "); };
            api.GetVar = delegate(string n) { string v; return vars.TryGetValue(n, out v) ? v : string.Empty; };
            api.SetVar = delegate(string n, string v) { vars[n] = v; };
            api.Capability = delegate(string k, string p) { return CapabilityCatalog.Find(k) != null; };
            api.UiText = delegate(string k) { return k; };
            LuaEngine engine = new LuaEngine(api);
            int timeout = Current.TimeoutMs, mem = Current.MaxMemoryMb;
            int mode = _runMode.SelectedIndex;
            LuaRunResult r;
            if (mode == 0)
            {
                // 脚本体：直接执行顶层语句（原有语义，保留）。
                r = engine.Execute(source, timeout, mem);
            }
            else
            {
                // L1：钩子模式——先 Load（注册函数），再 CallHook 真实触发，让"安装时会发生什么"可见。
                r = engine.Load(source, timeout, mem);
                if (r.Success)
                {
                    string hook = HookOfMode(mode);
                    r = engine.CallHook(hook);
                    logs.Insert(0, "调用钩子 " + hook + "：");
                    bool defined = ScriptHookParser.Parse(source).Contains(hook);
                    if (!defined) logs.Append("（此脚本未定义该函数，安装时也不会执行它。）");
                }
            }
            string logText = logs.Length > 0 ? " Log: " + logs.ToString().TrimEnd(' ', '|') : string.Empty;
            _status.Text = r.Success
                ? "试运行成功。" + logText
                : "试运行失败" + (r.LimitHit ? "（死循环/超时已中断）" : "") + "：" + r.Error + logText;
        }

        private static string HookOfMode(int mode)
        {
            switch (mode)
            {
                case 1: return ScriptHooks.OnLoad;
                case 2: return ScriptHooks.OnPage;
                case 3: return ScriptHooks.OnBeforeInstall;
                case 4: return ScriptHooks.OnAfterInstall;
                default: return ScriptHooks.OnLoad;
            }
        }

        // U16：模板注释里的 API 也带参数签名，签名取自注册表；完整说明见右侧速查。
        private static readonly string DefaultSource = BuildDefaultScriptSource();

        /// <summary>U16：生成新建脚本模板（常用 API 注释带真实签名，避免"只给名字没法写"）。</summary>
        public static string BuildDefaultScriptSource()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("-- 常用 API（完整签名/说明/示例见右侧「API 速查」）：");
            AppendSignature(sb, "Log");
            AppendSignature(sb, "GetVar");
            AppendSignature(sb, "SetVar");
            AppendSignature(sb, "Capability");
            AppendSignature(sb, "Navigate");
            AppendSignature(sb, "UiText");
            AppendSignature(sb, "GetArg");
            AppendSignature(sb, "UiGetProp");
            AppendSignature(sb, "UiSetProp");
            AppendSignature(sb, "UiSetVisible");
            AppendSignature(sb, "UiSetEnabled");
            sb.AppendLine();
            sb.AppendLine("function on_before_install(ctx)");
            sb.AppendLine("  Log('安装前脚本已执行')");
            sb.AppendLine("end");
            return sb.ToString();
        }

        private static void AppendSignature(StringBuilder sb, string name)
        {
            LuaApiDescriptor d = LuaApiRegistry.Find(name);
            sb.Append("--   ").AppendLine(d != null ? d.Signature : name);
        }
    }
}
