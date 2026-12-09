using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using SetupCraft.Core.Model;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.Studio.Canvas;
using SetupCraft.Studio.Panels;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Templates;
using SetupCraft.Studio.Ui;
using SetupCraft.Studio.Wizard;

namespace SetupCraft.Studio.Shell
{
    /// <summary>
    /// Studio 主窗口（docs/05 §4.3 四面板布局，重构版）。
    /// 顶=品牌栏/菜单/工具栏；左=页面树+动作树；中=画布工具条+画布；右=控件箱+属性；
    /// 底=输出。所有面板共用 StudioUi 视觉语言，分区清晰、留白充足、文字不截断。
    /// 画布仍由 Sc.Builder 渲染（与 Launcher 同一 DLL），WYSIWYG 是构造性保证。
    /// </summary>
    public sealed class MainWindow : Window
    {
        private readonly StudioViewModel _vm;
        private readonly StudioCanvas _canvas;
        private SetupCraft.Studio.Panels.PayloadPanel _payloadPanel;
        private TextBox _output;
        private MenuItem _undoItem, _redoItem;
        private TextBlock _statusLeft, _statusRight;
        private TextBlock _canvasTitle;
        private TextBlock _zoomText;
        private Window _previewWindow;
        private EventHandler _previewCancelHandler;
        private readonly List<PageElement> _clipboard = new List<PageElement>();
        // 制包流程流畅度：记住上次输出目录、产物路径与构建按钮（后台构建/常驻打开产物入口）。
        private static string _lastBuildDir;
        private static string _lastArtifactPath;
        private Button _buildButton;
        // U17：出包类型由用户显式选择，不再"依赖缺失就静默只出 pkg"。
        private ComboBox _artifactKindCombo;

        /// <summary>U17：产物类型下拉，供测试与宿主定位。</summary>
        public ComboBox ArtifactKindCombo { get { return _artifactKindCombo; } }

        /// <summary>U17：当前选择的产物类型（索引映射为枚举，默认可运行 exe）。</summary>
        public StudioBuildService.BuildArtifactKind SelectedArtifactKind
        {
            get
            {
                int i = _artifactKindCombo == null ? 0 : _artifactKindCombo.SelectedIndex;
                if (i == 1) return StudioBuildService.BuildArtifactKind.DataPkg;
                if (i == 2) return StudioBuildService.BuildArtifactKind.RunnableExeWithMsi;
                return StudioBuildService.BuildArtifactKind.RunnableExe;
            }
        }

        public MainWindow()
        {
            _vm = new StudioViewModel();
            Title = "SetupCraft Studio — 安装包设计器";
            Width = 1360;
            Height = 820;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowState = WindowState.Maximized; // 默认最大化：充分利用屏幕，避免面板拥挤
            Background = StudioUi.B(StudioUi.Shell);
            // 去系统标题栏：自绘最小化/最大化/关闭按钮进品牌栏（见 BuildBrandBar）。
            // WindowChrome 只保留边框 resize，CaptionHeight=0 让系统标题栏完全不占用。
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            try
            {
                WindowChrome.SetWindowChrome(this, new WindowChrome
                {
                    CaptionHeight = 0,
                    ResizeBorderThickness = new Thickness(5),
                    CornerRadius = new CornerRadius(0),
                    GlassFrameThickness = new Thickness(0),
                    UseAeroCaptionButtons = false
                });
            }
            catch { /* headless 无原生窗口句柄时忽略，自绘按钮仍可用 */ }
            SourceInitialized += delegate(object s, EventArgs e)
            {
                // 无边框窗口最大化默认铺满屏幕（含任务栏），底部会被盖住。
                // hook WM_GETMINMAXINFO，把最大位置/尺寸限制在工作区（排除任务栏）。
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(this).Handle;
                    HwndSource src = HwndSource.FromHwnd(hwnd);
                    if (src != null) src.AddHook(MaximizeWorkAreaHook);
                }
                catch { }
            };

