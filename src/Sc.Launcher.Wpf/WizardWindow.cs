using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SetupCraft.Core.Context;
using SetupCraft.Core.Model;
using SetupCraft.Core.Text;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.UI.Wpf.Builder;
using SetupCraft.UI.Wpf.Controls;
using SetupCraft.UI.Wpf.Theme;

namespace SetupCraft.Launcher.Wpf
{
    /// <summary>
    /// 安装向导窗口（UI 壳）：承载 SetupRuntime 的当前页（复用 Sc.Builder 同一渲染器），
    /// 底部导航按钮 / 进度条绑定 runtime 的命令与 Context.Progress。
    /// </summary>
    public sealed class WizardWindow : Window
    {
        private readonly SetupRuntime _runtime;
        private readonly ContentControl _pageHost;
        private readonly TextBlock _title;
        private readonly TextBlock _status;
        private readonly ProgressBar _progress;
        private readonly Button _back, _next, _cancel;
        private readonly StackPanel _bar;
        private readonly ScThemeTokens _theme;
        private readonly DispatcherTimer _progressTimer;
        private TextBlock _progressText; // 安装态进度文案（ApplyPhase 中创建）
        private readonly Button _closeButton;
        private bool _finishMode; // 完成/失败页：× 与 Esc 应走 Finish 而非 Cancel
        private bool _closeRequested; // 防止 Cancel/Finish 事件关窗回调与 RequestClose 重复
        /// <summary>U7：脚本 UI 操作按 elementId 定位当前页控件；每次 RenderPage 重建（旧页控件随即失效）。</summary>
        private readonly Dictionary<string, FrameworkElement> _eventElements =
            new Dictionary<string, FrameworkElement>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// chrome（语言/关闭）相对窗口右上角的缩进。设计页卡片按设计坐标内缩（典型 24 DIP），
        /// 若无条件把 chrome 锚到窗口边缘，就会落进卡片外的透明区、看起来"飘在窗口外"。
        /// 这里按卡片内缘再留一点 padding，让 chrome 稳定落在卡片内部右上角。
        /// </summary>
        public const double ChromeInset = 30;

