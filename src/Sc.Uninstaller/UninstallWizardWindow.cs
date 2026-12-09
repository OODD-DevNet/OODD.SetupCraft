using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SetupCraft.Core.Context;
using SetupCraft.Core.Events;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Serialization;
using SetupCraft.Install;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.UI.Wpf.Builder;
using SetupCraft.UI.Wpf.Theme;

namespace SetupCraft.Uninstaller
{
    /// <summary>
    /// v2.1 卸载导引窗口：与安装向导复用同一个 ScBuilder 页面引擎，
    /// 页面来自卸载清单（自定义 uninstallPages）或内置默认页（DefaultUninstallPages）。
    /// 流程：确认 → 选项 → 开始 → 进度 → 完成。显式 /S 永不进入本窗口（Program 静默路径直跑）。
    /// </summary>
    internal sealed class UninstallWizardWindow : Window
    {
        private readonly UninstallManifest _manifest;
        private readonly List<PageModel> _pages;
        private readonly ScPageContext _ctx = new ScPageContext();
        private readonly ScThemeTokens _theme = BuiltInThemes.Light();
        private readonly ContentControl _pageHost;
        private readonly TextBlock _title;
        private readonly TextBlock _status;
        private readonly ProgressBar _progress;
        private readonly Button _back, _next, _cancel;
        private int _index;
        private bool _running;
        private bool _done;
        // 默认=用户取消：点窗口 X / 未走到完成页就关闭时绝不删状态文件与程序文件。
        private int _result = ExitCodes.UserCancelled;
        private string _logPath;
        /// <summary>U11：卸载态事件宿主（组件/页面事件 + Lua 动作 + UI 操作 API）。</summary>
        private readonly UninstallEventHost _events;

        public int Result { get { return _result; } }
        public string LogPath { get { return _logPath; } }

        public UninstallWizardWindow(UninstallManifest manifest, string logPath)
        {
            _manifest = manifest;
            _logPath = logPath;
            _pages = LoadPages(manifest);

            _ctx.AppName = manifest.AppName;
            _ctx.AppVersion = manifest.AppVersion;
            _ctx.Publisher = string.Empty;
            _ctx.SetVariable("keepData", true); // 默认勾选"保留用户数据"
            _ctx.NextCommand = new ScDelegateCommand(delegate(object o) { Next(); });
            _ctx.BackCommand = new ScDelegateCommand(delegate(object o) { Back(); });
            _ctx.CancelCommand = new ScDelegateCommand(delegate(object o) { Cancel(); });
            _ctx.FinishCommand = new ScDelegateCommand(delegate(object o) { Close(); });
            // U11：事件宿主接页面上下文与卸载日志（Lua 事件动作的变量回写会落到 _ctx）。
            _events = new UninstallEventHost(_ctx, AppendLog);

            Title = string.IsNullOrEmpty(manifest.AppName) ? "卸载程序" : "卸载 " + manifest.AppName;
            Width = 700;
            Height = 520;
            MinWidth = 560;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            // 与安装向导 WizardWindow 对齐：无系统边框，只显示设计画布/卡片。
            // 系统 × 消失后关闭/拖动/Esc 由下面的自绘 chrome 补齐，语义与原来一致（取消，绝不删文件）。
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            ResizeMode = ResizeMode.NoResize;
            Background = Brushes.Transparent;
            Focusable = true;
            Closing += OnClosing;

            // 透明外壳：整窗可拖动（点非交互区），中间是不透明圆角卡片。
            Grid shell = new Grid { Background = Brushes.Transparent };
            shell.MouseLeftButtonDown += OnShellMouseDown;
            Border card = new Border
            {
                Background = WpfThemeBridge.Brush(_theme.SurfaceAlt),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(24)
            };

            Grid root = new Grid();
            root.Margin = new Thickness(18);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _title = new TextBlock
            {
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Foreground = WpfThemeBridge.Brush(_theme.TextPrimary),
                Margin = new Thickness(4, 4, 4, 10)
            };
            Grid.SetRow(_title, 0);
            root.Children.Add(_title);

            _pageHost = new ContentControl { Margin = new Thickness(4) };
            Grid.SetRow(_pageHost, 1);
            root.Children.Add(_pageHost);

            _progress = new ProgressBar { Height = 12, Margin = new Thickness(4, 6, 4, 6), Visibility = Visibility.Collapsed };
            Grid.SetRow(_progress, 2);
            root.Children.Add(_progress);

            _status = new TextBlock
            {
                FontSize = 12,
                Foreground = WpfThemeBridge.Brush(_theme.TextPrimary),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 2, 4, 8)
            };
            Grid.SetRow(_status, 3);
            root.Children.Add(_status);

            StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            _back = MakeButton("上一步", OnBack);
            _next = MakeButton("下一步", OnNext);
            _cancel = MakeButton("取消", OnCancel);
            bar.Children.Add(_back);
            bar.Children.Add(_next);
            bar.Children.Add(_cancel);
            Grid.SetRow(bar, 4);
            root.Children.Add(bar);

            card.Child = root;
            shell.Children.Add(card);

            // 自绘关闭按钮：无边框后唯一的窗口级出口，语义等同系统 ×。
            Button close = new Button
            {
                Content = "×",
                Width = 26, Height = 26,
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 14, 14, 0),
                ToolTip = "关闭",
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = WpfThemeBridge.Brush(_theme.TextSecondary)
            };
            close.Click += delegate(object s, RoutedEventArgs e) { RequestClose(); };
            Grid.SetZIndex(close, 10);
            shell.Children.Add(close);

            Content = shell;
            KeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.Escape) RequestClose();
            };

            RenderPage();
            _events.NotifyFirstPageEntered();
        }

        /// <summary>无边框窗口拖动：点非交互区可拖动，按钮/输入框等不被抢走。</summary>
        private void OnShellMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
            DependencyObject src = e.OriginalSource as DependencyObject;
            while (src != null && src != this)
            {
                if (src is System.Windows.Controls.Primitives.ButtonBase || src is TextBox ||
                    src is CheckBox || src is ComboBox)
                    return;
                src = VisualTreeHelper.GetParent(src);
            }
            try { DragMove(); } catch (InvalidOperationException) { }
        }

        /// <summary>自绘关闭 / Esc 的统一出口：卸载中忽略，其余等同系统 ×（默认结果即用户取消）。</summary>
        private void RequestClose()
        {
            if (_running) return;
            Close();
        }

        private static Button MakeButton(string text, RoutedEventHandler click)
        {
            Button b = new Button
            {
                Content = text,
                Width = 96,
                Height = 34,
                Margin = new Thickness(6, 0, 0, 0)
            };
            b.Click += click;
            return b;
        }

        /// <summary>页面来源：清单自定义页优先；无自定义页时回退内置默认页（"默认写死"那一套）。</summary>
        private static List<PageModel> LoadPages(UninstallManifest manifest)
        {
            List<PageModel> parsed = ParsePages(manifest.PagesJson);
            if (parsed != null && parsed.Count > 0) return parsed;
            return DefaultUninstallPages.Create(manifest.AppName, manifest.AppVersion, manifest.KeepDataText);
        }

        /// <summary>解析 {"pages":[...]}；任何格式错误都安全回退内置默认页，绝不让卸载器崩在解析上。</summary>
        internal static List<PageModel> ParsePages(string json)
        {
            List<PageModel> result = new List<PageModel>();
            if (string.IsNullOrWhiteSpace(json)) return result;
            try
            {
                JsonValue root = JsonParser.Parse(json);
                JsonValue arr = root == null ? null : root.Get("pages");
                if (arr == null || arr.Kind != JsonValue.JsonKind.Array) return result;
                foreach (JsonValue p in arr.ArrayValue)
                    result.Add(PageModelSerializer.Deserialize(JsonWriter.ToJson(p)));
            }
            catch
            {
                return new List<PageModel>();
            }
            return result;
        }

        private void RenderPage()
        {
            if (_index < 0 || _index >= _pages.Count) return;
            PageModel page = _pages[_index];
            _title.Text = page.Title;
            // suppressNavButtons=true：页内按钮由宿主统一导航条承担，避免自定义页漏放按钮就走不下去。
            Viewbox vb = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both };
            ScBuilder builder = new ScBuilder(_ctx, _theme, true, false);
            // U11：与安装向导同一 ScBuilder，组件生命周期事件接到卸载态派发器。
            builder.LifecycleEventHook = _events.DispatchElementEvent;
            Canvas pageRoot = builder.Build(page);
            _events.CurrentPage = page;
            _events.IndexElements(pageRoot);
            vb.Child = pageRoot;
            _pageHost.Content = vb;
            _back.IsEnabled = _index > 0;
            _next.Content = _index == _pages.Count - 1 ? "卸载" : "下一步";
            _cancel.IsEnabled = true;
            _status.Text = string.Empty;
        }

        private void Next()
        {
            if (_running || _done) return;
            if (_index < _pages.Count - 1)
            {
                _events.DispatchPageEvent(ComponentLifecycle.PageLeft, _pages[_index]);
                _index++;
                RenderPage();
                _events.DispatchPageEvent(ComponentLifecycle.PageEntered, _pages[_index]);
                return;
            }
            StartUninstall();
        }

        private void Back()
        {
            if (_running || _done || _index <= 0) return;
            _events.DispatchPageEvent(ComponentLifecycle.PageLeft, _pages[_index]);
            _index--;
            RenderPage();
            _events.DispatchPageEvent(ComponentLifecycle.PageEntered, _pages[_index]);
        }

        private void Cancel()
        {
            if (_running || _done) return;
            _result = ExitCodes.UserCancelled;
            Close();
        }

        private void OnNext(object sender, RoutedEventArgs e) { Next(); }
        private void OnBack(object sender, RoutedEventArgs e) { Back(); }
        private void OnCancel(object sender, RoutedEventArgs e) { Cancel(); }

        private void StartUninstall()
        {
            _running = true;
            _back.IsEnabled = false;
            _next.IsEnabled = false;
            _cancel.IsEnabled = false;
            _pageHost.Content = null;
            _title.Text = "正在卸载…";
            _status.Text = "正在按逆序撤销安装动作，请勿关闭窗口。";
            _progress.Visibility = Visibility.Visible;
            _progress.IsIndeterminate = true;

            // 用户在选项页取消"保留用户数据"时，清空排除清单（真正删掉所有安装文件）。
            bool keepData = ReadKeepData();
            UninstallManifest work = _manifest;
            if (!keepData && _manifest.Exclude != null && _manifest.Exclude.Count > 0)
            {
                work = new UninstallManifest();
                work.AppName = _manifest.AppName;
                work.AppVersion = _manifest.AppVersion;
                work.InstallDir = _manifest.InstallDir;
                work.Steps = _manifest.Steps;
                work.BeforeHooks = _manifest.BeforeHooks;
                work.AfterHooks = _manifest.AfterHooks;
                // Exclude 刻意留空
            }

            BackgroundWorker worker = new BackgroundWorker();
            worker.DoWork += delegate(object s, DoWorkEventArgs args)
            {
                TransactionRunner runner = new TransactionRunner();
                ExecutorRegistry.RegisterAll(runner);
                // L3：向导路径同样触发卸载期 Lua 钩子（与 Program.RunClassic 同构，fail-soft）。
                InstallContext uninstallCtx = new InstallContext();
                UninstallLua lua = UninstallLua.Load(_manifest.InstallDir, uninstallCtx,
                    delegate(string m) { AppendLog(m + Environment.NewLine); });
                args.Result = new UninstallRunner(runner).Run(work, uninstallCtx,
                    lua == null ? (Action<string>)null : lua.Fire,
                    lua == null ? (Action<string>)null : lua.Fire);
            };
            worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs args)
            {
                _running = false;
                _progress.IsIndeterminate = false;
                if (args.Error != null)
                {
                    ShowOutcome(false, "卸载异常：" + args.Error.Message, 1603);
                    return;
                }
                UninstallOutcome outcome = args.Result as UninstallOutcome;
                if (outcome == null)
                {
                    ShowOutcome(false, "卸载未返回结果", 1603);
                    return;
                }
                StringBuilder log = new StringBuilder();
                foreach (string line in outcome.Log) log.AppendLine(line);
                log.AppendLine("卸载结果：" + (outcome.Success ? "成功" : "存在失败") + "（" + outcome.StepCount + " 步）");
                AppendLog(log.ToString());
                ShowOutcome(outcome.Success,
                    outcome.Success ? "已卸载 " + _manifest.AppName + " " + _manifest.AppVersion + "。"
                                    : "卸载部分失败：" + outcome.Error,
                    outcome.Success ? 0 : 1603);
            };
            worker.RunWorkerAsync();
        }

        private bool ReadKeepData()
        {
            object v = _ctx.GetVariable("keepData");
            if (v is bool) return (bool)v;
            string s = Convert.ToString(v);
            return string.IsNullOrEmpty(s) || string.Equals(s, "true", StringComparison.OrdinalIgnoreCase) || s == "1";
        }

        private void ShowOutcome(bool ok, string message, int code)
        {
            _done = true;
            _result = code;
            _title.Text = ok ? "卸载完成" : "卸载未完全成功";
            _status.Text = message + Environment.NewLine + "日志：" + _logPath;
            // 进度条语义＝"卸载流程已走完"，成功/失败都应满格。
            // 曾写死 Value=1，而 ProgressBar 默认 Maximum=100 → 完成页只显示 1%，看起来像卡住。
            _progress.Value = _progress.Maximum;
            _next.Content = "关闭";
            _next.IsEnabled = true;
            _next.Click -= OnNext;
            _next.Click += delegate(object s, RoutedEventArgs e) { Close(); };
            _back.IsEnabled = false;
            _cancel.IsEnabled = false;
        }

        private void AppendLog(string text)
        {
            try
            {
                if (!string.IsNullOrEmpty(_logPath))
                    File.AppendAllText(_logPath, text, new UTF8Encoding(false));
            }
            catch { }
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (_running) e.Cancel = true; // 卸载中禁止关窗（与安装器一致）
        }
    }
}