            _canvas = new StudioCanvas(_vm.Undo, _vm);
            _canvas.ZoomChanged += delegate(object s, EventArgs e) { RefreshZoomText(); };
            PropertyPanel props = new PropertyPanel(_vm, _canvas);
            props.ThemeChanged += delegate(object s, EventArgs e) { ApplyTheme(); };

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 品牌栏
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 菜单
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 工具栏
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 顶部 Tab + 主工作区：常规/多语言/Lua/打包文件（占满剩余高度）
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(150) }); // 输出
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 状态栏

            root.Children.Add(BuildBrandBar());
            root.Children.Add(BuildMenu());
            root.Children.Add(BuildToolbar());
            root.Children.Add(BuildTopTabs(props));
            root.Children.Add(BuildOutput());
            root.Children.Add(BuildStatusBar());

            Content = root;

            // 全局快捷键（PreviewKeyDown 先于控件处理；TextBox 内保留文本编辑语义）
            PreviewKeyDown += OnPreviewKeyDown;

            // 模型变动（工具箱添加/属性编辑/命令）统一重绘画布，避免"添加了却看不到"的断链。
            // 用 RequestRender（尾随合并）而非同步 Render：属性面板每敲一个字都会触发 ProjectChanged，
            // 同步全量 Children.Clear() 重建会打断输入焦点/选中手感；合并成一帧一次重绘。
            _vm.ProjectChanged += delegate(object s, EventArgs e)
            {
                _canvas.RequestRender();
                if (_payloadPanel != null) _payloadPanel.Refresh();
                RefreshUndoState();
                RefreshStatus();
            };
            _vm.CurrentPageChanged += delegate(object s, EventArgs e) { _canvas.SetPage(_vm.CurrentPage); RefreshCanvasTitle(); RefreshStatus(); };

            OpenProject(BuiltinTemplates.Create("standard"), null);
            Log("已载入默认工程（标准向导模板）。可从左侧选页、在画布拖拽编辑，然后点“构建出包”。");
            RefreshUndoState();
            RefreshStatus();
        }

        private Border BuildBrandBar()
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // 自绘窗口按钮
            StackPanel brand = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 0, 0)
            };
            TextBlock mark = new TextBlock
            {
                Text = "◈",
                FontSize = 20,
                Foreground = StudioUi.B(StudioUi.Brand),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            TextBlock name = new TextBlock
            {
                Text = "SetupCraft",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = StudioUi.B(StudioUi.Ink),
                VerticalAlignment = VerticalAlignment.Center
            };
            brand.Children.Add(mark);
            brand.Children.Add(name);
            Grid.SetColumn(brand, 0);
            g.Children.Add(brand);
            TextBlock tag = new TextBlock
            {
                Text = "  可视化安装包设计器    ·    显示与安装分离",
                FontSize = 12,
                Foreground = StudioUi.B(StudioUi.Muted),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            Grid.SetColumn(tag, 1);
            g.Children.Add(tag);

            // 自绘窗口按钮（系统标题栏已去掉）：最小化 / 最大化·还原 / 关闭，靠右排列。
            StackPanel winBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            winBtns.Children.Add(ChromeButton("─", delegate { WindowState = WindowState.Minimized; }, "最小化"));
            _maximizeButton = ChromeButton("□", delegate { ToggleMaximize(); }, "最大化/还原");
            winBtns.Children.Add(_maximizeButton);
            winBtns.Children.Add(ChromeButton("✕", delegate { Close(); }, "关闭", true));
            Grid.SetColumn(winBtns, 2);
            g.Children.Add(winBtns);

            Border bar = new Border
            {
                Background = Brushes.White,
                BorderBrush = StudioUi.B(StudioUi.Line),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = g
            };
            // 品牌栏可拖动窗口（系统标题栏去掉后必须自实现）；点击按钮时不触发拖动。
            bar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.OriginalSource is Button) return;
                try { DragMove(); } catch { }
            };
            bar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.OriginalSource is Button) return;
                if (e.ClickCount == 2) ToggleMaximize();
            };
            return bar;
        }

        private Button _maximizeButton;

        private static Button ChromeButton(string glyph, Action action, string tip, bool isClose = false)
        {
            Button b = new Button
            {
                Content = glyph,
                Width = 42,
                Height = 40,
                FontSize = 14,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Foreground = isClose ? StudioUi.B(Color.FromRgb(0xC0, 0x39, 0x2B)) : StudioUi.B(StudioUi.Muted),
                Cursor = Cursors.Hand,
                ToolTip = tip
            };
            b.Click += delegate(object s, RoutedEventArgs e) { action(); };
            return b;
        }

        private void ToggleMaximize()
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            if (_maximizeButton != null) _maximizeButton.Content = WindowState == WindowState.Maximized ? "❐" : "□";
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }

        private IntPtr MaximizeWorkAreaHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != 0x0024) return IntPtr.Zero; // WM_GETMINMAXINFO
            try
            {
                MINMAXINFO info = (MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(MINMAXINFO));
                // DIP → 物理像素（最大化坐标是物理像素），避免高 DPI 下仍盖住任务栏。
                PresentationSource source = PresentationSource.FromVisual(this);
                double sx = source != null ? source.CompositionTarget.TransformToDevice.M11 : 1.0;
                double sy = source != null ? source.CompositionTarget.TransformToDevice.M22 : 1.0;
                Rect work = SystemParameters.WorkArea; // DIP，已排除任务栏
                info.ptMaxPosition.X = (int)(work.X * sx);
                info.ptMaxPosition.Y = (int)(work.Y * sy);
                info.ptMaxSize.X = (int)(work.Width * sx);
                info.ptMaxSize.Y = (int)(work.Height * sy);
                Marshal.StructureToPtr(info, lParam, false);
                handled = true;
            }
            catch { }
            return IntPtr.Zero;
        }

        private Menu BuildMenu()
        {
            Menu menu = new Menu { Background = Brushes.White, BorderBrush = StudioUi.B(StudioUi.Line), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(4, 2, 4, 2) };
            MenuItem file = new MenuItem { Header = "项目" };
            AddMenu(file, "新建（5 步向导）", NewProject);
            AddMenu(file, "打开…", OpenProjectDialog);
            AddMenu(file, "保存", SaveProject);
            menu.Items.Add(file);
            MenuItem build = new MenuItem { Header = "构建" };
            AddMenu(build, "校验工程 (F7)", ValidateProject);
            AddMenu(build, "构建出包…", BuildProject);
            AddMenu(build, "预览当前页", PreviewCurrentPage);
            menu.Items.Add(build);
            MenuItem edit = new MenuItem { Header = "编辑" };
            _undoItem = AddMenu(edit, "撤销 (Ctrl+Z)", UndoAction);
            _redoItem = AddMenu(edit, "重做 (Ctrl+Y)", RedoAction);
            AddMenu(edit, "复制 (Ctrl+D)", delegate { int n = _canvas.DuplicateSelection(); if (n > 0) Log("已复制 " + n + " 个元素"); });
            AddMenu(edit, "删除 (Delete)", delegate { int n = _canvas.DeleteSelection(); if (n > 0) { Log("已删除 " + n + " 个元素"); RefreshStatus(); } });
            AddMenu(edit, "全选 (Ctrl+A)", delegate { _canvas.SelectAll(); });
            menu.Items.Add(edit);
            Grid.SetRow(menu, 1);
            return menu;
        }

        private static MenuItem AddMenu(MenuItem parent, string header, Action action)
        {
            MenuItem m = new MenuItem { Header = header };
            m.Click += delegate(object s, RoutedEventArgs e) { action(); };
            parent.Items.Add(m);
            return m;
        }

        private static Border ToolSep()
        {
            return new Border
            {
                Width = 1,
                Height = 20,
                Background = StudioUi.B(StudioUi.Line),
                Margin = new Thickness(6, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private Border BuildToolbar()
        {
            Grid bar = new Grid { Margin = new Thickness(12, 8, 12, 8) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // 常规操作组
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // 弹性空白
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // 核心动作

            StackPanel ops = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            // 文件操作组（图标 + 文字，提升可辨识度）
            ops.Children.Add(StudioUi.GhostButton("＋ 新建", delegate(object s, RoutedEventArgs e) { NewProject(); }, 68));
            ops.Children.Add(StudioUi.GhostButton("◱ 打开", delegate(object s, RoutedEventArgs e) { OpenProjectDialog(); }, 66));
            ops.Children.Add(StudioUi.GhostButton("▣ 保存", delegate(object s, RoutedEventArgs e) { SaveProject(); }, 66));
            ops.Children.Add(ToolSep());
            // 编辑操作组
            ops.Children.Add(StudioUi.GhostButton("↶ 撤销", delegate(object s, RoutedEventArgs e) { UndoAction(); }, 64));
            ops.Children.Add(StudioUi.GhostButton("↷ 重做", delegate(object s, RoutedEventArgs e) { RedoAction(); }, 64));
            ops.Children.Add(ToolSep());
            // 画布编辑组
            ops.Children.Add(StudioUi.GhostButton("⧉ 复制", delegate(object s, RoutedEventArgs e) { int n = _canvas.DuplicateSelection(); if (n > 0) Log("已复制 " + n + " 个元素"); }, 64));
            ops.Children.Add(StudioUi.GhostButton("✕ 删除", delegate(object s, RoutedEventArgs e) { int n = _canvas.DeleteSelection(); if (n > 0) { Log("已删除 " + n + " 个元素"); RefreshStatus(); } }, 64));
            ops.Children.Add(ToolSep());
            // 画布缩放：滚轮也能缩放；"适应"回到按窗口自动适配
            ops.Children.Add(StudioUi.GhostButton("−", delegate(object s, RoutedEventArgs e) { _canvas.ZoomOut(); }, 32));
            _zoomText = new TextBlock
            {
                Text = "100%", Width = 50, FontSize = 12, Foreground = StudioUi.B(StudioUi.Ink),
                VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center
            };
            ops.Children.Add(_zoomText);
            ops.Children.Add(StudioUi.GhostButton("＋", delegate(object s, RoutedEventArgs e) { _canvas.ZoomIn(); }, 32));
            ops.Children.Add(StudioUi.GhostButton("适应", delegate(object s, RoutedEventArgs e) { _canvas.ZoomFit(); }, 52));
            ops.Children.Add(ToolSep());
            ops.Children.Add(StudioUi.GhostButton("✓ 校验", delegate(object s, RoutedEventArgs e) { ValidateProject(); }, 62));
            // 预览（常规组末尾，与核心动作之间有弹性空白）
            ops.Children.Add(StudioUi.GhostButton("▷ 预览", delegate(object s, RoutedEventArgs e) { PreviewCurrentPage(); }, 64));
            Grid.SetColumn(ops, 0);
            bar.Children.Add(ops);

            // 核心动作：纯蓝实心、最右 —— 与次要按钮同尺寸，靠配色而非大小建立层级
            StackPanel primary = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            // U17：包类型显式可选（exe / pkg / exe+MSI），不再由"依赖是否找到"偷偷决定。
            _artifactKindCombo = new ComboBox
            {
                Width = 200, FontSize = 12, Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "选择本次构建产物类型；setup.pkg 只是中间数据容器，不能双击安装。"
            };
            _artifactKindCombo.Items.Add(StudioBuildService.ArtifactLabel(StudioBuildService.BuildArtifactKind.RunnableExe));
            _artifactKindCombo.Items.Add(StudioBuildService.ArtifactLabel(StudioBuildService.BuildArtifactKind.DataPkg));
            _artifactKindCombo.Items.Add(StudioBuildService.ArtifactLabel(StudioBuildService.BuildArtifactKind.RunnableExeWithMsi));
            _artifactKindCombo.SelectedIndex = 0;
            primary.Children.Add(_artifactKindCombo);
            _buildButton = StudioUi.PrimaryButton("⬡ 构建出包", delegate(object s, RoutedEventArgs e) { BuildProject(); });
            primary.Children.Add(_buildButton);
            // 产物常驻入口：构建成功后点这里直接打开安装包（替代一次性弹窗）。
            primary.Children.Add(StudioUi.GhostButton("▤ 打开产物", delegate(object s, RoutedEventArgs e) { OpenArtifact(); }, 92));
            primary.Children.Add(StudioUi.GhostButton("📁 目录", delegate(object s, RoutedEventArgs e) { OpenArtifactDir(); }, 62));
            Grid.SetColumn(primary, 2);
            bar.Children.Add(primary);

            Border tb = new Border { Background = Brushes.White, BorderBrush = StudioUi.B(StudioUi.Line), BorderThickness = new Thickness(0, 0, 0, 1), Child = bar };
            Grid.SetRow(tb, 2);
            return tb;
        }

        /// <summary>
        /// 左侧配置区：四个功能平铺改为 Tab，解决"超市货架"式拥挤。
        /// 每个 TabItem 内容是一个独立面板（自身含标题条），Tab 头负担导航、面板专注内容。
        /// </summary>
        private TabControl BuildLeftTabs()
        {
            // 8 个 Tab 顶部横排在 286px 栏宽里必然显示不全；改左侧竖排导航（76px），全部可见。
            TabControl tabs = new TabControl
            {
                Margin = new Thickness(0),
                Style = StudioUi.ModernVerticalTabControlStyle(76)
            };

            PageTreePanel tree = new PageTreePanel(_vm);
            tree.PageSelectionRequested += delegate(object s, EventArgs e) { _canvas.SetPage(_vm.CurrentPage); };
            AddLeftTab(tabs, "页面流", tree);
            AddLeftTab(tabs, "安装动作", new ActionPanel(_vm));
            AddLeftTab(tabs, "组件", new FeaturePanel(_vm));
            // 打包文件 / Lua 脚本 / 多语言 / 工程设置已拆到顶部 Tab，左侧只留设计期配置。
            AddLeftTab(tabs, "生命周期", new HookPanel(_vm));
            AddLeftTab(tabs, "页面钩子", new PageHookPanel(_vm));
            return tabs;
        }

        private static void AddLeftTab(TabControl tabs, string header, object content)
        {
            TabItem item = new TabItem { Header = header, Content = content };
            item.Padding = new Thickness(2, 0, 2, 0);
            tabs.Items.Add(item);
        }

        /// <summary>
        /// 顶部 Tab（用户 2026-11-19 要求）：常规 / 多语言 / Lua 脚本 / 打包文件。
        /// 顶部 Tab 切换的是主工作区（原"左侧 Tab + 画布 + 属性"那一栏）：
        /// 常规=完整设计器；其余三项=各自独立面板（多语言自带左侧语种栏、Lua 三栏、打包文件）。
        /// </summary>
        private Border BuildTopTabs(PropertyPanel props)
        {
            TabControl tabs = new TabControl
            {
                Margin = new Thickness(0),
                Background = Brushes.White,
                Style = StudioUi.ModernTopTabControlStyle()
            };

            TabItem general = new TabItem { Header = "常规", Content = BuildBody(props) };
            tabs.Items.Add(general);
            tabs.Items.Add(new TabItem { Header = "多语言", Content = new I18nPanel(_vm) });
            tabs.Items.Add(new TabItem { Header = "资源库", Content = new ResourcePanel(_vm) });
            tabs.Items.Add(new TabItem { Header = "Lua 脚本", Content = new ScriptPanel(_vm) });
            tabs.Items.Add(new TabItem { Header = "打包文件", Content = _payloadPanel = new PayloadPanel(_vm) });
            tabs.Items.Add(new TabItem { Header = "工程变量", Content = new VariablesPanel(_vm) });
            tabs.Items.Add(new TabItem { Header = "外部依赖", Content = new PrerequisitesPanel(_vm) });
            tabs.Items.Add(new TabItem { Header = "工程设置", Content = new ProjectSettingsPanel(_vm) });

            Border bar = new Border
            {
                Background = Brushes.White,
                BorderBrush = StudioUi.B(StudioUi.Line),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = tabs
            };
            Grid.SetRow(bar, 3);
            return bar;
        }

        private Grid BuildBody(PropertyPanel props)
        {
            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(286) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) }); // 分隔条
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) }); // 分隔条
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(306) });

            // 左：四个配置区改为 Tab（页面流 / 安装动作 / 组件 / 生命周期），解决"信息大杂烩"
            TabControl left = BuildLeftTabs();
            Grid.SetColumn(left, 0);
            body.Children.Add(left);

            // 分隔条 1（可拖动调左右栏宽）
            GridSplitter split1 = new GridSplitter
            {
                Width = 6,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = StudioUi.B(StudioUi.Line),
                ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                Cursor = System.Windows.Input.Cursors.SizeWE
            };
            Grid.SetColumn(split1, 1);
            body.Children.Add(split1);

            // 中：画布工具条 + 画布（深色工作区衬托白色设计稿）
            Grid center = new Grid();
            center.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _canvasTitle = new TextBlock
            {
                Text = "画布",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = StudioUi.B(StudioUi.Ink),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 8, 10, 8)
            };
            Grid.SetRow(_canvasTitle, 0);
            center.Children.Add(_canvasTitle);
            Border canvasArea = new Border
            {
                Background = StudioUi.B(StudioUi.Shell),
                BorderBrush = StudioUi.B(StudioUi.Line),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(10, 0, 10, 10),
                AllowDrop = true
            };
            canvasArea.DragOver += delegate(object s, DragEventArgs e)
            {
                bool ok = e.Data.GetDataPresent(ToolboxPanel.StudioDragFormat) ||
                          e.Data.GetDataPresent(DataFormats.StringFormat);
                e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            canvasArea.Drop += delegate(object s, DragEventArgs e)
            {
                string type = e.Data.GetData(ToolboxPanel.StudioDragFormat) as string;
                if (string.IsNullOrEmpty(type)) type = e.Data.GetData(DataFormats.StringFormat) as string;
                if (!string.IsNullOrEmpty(type) && SetupCraft.Core.Model.ElementTypes.IsAllowed(type))
                {
                    // 落点必须是画布局部坐标：此前传 e.GetPosition(this)（主窗坐标），
                    // 被左栏/工具栏偏移数百 DIP，控件落到设计页外，表现为"拖不上去"。
                    _canvas.AddElementAt(type, e.GetPosition(_canvas));
                    Log("已拖入控件：" + ToolboxPanel.DisplayNameFor(type));
                    RefreshStatus();
                }
                e.Handled = true;
            };
            // U27-6：画布右键菜单——先在右键位置命中并选中元素，再弹出上下文菜单。
            canvasArea.ContextMenu = BuildCanvasContextMenu();
            canvasArea.PreviewMouseRightButtonDown += delegate(object s, System.Windows.Input.MouseButtonEventArgs e)
            {
                _canvas.SelectElementAt(e.GetPosition(_canvas));
                // 让 ContextMenu 在松开处弹出；这里不设 Handled，保留 WPF 默认为该元素打开菜单。
            };
            canvasArea.Child = _canvas;
            Grid.SetRow(canvasArea, 1);
            center.Children.Add(canvasArea);
            Grid.SetColumn(center, 2);
            body.Children.Add(center);

            // 分隔条 2（可拖动调右栏宽）
            GridSplitter split2 = new GridSplitter
            {
                Width = 6,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = StudioUi.B(StudioUi.Line),
                ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                Cursor = System.Windows.Input.Cursors.SizeWE
            };
            Grid.SetColumn(split2, 3);
            body.Children.Add(split2);

            // 右：单 Tab 面板（控件箱 / 元素大纲 / 属性编辑 / 主题），不再垂直堆叠挤占画布高度
            Grid right = new Grid();
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            right.Children.Add(props);
            Grid.SetColumn(right, 4);
            body.Children.Add(right);

            return body;
        }

        /// <summary>U27-6：画布右键菜单，复用编辑/对齐/层级/撤销入口（统一由 _canvas 作用于当前选中）。</summary>
        private ContextMenu BuildCanvasContextMenu()
        {
            ContextMenu menu = new ContextMenu();

            System.Windows.Controls.MenuItem undo = CtxItem("撤销 (Ctrl+Z)", delegate { UndoAction(); });
            System.Windows.Controls.MenuItem redo = CtxItem("重做 (Ctrl+Y)", delegate { RedoAction(); });
            menu.Items.Add(undo);
            menu.Items.Add(redo);
            menu.Items.Add(new Separator());

            menu.Items.Add(CtxItem("复制 (Ctrl+D)", delegate { int n = _canvas.DuplicateSelection(); if (n > 0) Log("已复制 " + n + " 个元素"); }));
            menu.Items.Add(CtxItem("粘贴 (Ctrl+V)", delegate { PasteClipboard(); }));
            menu.Items.Add(CtxItem("删除 (Delete)", delegate { int n = _canvas.DeleteSelection(); if (n > 0) { Log("已删除 " + n + " 个元素"); RefreshStatus(); } }));
            menu.Items.Add(CtxItem("全选 (Ctrl+A)", delegate { _canvas.SelectAll(); }));
            menu.Items.Add(new Separator());

            System.Windows.Controls.MenuItem align = new System.Windows.Controls.MenuItem { Header = "对齐" };
            align.Items.Add(CtxItem("左对齐", delegate { _canvas.Align(StudioCanvas.AlignMode.Left); }));
            align.Items.Add(CtxItem("水平居中", delegate { _canvas.Align(StudioCanvas.AlignMode.CenterH); }));
            align.Items.Add(CtxItem("右对齐", delegate { _canvas.Align(StudioCanvas.AlignMode.Right); }));
            align.Items.Add(CtxItem("顶对齐", delegate { _canvas.Align(StudioCanvas.AlignMode.Top); }));
            align.Items.Add(CtxItem("垂直居中", delegate { _canvas.Align(StudioCanvas.AlignMode.CenterV); }));
            align.Items.Add(CtxItem("底对齐", delegate { _canvas.Align(StudioCanvas.AlignMode.Bottom); }));
            menu.Items.Add(align);

            System.Windows.Controls.MenuItem zorder = new System.Windows.Controls.MenuItem { Header = "层级" };
            zorder.Items.Add(CtxItem("置于顶层", delegate { ChangeZOrderOfSelection(SetupCraft.Studio.Commands.ElementZOrderAction.BringToFront); }));
            zorder.Items.Add(CtxItem("上移一层", delegate { ChangeZOrderOfSelection(SetupCraft.Studio.Commands.ElementZOrderAction.BringForward); }));
            zorder.Items.Add(CtxItem("下移一层", delegate { ChangeZOrderOfSelection(SetupCraft.Studio.Commands.ElementZOrderAction.SendBackward); }));
            zorder.Items.Add(CtxItem("置于底层", delegate { ChangeZOrderOfSelection(SetupCraft.Studio.Commands.ElementZOrderAction.SendToBack); }));
            menu.Items.Add(zorder);
            menu.Items.Add(new Separator());
            menu.Items.Add(CtxItem("补齐导航按钮（可编辑）", delegate
            {
                int n = _canvas.EnsureNavigationButtons();
                Log(n > 0 ? "已添加「上一步 / 下一步」按钮，可在属性面板调整样式与位置。"
                          : "本页已有导航按钮，无需补齐。");
            }));
            return menu;
        }

        private static System.Windows.Controls.MenuItem CtxItem(string header, Action action)
        {
            System.Windows.Controls.MenuItem item = new System.Windows.Controls.MenuItem { Header = header };
            item.Click += delegate(object s, RoutedEventArgs e) { action(); };
            return item;
        }

        private void ChangeZOrderOfSelection(SetupCraft.Studio.Commands.ElementZOrderAction action)
        {
            PageElement sel = _canvas.SelectedElement;
            if (sel != null) _canvas.ChangeZOrder(sel.Id, action);
        }

        private Border BuildOutput()
        {
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock t = new TextBlock { Text = "输出", FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = StudioUi.B(StudioUi.Ink), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(t, 0);
            head.Children.Add(t);
            TextBlock hint = new TextBlock { Text = "构建与操作日志", FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            Grid.SetColumn(hint, 1);
            head.Children.Add(hint);
            Button clear = StudioUi.SmallButton("清空", delegate(object s, RoutedEventArgs e) { _output.Clear(); }, 44);
            Grid.SetColumn(clear, 2);
            head.Children.Add(clear);
            Grid.SetRow(head, 0);
            g.Children.Add(head);

            _output = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Foreground = StudioUi.B(StudioUi.Ink),
                Background = Brushes.White,
                BorderBrush = StudioUi.B(StudioUi.Line),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 6, 0, 0)
            };
            Grid.SetRow(_output, 1);
            g.Children.Add(_output);

            Border b = new Border
            {
                Background = Brushes.White,
                BorderBrush = StudioUi.B(StudioUi.Line),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(10, 8, 10, 8)
            };
            b.Child = g;
            Grid.SetRow(b, 4);
            return b;
        }

        private Border BuildStatusBar()
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _statusLeft = new TextBlock { FontSize = 11, Foreground = StudioUi.B(StudioUi.Muted), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(_statusLeft, 0);
            g.Children.Add(_statusLeft);
            _statusRight = new TextBlock { FontSize = 11, Foreground = StudioUi.B(StudioUi.Muted), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(_statusRight, 1);
            g.Children.Add(_statusRight);
            Border sb = new Border
            {
                Background = StudioUi.B(StudioUi.Shell),
                BorderBrush = StudioUi.B(StudioUi.Line),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(12, 6, 12, 6),
                Child = g
            };
            Grid.SetRow(sb, 5);
            return sb;
        }

        private void RefreshCanvasTitle()
        {
            if (_canvasTitle == null) return;
            _canvasTitle.Text = _vm.CurrentPage == null
                ? "画布"
                : "画布  /  " + _vm.CurrentPage.Title + "    (" + _vm.CurrentPage.DesignWidth + " × " + _vm.CurrentPage.DesignHeight + ")";
        }

        private void RefreshStatus()
        {
            if (_statusLeft == null || _vm.Project == null) return;
            _statusLeft.Text = "工程：" + _vm.Project.AppName + "    ·    页面 " + _vm.Project.Pages.Count + "    ·    安装动作 " + _vm.Project.Actions.Count;
            _statusRight.Text = "主题：" + _vm.Project.ThemeName + "    ·    撤销 " + _vm.Undo.UndoCount;
        }

        private void RefreshZoomText()
        {
            if (_zoomText != null) _zoomText.Text = Math.Round(_canvas.Zoom * 100) + "%";
        }

        private void ApplyTheme()
        {
            if (_vm.Project == null) return;
            _canvas.SetTheme(BuiltInThemes.ByName(_vm.Project.ThemeName));
            Log("主题切换为：" + _vm.Project.ThemeName);
        }

        private void NewProject()
        {
            NewProjectWizard wiz = new NewProjectWizard { Owner = this };
            if (wiz.ShowDialog() == true && wiz.Result != null)
            {
                OpenProject(wiz.Result, null);
                Log("已用向导创建新工程：" + wiz.Result.AppName);
            }
        }

        private void OpenProjectDialog()
        {
            Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
            dlg.Filter = "SetupCraft 工程 (*.json)|*.json";
            if (dlg.ShowDialog() == true)
            {
                try { OpenProject(StudioBuildService.Load(dlg.FileName), dlg.FileName); Log("已打开：" + dlg.FileName); }
                catch (Exception ex) { Log("打开失败：" + ex.Message); }
            }
        }

        private void OpenProject(StudioProject p, string path)
        {
            _vm.LoadProject(p, path);
            _canvas.SetPage(_vm.CurrentPage);
            _canvas.SetTheme(BuiltInThemes.ByName(p.ThemeName));
        }

        private void SaveProject()
        {
            if (_vm.Project == null) return;
            string path = _vm.FilePath;
            if (string.IsNullOrEmpty(path))
            {
                Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog();
                dlg.Filter = "SetupCraft 工程 (*.json)|*.json";
                dlg.FileName = "setupcraft.json";
                if (dlg.ShowDialog() != true) return;
                path = dlg.FileName;
                _vm.FilePath = path;
            }
            StudioBuildService.Result r = StudioBuildService.Save(_vm.Project, path);
            Log(r.Message);
        }

        private void ValidateProject()
        {
            if (_vm.Project == null) return;
            List<ValidationIssue> issues = ProjectValidator.Validate(_vm.Project);
            foreach (ValidationIssue issue in issues) Log(issue.ToString());
            int errors = ProjectValidator.ErrorCount(issues);
            string head = errors == 0
                ? "校验通过：" + issues.Count + " 条诊断，0 个错误。"
                : "校验失败：" + errors + " 个错误 / " + (issues.Count - errors) + " 条警告。";
            for (int i = 0; i < Math.Min(8, issues.Count); i++) head += "\n• " + issues[i];
            if (issues.Count > 8) head += "\n… 其余 " + (issues.Count - 8) + " 条见输出面板";
            MessageBox.Show(head, "工程校验", MessageBoxButton.OK,
                errors == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }

        /// <summary>
        /// 构建出包（U17）：包类型由工具栏下拉显式选择；目录选择框提示与之一致。
        /// 可运行包缺 stub/runtime 时才降级为 setup.pkg，并在输出区强提示（不再静默）。
        /// </summary>
        private void BuildProject()
        {
            if (_vm.Project == null) return;
            if (_buildButton != null && !_buildButton.IsEnabled) return; // 防重复点击

            StudioBuildService.BuildArtifactKind kind = SelectedArtifactKind;
            System.Windows.Forms.FolderBrowserDialog folder = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = StudioBuildService.ArtifactFolderHint(kind),
                SelectedPath = !string.IsNullOrEmpty(_lastBuildDir) && Directory.Exists(_lastBuildDir)
                    ? _lastBuildDir : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            };
            if (folder.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            string dir = folder.SelectedPath;
            _lastBuildDir = dir;
            Log("产物类型：" + StudioBuildService.ArtifactLabel(kind));

            // 数据容器是显式选择，不找 stub/runtime；可运行包（含 MSI 外壳）才需要。
            bool needStub = kind != StudioBuildService.BuildArtifactKind.DataPkg;
            string stub = needStub ? StudioBuildService.ResolveDefaultStub() : null;
            string runtime = needStub ? StudioBuildService.ResolveDefaultRuntime() : null;
            bool missingStub = needStub && (string.IsNullOrEmpty(stub) || !File.Exists(stub));
            bool missingRuntime = needStub && (string.IsNullOrEmpty(runtime) || !Directory.Exists(runtime));
            if (missingStub || missingRuntime)
            {
                Log(StudioBuildService.DegradedBuildHint(missingStub, missingRuntime, AppDomain.CurrentDomain.BaseDirectory));
                Log("（正在继续构建，结果将是不可安装的 setup.pkg。）");
            }

            bool generateMsi = kind == StudioBuildService.BuildArtifactKind.RunnableExeWithMsi;
            SetBuilding(true);
            Log("开始构建出包 → " + dir);
            SetupCraft.Studio.Project.StudioProject project = _vm.Project; // 闭包捕获快照，避免构建中用户改工程
            System.Threading.Tasks.Task.Factory.StartNew(delegate
            {
                StudioBuildService.Result r = StudioBuildService.Build(project, dir, stub, runtime, generateMsi, null);
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    SetBuilding(false);
                    Log(r.Message);
                    foreach (string warning in r.Warnings) Log("构建警告：" + warning);
                    if (r.Ok)
                    {
                        string artifact = Path.Combine(dir, r.Runnable ? "setup.exe" : "setup.pkg");
                        _lastArtifactPath = File.Exists(artifact) ? artifact : null;
                        ShowArtifactActions(_lastArtifactPath, dir);
                        if (!r.Runnable && needStub)
                            Log("！产物是 setup.pkg（不能双击安装）。请按上面「怎么办」补齐组件后重新构建，别把它当安装包交付。");
                        if (generateMsi && File.Exists(Path.Combine(dir, "setup.msi")))
                            Log("企业外壳：" + Path.Combine(dir, "setup.msi"));
                    }
                    else Log("构建失败：" + r.Message);
                }));
            });
        }

        private void SetBuilding(bool busy)
        {
            if (_buildButton != null) _buildButton.IsEnabled = !busy;
            if (_statusRight != null) _statusRight.Text = busy ? "构建中…" : (_lastArtifactPath != null ? "产物：" + Path.GetFileName(_lastArtifactPath) : "就绪");
            Cursor = busy ? Cursors.Wait : Cursors.Arrow;
        }

        /// <summary>在输出区常驻"打开产物/打开目录"入口，替代一次性 MessageBox。</summary>
        private void ShowArtifactActions(string artifact, string dir)
        {
            Log("产物：" + (artifact ?? "（未找到）"));
            Log("可点击工具栏「打开产物」「目录」按钮访问。");
        }

        private void OpenArtifact()
        {
            if (string.IsNullOrEmpty(_lastArtifactPath) || !File.Exists(_lastArtifactPath))
            {
                MessageBox.Show("尚无产物，请先构建出包。", "打开产物", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try { System.Diagnostics.Process.Start(_lastArtifactPath); }
            catch (Exception ex) { Log("打开产物失败：" + ex.Message); }
        }

        private void OpenArtifactDir()
        {
            if (string.IsNullOrEmpty(_lastBuildDir) || !Directory.Exists(_lastBuildDir))
            {
                MessageBox.Show("尚无输出目录，请先构建出包。", "打开目录", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try { System.Diagnostics.Process.Start("explorer.exe", _lastBuildDir); }
            catch (Exception ex) { Log("打开目录失败：" + ex.Message); }
        }

        private void PreviewCurrentPage()
        {
            if (_vm.CurrentPage == null) return;
            // 单实例预览：重复点"预览"把已开窗口置前，不再叠一堆窗口。
            if (_previewWindow != null && _previewWindow.IsLoaded)
            {
                _previewWindow.Activate();
                return;
            }
            SetupCraft.UI.Wpf.Backend.WpfUiBackend backend = new SetupCraft.UI.Wpf.Backend.WpfUiBackend();
            SetupCraft.UI.Abstractions.Contracts.IScPageView view = backend.CreatePage(
                _vm.CurrentPage, _vm.Context, BuiltInThemes.ByName(_vm.Project.ThemeName));
            Window win = view as Window;
            if (win == null)
            {
                Log("预览失败：当前页面后端没有返回独立窗口，无法预览。");
                return;
            }
            _previewCancelHandler = delegate(object s, EventArgs e) { win.Close(); };
            _vm.PreviewCancelRequested += _previewCancelHandler;
            win.Closed += delegate(object s, EventArgs e)
            {
                _vm.PreviewCancelRequested -= _previewCancelHandler;
                _previewWindow = null;
            };
            win.Owner = this;
            _previewWindow = win;
            win.Show();
            Log("预览：" + _vm.CurrentPage.Title + "（真实页面渲染；下一步/上一步直接切页，取消关窗）");
        }

        private void RefreshUndoState()
        {
            if (_undoItem != null) _undoItem.IsEnabled = _vm.Undo.CanUndo;
            if (_redoItem != null) _redoItem.IsEnabled = _vm.Undo.CanRedo;
        }

        // ---- 全局快捷键 ----
        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            Key k = e.Key;
            ModifierKeys mod = Keyboard.Modifiers;
            bool ctrl = (mod & ModifierKeys.Control) != 0;
            bool shift = (mod & ModifierKeys.Shift) != 0;

            // U28：焦点判定优先用 Keyboard.FocusedElement，OriginalSource 仅作兜底。
            // 隧道事件在复合控件（NumberBox/Popup/ContextMenu）里 OriginalSource 可能是内部视觉，
            // 单看它会漏判 → Delete/Back/Ctrl+V 等被画布快捷键抢走，表现为"选中突然消失/粘贴无效"。
            DependencyObject src = e.OriginalSource as DependencyObject;
            bool inText = IsTextEditing(src) || IsTextEditing(Keyboard.FocusedElement as DependencyObject);
            if (inText) return; // 所有快捷键（含 Ctrl+Z/Y）让位给文本框原生编辑语义

            // Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z：撤销重做（仅焦点不在文本框时，即设计器级）
            if (ctrl && (k == Key.Z || k == Key.Y))
            {
                if (k == Key.Y || shift) RedoAction(); else UndoAction();
                e.Handled = true;
                return;
            }

            if (k == Key.Delete || k == Key.Back)
            {
                int n = _canvas.DeleteSelection();
                if (n > 0) { Log("已删除 " + n + " 个元素（可 Ctrl+Z 撤销）"); RefreshStatus(); }
                e.Handled = true;
            }
            else if (ctrl && k == Key.D)
            {
                int n = _canvas.DuplicateSelection();
                if (n > 0) Log("已复制 " + n + " 个元素");
                e.Handled = true;
            }
            else if (ctrl && k == Key.A)
            {
                _canvas.SelectAll();
                Log("已全选 " + _canvas.SelectionCount + " 个元素");
                e.Handled = true;
            }
            else if (ctrl && k == Key.C) { CopySelection(); e.Handled = true; }
            else if (ctrl && k == Key.V) { PasteClipboard(); e.Handled = true; }
            else if (k == Key.Escape) { _canvas.ClearSelection(); e.Handled = true; }
            else if (k == Key.Left || k == Key.Right || k == Key.Up || k == Key.Down)
            {
                double step = shift ? 10 : 1;
                double dx = k == Key.Left ? -step : (k == Key.Right ? step : 0);
                double dy = k == Key.Up ? -step : (k == Key.Down ? step : 0);
                if (_canvas.SelectionCount > 0) { _canvas.Nudge(dx, dy); e.Handled = true; }
            }
            else if (ctrl && shift && k == Key.L) { _canvas.Align(StudioCanvas.AlignMode.Left); e.Handled = true; }
            else if (ctrl && shift && k == Key.E) { _canvas.Align(StudioCanvas.AlignMode.CenterH); e.Handled = true; }
            else if (ctrl && shift && k == Key.R) { _canvas.Align(StudioCanvas.AlignMode.Right); e.Handled = true; }
            else if (ctrl && shift && k == Key.T) { _canvas.Align(StudioCanvas.AlignMode.Top); e.Handled = true; }
            else if (ctrl && shift && k == Key.M) { _canvas.Align(StudioCanvas.AlignMode.CenterV); e.Handled = true; }
            else if (ctrl && shift && k == Key.B) { _canvas.Align(StudioCanvas.AlignMode.Bottom); e.Handled = true; }
            else if (ctrl && shift && k == Key.H) { _canvas.Align(StudioCanvas.AlignMode.DistributeH); e.Handled = true; }
            else if (ctrl && shift && k == Key.J) { _canvas.Align(StudioCanvas.AlignMode.DistributeV); e.Handled = true; }
            else if (k == Key.F7) { ValidateProject(); e.Handled = true; }
            else if (ctrl && k == Key.D0) { _canvas.Zoom100(); e.Handled = true; }
            else if (ctrl && (k == Key.OemPlus || k == Key.Add)) { _canvas.ZoomIn(); e.Handled = true; }
            else if (ctrl && (k == Key.OemMinus || k == Key.Subtract)) { _canvas.ZoomOut(); e.Handled = true; }
        }

        private static bool IsTextEditing(DependencyObject o)
        {
            if (o == null) return false;
            // 可视树向上遍历（TextBoxView/ScrollViewer 等内部元素能回到 TextBox）
            DependencyObject v = o;
            while (v != null)
            {
                if (v is TextBoxBase || v is ComboBox || v is PasswordBox) return true;
                v = VisualTreeHelper.GetParent(v);
            }
            // 逻辑树兜底：Popup/ContextMenu 内的元素可视树根独立，GetParent 会断链；
            // NumberBox/属性面板包装 Grid 等复合控件也靠逻辑树回到托管输入。
            DependencyObject l = o;
            while (l != null)
            {
                if (l is TextBoxBase || l is ComboBox || l is PasswordBox) return true;
                l = LogicalTreeHelper.GetParent(l);
            }
            return false;
        }

        private void CopySelection()
        {
            _clipboard.Clear();
            foreach (PageElement el in _canvas.SelectedElements)
                _clipboard.Add(SetupCraft.Studio.Commands.DuplicateElementsCommand.Clone(el));
            if (_clipboard.Count > 0) Log("已复制 " + _clipboard.Count + " 个元素到剪贴板");
        }

        private void PasteClipboard()
        {
            if (_clipboard.Count == 0 || _vm.CurrentPage == null) return;
            // 用剪贴板副本构造一次性复制命令：把当前选中临时换源比较绕，直接走 AddElementCommand 组
            SetupCraft.Studio.Commands.UndoStack undo = _vm.Undo;
            List<PageElement> added = new List<PageElement>();
            foreach (PageElement src in _clipboard)
            {
                PageElement copy = SetupCraft.Studio.Commands.DuplicateElementsCommand.Clone(src);
                copy.Id = SetupCraft.Studio.Commands.DuplicateElementsCommand.UniqueId(_vm.CurrentPage, src.Id);
                copy.X += 24; copy.Y += 24;
                undo.Execute(new SetupCraft.Studio.Commands.AddElementCommand(_vm.CurrentPage, copy));
                added.Add(copy);
            }
            _canvas.Render();
            Log("已粘贴 " + added.Count + " 个元素");
        }

        private void UndoAction()
        {
            if (_vm.Undo.Undo()) { _canvas.Render(); RefreshUndoState(); RefreshStatus(); }
        }
        private void RedoAction()
        {
            if (_vm.Undo.Redo()) { _canvas.Render(); RefreshUndoState(); RefreshStatus(); }
        }

        private void Log(string text)
        {
            if (_output == null) return;
            _output.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + text + Environment.NewLine);
            _output.ScrollToEnd();
        }
    }
}