        public WizardWindow(SetupRuntime runtime)
        {
            _runtime = runtime;
            // WYSIWYG：用工程主题（与 Studio 画布/预览同源），不再强制 Light
            _theme = runtime.Theme ?? BuiltInThemes.Light();
            Title = string.IsNullOrEmpty(runtime.Context.AppName) ? "SetupCraft 安装" : runtime.Context.AppName;
            // 任务栏/Alt-Tab 图标：优先从 setup.exe 的 PE 图标取工程配置的品牌图标；
            // 只有取不到时才回退启动器内嵌默认图标，绝不让默认蓝色 S 覆盖用户配置。
            ImageSource loadedIcon = WindowIconLoader.Load(typeof(WizardWindow).Assembly, runtime.PackagePath);
            if (loadedIcon != null) Icon = loadedIcon;
            Width = 760;
            Height = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            // 无边框透明：只显示设计画布（圆角 Card），不要 Windows 默认标题栏/外框。
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            ResizeMode = ResizeMode.NoResize;
            Background = Brushes.Transparent;
            Focusable = true;

            // 外层：三态内容 Grid + 悬浮关闭按钮；整窗可拖动（点非交互区）。
            Grid shell = new Grid();
            shell.Background = Brushes.Transparent; // 透明但可命中，供拖动
            shell.MouseLeftButtonDown += OnShellMouseDown;

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 标题
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 页面/进度/完成
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 进度条
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 状态文案
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 导航

            _title = new TextBlock
            {
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Foreground = WpfThemeBridge.Brush(_theme.TextPrimary),
                Margin = new Thickness(20, 14, 20, 8)
            };
            Grid.SetRow(_title, 0);
            root.Children.Add(_title);

            _pageHost = new ContentControl { Margin = new Thickness(20, 4, 20, 4) };
            Grid.SetRow(_pageHost, 1);
            root.Children.Add(_pageHost);

            _progress = new ProgressBar
            {
                Minimum = 0, Maximum = 1, Value = 0,
                Height = 12, Margin = new Thickness(20, 4, 20, 2)
            };
            Grid.SetRow(_progress, 2);
            root.Children.Add(_progress);

            _status = new TextBlock
            {
                FontSize = 11,
                Foreground = WpfThemeBridge.Brush(_theme.TextSecondary),
                Margin = new Thickness(20, 2, 20, 4),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetRow(_status, 3);
            root.Children.Add(_status);

            _bar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(20, 6, 20, 16)
            };
            // 兜底导航条：仅当页面未设计页内导航按钮时才显示，避免与设计按钮重复（双按钮）
            // 有页内按钮的页面走 WYSIWYG，导航由 ScBuilder 绑定的真实命令驱动
            _back = NavButton(ScLocalization.T("wizard.back"), runtime.Context.BackCommand, false);
            _cancel = NavButton(ScLocalization.T("wizard.cancel"), runtime.Context.CancelCommand, false);
            _next = NavButton(ScLocalization.T("wizard.next"), runtime.Context.NextCommand, true);
            _bar.Children.Add(_back);
            _bar.Children.Add(_cancel);
            _bar.Children.Add(_next);
            Grid.SetRow(_bar, 4);
            root.Children.Add(_bar);

            shell.Children.Add(root);

            // 悬浮关闭按钮：无边框后唯一的系统级出口（WYSIWYG 不把它画进设计页，只是窗口 chrome）。
            _closeButton = new Button
            {
                Content = "×",
                Width = 26, Height = 26,
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, ChromeInset, ChromeInset, 0),
                ToolTip = ScLocalization.T("wizard.close"),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = WpfThemeBridge.Brush(_theme.TextSecondary)
            };
            _closeButton.MouseEnter += delegate(object s, System.Windows.Input.MouseEventArgs e) { _closeButton.Background = WpfThemeBridge.Brush(_theme.SurfaceAlt); };
            _closeButton.MouseLeave += delegate(object s, System.Windows.Input.MouseEventArgs e) { _closeButton.Background = Brushes.Transparent; };
            _closeButton.Click += delegate(object s, RoutedEventArgs e) { RequestClose(); };
            Grid.SetZIndex(_closeButton, 10);
            shell.Children.Add(_closeButton);

            // 语言下拉不再作为宿主 chrome 硬编码：它由设计页里的 Variant=language 组合框承载，
            // 用户可自行决定放在哪一页/哪个位置，支持语种由工程「多语言」配置决定。

            Content = shell;
            KeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.Escape) RequestClose();
            };
            _runtime.PageChanged += delegate(object s, EventArgs e) { RenderPage(); };
            _runtime.InstallFinished += OnInstallFinished;
            // U32 续：中途 install 装完后设计页 finish 按钮只关窗，不再 ShowCompletion() 弹第二个完成页。
            _runtime.CloseRequested += delegate(object s, EventArgs e)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_closeRequested) return;
                    _closeRequested = true;
                    Close(); // 安装已在组件页完成，finish 只关窗，不再进 rt.Finish()/ShowCompletion
                }));
            };
            // U7：把 UI 读取/写入/显隐/导航/事件注册能力注入 Lua 事件动作（Launcher 层零 WPF 依赖）。
            _runtime.EventBindingsConfigurator = ConfigureLuaBindings;
            // 安装执行已移到后台线程：Context 事件在 worker 上触发，必须封送回 UI 线程再改可视树。
            runtime.Context.PhaseChanged += delegate(object s, EventArgs e) { Dispatcher.BeginInvoke(new Action(ApplyPhase)); };
            runtime.Context.ProgressChanged += delegate(object s, EventArgs e) { Dispatcher.BeginInvoke(new Action(ApplyProgress)); };
            ScLocalization.LanguageChanged += delegate(object s, EventArgs e) { Dispatcher.BeginInvoke(new Action(RefreshTexts)); };

            // 自持进度轮询：安装期每 100ms 把 Context.Progress 推到进度条（原 TickProgress 是无人调用的死代码）
            _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _progressTimer.Tick += delegate(object s, EventArgs e) { ApplyProgress(); };
            Unloaded += delegate(object s, RoutedEventArgs e) { _progressTimer.Stop(); };

            ApplyPhase();
            RenderPage();
            // U9：首屏页面级事件（pageEntered）在可视树就绪后派发一次。
            _runtime.NotifyFirstPageEntered();
        }

        private Button NavButton(string text, SetupCraft.Core.Context.IScCommand cmd, bool primary)
        {
            // 样式令牌由 ScBuilder.Build 在页面根注入；导航条在页面之外，需自带令牌字典供 DynamicResource 解析
            ResourceDictionary navTokens = WpfThemeBridge.Build(_theme);
            Button b = new Button
            {
                Content = text,
                MinWidth = 92,
                Height = 36,
                Margin = new Thickness(8, 0, 0, 0),
                Style = primary ? ScStyles.Button : ScStyles.OutlineButton
            };
            b.Resources.MergedDictionaries.Add(navTokens);
            b.Command = new CommandAdapter(cmd);
            return b;
        }

        /// <summary>语种切换后重绘：宿主 chrome + 当前设计页（语言下拉与整句翻译都在 ScBuilder 内）。</summary>
        private void RefreshTexts()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(RefreshTexts)); return; }
            _back.Content = ScLocalization.T("wizard.back");
            _cancel.Content = ScLocalization.T("wizard.cancel");
            if (_closeButton != null) _closeButton.ToolTip = ScLocalization.T("wizard.close");
            ApplyPhase();
        }

        /// <summary>无边框窗口拖动：点非交互区（卡片空白/画布）可拖动，按钮/输入框等不被抢走。</summary>
        private void OnShellMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
            DependencyObject src = e.OriginalSource as DependencyObject;
            while (src != null && src != this)
            {
                if (src is System.Windows.Controls.Primitives.ButtonBase || src is TextBox)
                    return; // 交互控件自行处理点击，不触发拖动
                src = VisualTreeHelper.GetParent(src);
            }
            try { DragMove(); } catch (InvalidOperationException) { /* 非鼠标按下态忽略 */ }
        }

        /// <summary>根据安装阶段切换 页面/进度/完成 三态 UI（唯一状态入口）。</summary>
        private void ApplyPhase()
        {
            InstallPhase phase = _runtime.Context.Phase;
            if (phase == InstallPhase.Installing)
            {
                // 运行时状态 UI（非设计画布）：用不透明主题底色，文字可读
                Background = WpfThemeBridge.Brush(_theme.SurfaceAlt);
                _title.Text = ScLocalization.T("install.running") + "…";
                _title.Visibility = Visibility.Visible;
                _pageHost.Margin = new Thickness(20, 4, 20, 4);
                _progress.Visibility = Visibility.Visible;
                _status.Visibility = Visibility.Visible;
                _bar.Visibility = Visibility.Visible;
                _progress.Value = 0;
                _progressText = CenterText(ScLocalization.T("install.running") + "…", 16);
                _pageHost.Content = _progressText;
                _status.Text = string.Empty;
                _back.IsEnabled = false;
                _next.IsEnabled = false;
                // Issue #45：安装中允许协作式取消（当前动作完成后停止并回滚）。
                _cancel.IsEnabled = !_runtime.CancelRequested;
                _cancel.Content = ScLocalization.T("wizard.cancel");
                _progressTimer.Start();
                return;
            }
            _progressTimer.Stop();

            if (phase == InstallPhase.Succeeded || phase == InstallPhase.Failed)
            {
                Background = WpfThemeBridge.Brush(_theme.SurfaceAlt);
                bool ok = phase == InstallPhase.Succeeded;
                bool needReboot = ok && _runtime.LastOutcome != null && _runtime.LastOutcome.RestartRequired;
                _title.Text = ScLocalization.T(ok ? "install.success" : "install.failure");
                _title.Visibility = Visibility.Visible;
                _pageHost.Margin = new Thickness(20, 4, 20, 4);
                _status.Visibility = Visibility.Visible;
                _bar.Visibility = Visibility.Visible;
                // v1.1 S09：pendingReboot 策略登记的文件将在重启后替换 → 完成页提示重启。
                string rebootHint = needReboot
                    ? (ScLocalization.CurrentCode.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                        ? "\n\n部分文件被占用，需重启电脑后完成替换，请稍后重启。"
                        : "\n\nSome files were locked; restart your computer to finish replacing them.")
                    : string.Empty;
                _pageHost.Content = CenterText(
                    ok ? "✓ " + ScLocalization.T("install.success") + "。\n\n" + ScLocalization.T("install.clickFinish") + rebootHint :
                         "✗ " + ScLocalization.T("install.failure") + "。\n\n" +
                         (_runtime.LastOutcome == null ? "" : _runtime.LastOutcome.Error), 16);
                _progress.Visibility = Visibility.Visible;
                _progress.Value = ok ? 1 : _progress.Value;
                _status.Text = ScLocalization.T(ok ? "install.success" : "install.failure") +
                               (needReboot ? (ScLocalization.CurrentCode.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "（需重启）" : " (restart required)") : "") +
                               (ok ? "" : "：" + (_runtime.LastOutcome == null ? "" : _runtime.LastOutcome.Error));
                _back.IsEnabled = false;
                _cancel.IsEnabled = false;
                // 完成/关闭按钮：直接调用 runtime.Finish()，避免走 Cancel 误报"用户取消安装"
                _next.IsEnabled = true;
                _next.Content = ScLocalization.T("wizard.finish");
                _next.Command = null;
                _next.Click -= OnFinishClick; // 防重复挂载
                _next.Click += OnFinishClick;
                _finishMode = true;
                return;
            }

            // Wizard：恢复页面视图 + 正常导航命令
            _finishMode = false;
            _next.Click -= OnFinishClick;
            _next.Command = new CommandAdapter(_runtime.Context.NextCommand);
            _cancel.IsEnabled = true;
            _progress.Visibility = Visibility.Collapsed;
            RenderPage();
        }

        private void OnFinishClick(object sender, RoutedEventArgs e)
        {
            FinishAndClose();
        }

        /// <summary>
        /// × / Esc 的统一出口（空壳功能修复）：完成/失败页走 Finish，其余阶段走 CancelCommand。
        /// 关键：Cancel 在安装中只请求协作式取消、不关窗（等当前动作结束并回滚），这是既有正确语义，
        /// 不能像旧代码那样直接 Close()——否则取消/回滚/离开钩子全部被绕过。
        /// </summary>
        private void RequestClose()
        {
            if (_closeRequested) return;
            if (_finishMode || ContextPhaseIsTerminal())
            {
                FinishAndClose();
                return;
            }
            _closeRequested = true;
            InstallPhase phase = _runtime.Context.Phase;
            if (phase == InstallPhase.Installing)
            {
                // 安装中只请求协作式取消（当前动作完成后回滚），窗口保留至结束——既有正确语义。
                if (_cancel.Command != null && _cancel.Command.CanExecute(null))
                    _cancel.Command.Execute(null);
                // 动作结束进入 Succeeded/Failed 后，用户可再按 ×/完成退出（重置守卫）。
                _closeRequested = false;
                return;
            }
            // Wizard 阶段：走 Cancel 触发离开钩子，然后真正关窗（OnInstallFinished 不关窗，必须显式调）。
            if (_cancel.Command != null && _cancel.Command.CanExecute(null))
                _cancel.Command.Execute(null);
            Close();
        }

        private void FinishAndClose()
        {
            if (_closeRequested) return;
            _closeRequested = true;
            _runtime.Finish();
            Close(); // OnInstallFinished 不关窗（仅呈现结果），完成/失败页的关闭由本方法显式执行
        }

        private TextBlock CenterText(string text, double size)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = WpfThemeBridge.Brush(_theme.TextPrimary),
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
        }

        private void ApplyProgress()
        {
            if (_runtime.Context.Phase != InstallPhase.Installing) return;
            double ratio = _runtime.Context.Progress;
            if (ratio > _progress.Value) _progress.Value = ratio;
            string label = _runtime.Context.ProgressLabel;
            string action = _runtime.Context.ProgressActionId;
            // Issue #45：取消请求后给反馈并禁用重复点击（令牌幂等，防二次回滚）。
            if (_runtime.CancelRequested)
            {
                _cancel.IsEnabled = false;
                _cancel.Content = "正在取消…";
                if (_progressText != null) _progressText.Text = "正在取消…\n已执行动作将在安全点停止并回滚";
                return;
            }
            if (_progressText != null)
                _progressText.Text = ScLocalization.T("install.running") +
                                     (string.IsNullOrEmpty(action) ? "" : " [" + action + "]") +
                                     (string.IsNullOrEmpty(label) ? "" : " " + label) +
                                     "\n" + ((int)(ratio * 100)) + "%";
        }

        private void RenderPage()
        {
            if (_runtime.Context.Phase != InstallPhase.Wizard) return; // 非向导态由 ApplyPhase 负责
            PageModel page = _runtime.CurrentPage;
            if (page == null) { _pageHost.Content = null; _title.Text = ScLocalization.T("wizard.finish"); return; }

            // WYSIWYG：向导页就是 Studio 设计的页面本身——同一 ScBuilder、同一主题、页内按钮原样呈现。
            // 页内 next/back/cancel 按钮由 ScBuilder.ApplyCommand 绑定真实导航命令，点击即可翻页/安装。
            bool hasDesignNav = HasDesignNavigation(page);
            Viewbox vb = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both };
            ScBuilder builder = new ScBuilder(_runtime.Context, _theme, false, true);
            // U6：组件生命周期事件 —— 把 ScBuilder 的 created/loaded 事件接到统一派发器。
            builder.LifecycleEventHook = delegate(string evt, SetupCraft.Core.Model.PageElement el,
                System.Collections.Generic.Dictionary<string, string> args)
            {
                _runtime.DispatchElementEvent(evt, el, args);
            };
            Canvas builtPage = builder.Build(page);
            vb.Child = builtPage;
            // U7：重建控件索引，保证脚本按 elementId 操作的是当前页控件（切页后旧引用立即失效）。
            _eventElements.Clear();
            IndexElements(builtPage);
            _pageHost.Content = vb;

            // 向导态：窗口背景透明，只显示设计画布那张圆角 Card（四周透出桌面）。
            Background = Brushes.Transparent;
            // 设计页没有宿主标题行/进度条/状态行（这些是设计内容的一部分才会出现）——向导态隐藏外壳，页面铺满。
            _title.Visibility = Visibility.Collapsed;
            _progress.Visibility = Visibility.Collapsed;
            _status.Visibility = Visibility.Collapsed;
            _pageHost.Margin = new Thickness(0);
            // 无边框：窗口尺寸 = 页面设计尺寸，设计画布 1:1 呈现，卡片四周透明露出桌面。
            Width = page.DesignWidth;
            Height = page.DesignHeight;
            // 页面自带导航按钮时抑制宿主底部条，彻底杜绝双按钮；否则兜底显示，保证无按钮页面也能前进。
            _bar.Visibility = hasDesignNav ? Visibility.Collapsed : Visibility.Visible;
            _next.Content = ScLocalization.T(_runtime.IsLastPage ? "wizard.install" : "wizard.next");
            _back.IsEnabled = _runtime.CurrentPageIndex > 0;
        }

        /// <summary>页面是否在设计时放置了 next/back/cancel 导航按钮。</summary>
        private static bool HasDesignNavigation(PageModel page)
        {
            if (page == null) return false;
            foreach (PageElement e in page.Elements)
                if (ScBuilder.IsNavigationElement(e) && e.IsVisible) return true;
            return false;
        }

        // ---------------- U7：Lua 事件脚本的 UI 宿主能力（真实作用于当前页控件）----------------

        private void ConfigureLuaBindings(SetupCraft.Scripting.LuaApiBindings b)
        {
            _runtime.ConfigureDefaultApiBindings(b); // U10：先叠加默认本地化/状态/数据交互能力
            b.UiGetPropHandler = GetUiProp;
            b.UiSetPropHook = SetUiProp;
            b.UiVisibleHook = SetUiVisible;
            b.UiEnabledHook = SetUiEnabled;
            b.EventRegisterHook = delegate(string eventName, string handlerName)
            { _runtime.RegisterDynamicHandler(eventName, handlerName); };
            b.NavigateHandler = delegate(string pageId)
            {
                if (Dispatcher.CheckAccess()) _runtime.NavigateTo(pageId);
                else Dispatcher.BeginInvoke(new Action(delegate { _runtime.NavigateTo(pageId); }));
            };
        }

        private void IndexElements(DependencyObject root)
        {
            if (root == null) return;
            string id = ScBuilder.GetElementId(root);
            if (!string.IsNullOrEmpty(id))
            {
                FrameworkElement fe = root as FrameworkElement;
                if (fe != null) _eventElements[id] = fe;
            }
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++) IndexElements(VisualTreeHelper.GetChild(root, i));
        }

        private FrameworkElement FindUi(string id)
        {
            FrameworkElement el;
            return id != null && _eventElements.TryGetValue(id, out el) ? el : null;
        }

        private string GetUiProp(string id, string prop)
        {
            FrameworkElement el = FindUi(id);
            if (el == null) return string.Empty;
            if (Dispatcher.CheckAccess()) return ReadUiProp(el, prop);
            string result = string.Empty;
            Dispatcher.Invoke(new Action(delegate { result = ReadUiProp(el, prop); }));
            return result;
        }

        private static string ReadUiProp(FrameworkElement el, string prop)
        {
            string key = (prop ?? string.Empty).ToLowerInvariant();
            switch (key)
            {
                case "text":
                    TextBox tb = el as TextBox;
                    if (tb != null) return tb.Text ?? string.Empty;
                    PasswordBox pb = el as PasswordBox;
                    if (pb != null) return pb.Password ?? string.Empty;
                    ContentControl cc = el as ContentControl;
                    if (cc != null) return cc.Content == null ? string.Empty : Convert.ToString(cc.Content, CultureInfo.InvariantCulture);
                    TextBlock block = el as TextBlock;
                    return block == null ? string.Empty : (block.Text ?? string.Empty);
                case "isenabled": return el.IsEnabled ? "true" : "false";
                case "isvisible":
                case "visibility": return el.Visibility == Visibility.Visible ? "true" : "false";
                case "left": return Canvas.GetLeft(el).ToString(CultureInfo.InvariantCulture);
                case "top": return Canvas.GetTop(el).ToString(CultureInfo.InvariantCulture);
                case "width": return el.Width.ToString(CultureInfo.InvariantCulture);
                case "height": return el.Height.ToString(CultureInfo.InvariantCulture);
                case "tooltip": return el.ToolTip == null ? string.Empty : Convert.ToString(el.ToolTip, CultureInfo.InvariantCulture);
                case "ischecked":
                    ToggleButton toggle = el as ToggleButton;
                    return toggle == null || toggle.IsChecked != true ? "false" : "true";
                case "value":
                    Selector selector = el as Selector;
                    if (selector != null && selector.SelectedItem != null)
                        return Convert.ToString(selector.SelectedItem, CultureInfo.InvariantCulture);
                    Slider slider = el as Slider;
                    return slider == null ? string.Empty : slider.Value.ToString(CultureInfo.InvariantCulture);
                default: return string.Empty;
            }
        }

        private void SetUiProp(string id, string prop, string value)
        {
            FrameworkElement el = FindUi(id);
            if (el == null) return;
            if (Dispatcher.CheckAccess()) ApplyUiProp(el, prop, value);
            else Dispatcher.BeginInvoke(new Action(delegate { ApplyUiProp(el, prop, value); }));
        }

        private static void ApplyUiProp(FrameworkElement el, string prop, string value)
        {
            string key = (prop ?? string.Empty).ToLowerInvariant();
            bool flag;
            double d;
            switch (key)
            {
                case "text":
                    TextBox tb = el as TextBox;
                    if (tb != null) { tb.Text = value ?? string.Empty; break; }
                    PasswordBox pb = el as PasswordBox;
                    if (pb != null) { pb.Password = value ?? string.Empty; break; }
                    // U20：ScTextBlock 是纯 TextBlock（非 ContentControl），此前 ReadUiProp 能读、这里却写不进去。
                    TextBlock blk = el as TextBlock;
                    if (blk != null) { blk.Text = value ?? string.Empty; break; }
                    ContentControl cc = el as ContentControl;
                    if (cc != null) cc.Content = value ?? string.Empty;
                    break;
                case "isenabled":
                    if (bool.TryParse(value, out flag)) el.IsEnabled = flag;
                    break;
                case "isvisible":
                case "visibility":
                    if (bool.TryParse(value, out flag)) el.Visibility = flag ? Visibility.Visible : Visibility.Collapsed;
                    break;
                case "left":
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) Canvas.SetLeft(el, d);
                    break;
                case "top":
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) Canvas.SetTop(el, d);
                    break;
                case "width":
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= 0) el.Width = d;
                    break;
                case "height":
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= 0) el.Height = d;
                    break;
                case "tooltip": el.ToolTip = value; break;
                case "ischecked":
                    ToggleButton toggle = el as ToggleButton;
                    if (toggle != null && bool.TryParse(value, out flag)) toggle.IsChecked = flag;
                    break;
                case "value":
                    Selector selector = el as Selector;
                    if (selector != null)
                    {
                        for (int i = 0; i < selector.Items.Count; i++)
                            if (string.Equals(Convert.ToString(selector.Items[i], CultureInfo.InvariantCulture), value, StringComparison.OrdinalIgnoreCase))
                            { selector.SelectedIndex = i; break; }
                        break;
                    }
                    Slider slider = el as Slider;
                    if (slider != null && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) slider.Value = d;
                    break;
            }
        }

        private void SetUiVisible(string id, bool visible)
        {
            FrameworkElement el = FindUi(id);
            if (el == null) return;
            if (Dispatcher.CheckAccess()) el.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            else Dispatcher.BeginInvoke(new Action(delegate { el.Visibility = visible ? Visibility.Visible : Visibility.Collapsed; }));
        }

        private void SetUiEnabled(string id, bool enabled)
        {
            FrameworkElement el = FindUi(id);
            if (el == null) return;
            if (Dispatcher.CheckAccess()) el.IsEnabled = enabled;
            else Dispatcher.BeginInvoke(new Action(delegate { el.IsEnabled = enabled; }));
        }

        private void OnInstallFinished(object sender, InstallEventArgs e)
        {
            // 三态切换由 Context.PhaseChanged 驱动（StartInstall 已 SetPhase）。
            // 完成/失败结果已由完成页文案呈现，用户点"完成"按钮直接 Close（OnFinishClick），不再重复弹窗。
            // 静默安装不显示 UI，保持无提示。
        }

        private bool ContextPhaseIsTerminal()
        {
            InstallPhase p = _runtime.Context.Phase;
            return p == InstallPhase.Succeeded || p == InstallPhase.Failed;
        }

        // 兼容旧调用：显式把当前进度推到进度条
        public void TickProgress() { ApplyProgress(); }
    }

    /// <summary>把 UI 无关的 IScCommand 适配成 WPF ICommand。</summary>
    internal sealed class CommandAdapter : System.Windows.Input.ICommand
    {
        private readonly SetupCraft.Core.Context.IScCommand _inner;
        public CommandAdapter(SetupCraft.Core.Context.IScCommand inner)
        {
            _inner = inner;
            // 转发内层命令的可用态变化（许可勾选后 Next 由灰变亮），否则按钮永远停留在初始 CanExecute 值
            if (_inner != null) _inner.CanExecuteChanged += delegate(object s, EventArgs e) { Raise(); };
        }
        public bool CanExecute(object parameter) { return _inner != null && _inner.CanExecute(parameter); }
        public void Execute(object parameter) { if (_inner != null) _inner.Execute(parameter); }
        public event EventHandler CanExecuteChanged;
        public void Raise() { EventHandler h = CanExecuteChanged; if (h != null) h(this, EventArgs.Empty); }
    }
}
