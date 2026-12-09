using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using SetupCraft.Core.Model;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.UI.Wpf.Builder;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using ScCanvas = global::System.Windows.Controls.Canvas;

namespace SetupCraft.Studio.Canvas
{
    /// <summary>
    /// Studio 画布 —— 自建画布（拖动/缩放手柄/框选多选/对齐分布/吸附/属性面板联动/撤销栈）。
    /// 关键：可视树由 Sc.Builder.Build 生成（与 Launcher 同一个 DLL、同一构建器）——WYSIWYG 是构造性保证。
    /// 本类只在其上叠选中框/手柄/吸附参考线/框选矩形；运行时完全不存在这一层。
    /// </summary>
    public sealed class StudioCanvas : UserControl
    {
        private readonly UndoStack _undo;
        private readonly List<FrameworkElement> _visualToElement = new List<FrameworkElement>();
        // 流畅度：元素 Id → 可视控件 O(1) 索引。拖动/框选/多选时 FindVisual 从线性扫 n 个控件
        // 降为字典命中，消灭 O(n×选中数) 路径（300 元素多选时差距达 6 万次比较/事件）。
        private readonly Dictionary<string, FrameworkElement> _visualById =
            new Dictionary<string, FrameworkElement>(StringComparer.Ordinal);
        private readonly List<PageElement> _selection = new List<PageElement>();
        private ScCanvas _pageCanvas;
        private Grid _designGrid;
        private ScrollViewer _scroll;
        private double _zoom = 1;
        private bool _userZoomed;
        private PageModel _page;
        private IScPageContextHolder _context;
        private ScThemeTokens _theme;
        private readonly List<Adorner> _adorners = new List<Adorner>();
        private bool _dragging;
        private bool _marquee;                       // 框选中
        private bool _moveAllSelected;               // 拖动是否带动整个选择集
        private SelectionAdorner.Handle _dragHandle;
        private Point _dragStartLogical;
        private double _ox, _oy, _ow, _oh;
        private readonly Dictionary<PageElement, double[]> _dragOrigins = new Dictionary<PageElement, double[]>();
        private Point _marqueeStart;
        private Rectangle _marqueeBox;
        private ScCanvas _guides;
        private const double SnapTol = 6;
        private const double NudgeStep = 1;
        private const double NudgeBigStep = 10;

        // 流畅度：渲染合并调度。属性框每敲一字/NumberBox 长按每秒 ~16 次都会请求重绘，
        // 若每次都同步全量重建可视树必卡。RequestRender 只置脏标记，由 DispatcherTimer 尾随合并，
        // 一帧（约 40ms）内的连续变更只重建一次；拖拽等需要即时反馈的路径仍直调 Render()。
        private readonly DispatcherTimer _renderTimer;
        private bool _renderPending;
        private const int RenderCoalesceMs = 40;

        public event EventHandler SelectionChanged;
        public event EventHandler ContentEdited;
        public event EventHandler ZoomChanged;
        /// <summary>用户可见缩放倍率（1 = 设计页 1:1 DIP）。</summary>
        public double Zoom { get { return _zoom; } }

        /// <summary>主选中（最后选中的那个），属性面板/手柄作用于它。</summary>
        public PageElement SelectedElement
        {
            get { return _selection.Count == 0 ? null : _selection[_selection.Count - 1]; }
        }
        public IList<PageElement> SelectedElements { get { return _selection; } }
        public int SelectionCount { get { return _selection.Count; } }
        public UndoStack Undo { get { return _undo; } }
        /// <summary>流畅度回归用：Id→Visual 索引条目数，应与 _visualToElement 一致。</summary>
        public int VisualIndexCount { get { return _visualById.Count; } }
        /// <summary>流畅度回归用：按 Id 查可视控件是否命中（O(1) 索引路径）。</summary>
        public FrameworkElement FindVisualById(string id)
        {
            FrameworkElement fe;
            return _visualById.TryGetValue(id ?? string.Empty, out fe) ? fe : null;
        }

        public StudioCanvas(UndoStack undo, IScPageContextHolder context)
        {
            _undo = undo;
            _context = context;
            _theme = BuiltInThemes.Light();
            _renderTimer = new DispatcherTimer();
            _renderTimer.Interval = TimeSpan.FromMilliseconds(RenderCoalesceMs);
            _renderTimer.Tick += delegate(object s, EventArgs e) { FlushRender(); };
            Unloaded += delegate(object s, RoutedEventArgs e)
            {
                if (_renderTimer != null) _renderTimer.Stop();
            };
            BuildLayout();
            Focusable = true; // 接收键盘（方向键微移等由 MainWindow 路由）
        }

        private void BuildLayout()
        {
            Grid root = new Grid();
            root.Background = new SolidColorBrush(Color.FromArgb(0xFF, 0xF0, 0xF2, 0xF5));

            // 用 ScrollViewer + LayoutTransform 取代"只能自动适配"的 Viewbox：
            // 用户可以放大看细节/缩小看全页，缩放后拖放落点仍由 TransformToVisual 换算，口径不变。
            _scroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(16),
                Background = Brushes.Transparent,
                Focusable = false
            };

            Grid design = new Grid();
            design.Name = "DesignRoot";
            design.Background = Brushes.Transparent;
            _designGrid = design;

            _pageCanvas = new ScCanvas { IsHitTestVisible = false };
            design.Children.Add(_pageCanvas);

            _guides = new ScCanvas { IsHitTestVisible = false };
            design.Children.Add(_guides);

            _marqueeBox = new Rectangle
            {
                Fill = new SolidColorBrush(Color.FromArgb(0x30, 0x2F, 0x6F, 0xEB)),
                Stroke = new SolidColorBrush(Color.FromArgb(0xFF, 0x2F, 0x6F, 0xEB)),
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection(new double[] { 4, 2 }),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            design.Children.Add(_marqueeBox);

            _scroll.Content = design;
            root.Children.Add(_scroll);
            Content = root;

            design.MouseLeftButtonDown += OnMouseDown;
            design.MouseMove += OnMouseMove;
            design.MouseLeftButtonUp += OnMouseUp;
            design.MouseLeave += OnMouseLeave;
            _scroll.PreviewMouseWheel += OnMouseWheel;
            _scroll.SizeChanged += delegate(object s, SizeChangedEventArgs e)
            {
                if (!_userZoomed && e.NewSize.Width > 0 && e.NewSize.Height > 0) ZoomFit(false);
            };
        }

        public void SetTheme(ScThemeTokens theme)
        {
            _theme = theme;
            if (_page != null) Render();
        }

        // ---- 画布缩放（滚轮 / 工具栏）----
        private void OnMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (e.Delta == 0) return;
            double factor = Math.Exp(Math.Max(-4, Math.Min(4, e.Delta / 120.0)) * 0.18);
            double h = _scroll.ExtentWidth - _scroll.ViewportWidth;
            double v = _scroll.ExtentHeight - _scroll.ViewportHeight;
            double hr = h > 0 ? _scroll.HorizontalOffset / h : 0;
            double vr = v > 0 ? _scroll.VerticalOffset / v : 0;
            SetZoom(_zoom * factor, true);
            double h2 = _scroll.ExtentWidth - _scroll.ViewportWidth;
            double v2 = _scroll.ExtentHeight - _scroll.ViewportHeight;
            if (h2 > 0) _scroll.ScrollToHorizontalOffset(hr * h2);
            if (v2 > 0) _scroll.ScrollToVerticalOffset(vr * v2);
            e.Handled = true;
        }

        /// <summary>设定缩放倍率。user=true 时停止自动适应窗口（用户意图优先）。</summary>
        public void SetZoom(double zoom, bool user)
        {
            double z = Math.Max(0.25, Math.Min(4.0, zoom));
            if (Math.Abs(z - _zoom) < 0.001) return;
            _zoom = z;
            if (user) _userZoomed = true;
            ApplyZoom();
            if (ZoomChanged != null) ZoomChanged(this, EventArgs.Empty);
        }

        public void ZoomIn() { SetZoom(_zoom * 1.25, true); }
        public void ZoomOut() { SetZoom(_zoom / 1.25, true); }
        public void Zoom100() { SetZoom(1, true); }

        /// <summary>自动适应窗口（不改变页设计尺寸，只改变画布渲染倍率）。</summary>
        public void ZoomFit(bool user = true)
        {
            if (_page == null || _scroll == null) return;
            double w = _scroll.ViewportWidth - 32;
            double h = _scroll.ViewportHeight - 32;
            if (w <= 0 || h <= 0) return;
            double z = Math.Min(w / Math.Max(1, _page.DesignWidth), h / Math.Max(1, _page.DesignHeight));
            SetZoom(z, user);
            if (!user) { _userZoomed = false; _scroll.ScrollToLeftEnd(); _scroll.ScrollToTop(); }
        }

        private void ApplyZoom()
        {
            if (_designGrid == null) return;
            _designGrid.LayoutTransform = new ScaleTransform(_zoom, _zoom);
            _designGrid.InvalidateArrange();
        }

        public void SetPage(PageModel page)
        {
            _page = page;
            ClearSelection(false);
            Render();
            RaiseSelectionChanged();
        }

        /// <summary>
        /// 合并式重绘请求：一帧内的连续变更（属性框逐字输入/NumberBox 长按）只重建一次。
        /// 与 Render() 的区别：Render 立即同步重建（拖拽/切页等需要即时反馈）；RequestRender 尾随合并。
        /// </summary>
        public void RequestRender()
        {
            // 尚未挂树（如单元测试里直接构造、或窗口未显示）时 DispatcherTimer 不会 tick，
            // 退回同步 Render 保证行为可预期；挂树后走合并调度。
            if (_renderTimer == null || !IsLoaded)
            {
                Render();
                return;
            }
            _renderPending = true;
            if (!_renderTimer.IsEnabled) _renderTimer.Start();
        }

        private void FlushRender()
        {
            _renderTimer.Stop();
            if (!_renderPending) return;
            _renderPending = false;
            Render();
        }

        /// <summary>立即冲刷待处理重绘（供宿主在保存/切换页前、以及测试确定性断言时调用）。</summary>
        public void FlushPendingRender()
        {
            if (_renderPending) FlushRender();
        }

        /// <summary>用 Sc.Builder 重建可视树 —— 与 Launcher 完全同一路径。</summary>
        public void Render()
        {
            if (_page == null) return;
            // 全量重建会销毁当前持有键盘焦点的画布控件（如选中 TextBox 后改其属性）。
            // 记录其元素 Id，重建后恢复焦点，避免"属性一改，选中组件就失焦"。
            string focusId = CurrentFocusedElementId();
            _designGrid.Width = _page.DesignWidth;
            _designGrid.Height = _page.DesignHeight;
            ApplyZoom();
            _visualToElement.Clear();
            _visualById.Clear();
            RemoveAllAdorners();
            _pageCanvas.Children.Clear();
            _guides.Children.Clear();

            StudioViewModel studioVm = _context as StudioViewModel;
            ScBuilder.ResourceResolver = delegate(string value)
            {
                return studioVm == null ? value : ResourceLibrary.ResolveValue(studioVm.Project, value);
            };
            ScBuilder builder = new ScBuilder(_context.Context, _theme);
            ScCanvas built = builder.Build(_page);
            _pageCanvas.Width = built.Width;
            _pageCanvas.Height = built.Height;
            _pageCanvas.Background = built.Background;
            _pageCanvas.Resources = built.Resources;

            while (built.Children.Count > 0)
            {
                UIElement child = built.Children[0];
                built.Children.RemoveAt(0);
                // 显式层级：列表靠后=ZIndex 更大=顶层。新增元素追加到末尾，因此天然置顶。
                Panel.SetZIndex(child, _pageCanvas.Children.Count);
                _pageCanvas.Children.Add(child);
                FrameworkElement fe = child as FrameworkElement;
                if (fe != null)
                {
                    string id = ScBuilder.GetElementId(fe);
                    if (id != null)
                    {
                        _visualToElement.Add(fe);
                        _visualById[id] = fe;
                    }
                }
            }
            ((Grid)_pageCanvas.Parent).Width = built.Width;
            ((Grid)_pageCanvas.Parent).Height = built.Height;
            ApplySelectionAdorner();
            RestoreFocus(focusId);
        }

        /// <summary>当前键盘焦点若落在某个画布元素内，返回其元素 Id（否则 null）。</summary>
        private string CurrentFocusedElementId()
        {
            DependencyObject o = Keyboard.FocusedElement as DependencyObject;
            while (o != null)
            {
                string id = ScBuilder.GetElementId(o);
                if (id != null) return id;
                o = VisualTreeHelper.GetParent(o);
            }
            return null;
        }

        private void RestoreFocus(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            // U28：仅当焦点当前仍落在画布可视树内时才恢复。否则用户在属性面板输入框打字期间
            // 若发生延迟合并的 Render，会把焦点强行抢回画布控件 → 输入框失焦、复制粘贴失效。
            DependencyObject focused = Keyboard.FocusedElement as DependencyObject;
            if (focused != null)
            {
                bool insideCanvas = false;
                DependencyObject f = focused;
                while (f != null)
                {
                    if (ReferenceEquals(f, _pageCanvas) || ReferenceEquals(f, this)) { insideCanvas = true; break; }
                    f = VisualTreeHelper.GetParent(f);
                }
                if (!insideCanvas) return; // 焦点已移到属性面板/其它面板，不抢回
            }
            FrameworkElement visual;
            if (_visualById.TryGetValue(id, out visual) && visual != null && visual.Focusable)
                visual.Focus();
        }

        private void ApplySelectionAdorner()
        {
            AdornerLayer layer = AdornerLayer.GetAdornerLayer(_pageCanvas);
            if (layer == null) return;
            // 旧 adorner 挂在各自的子元素 visual 上，GetAdorners(_pageCanvas) 取不到——
            // 必须按记录的列表逐个移除，否则每次选中都残留旧框，累积成"没按 Ctrl 却多选"的假象。
            RemoveAllAdorners();

            if (_selection.Count == 0) return;
            foreach (PageElement sel in _selection)
            {
                FrameworkElement visual = FindVisual(sel);
                if (visual == null) continue;
                Adorner a = new SelectionAdorner(visual, visual);
                layer.Add(a);
                _adorners.Add(a);
            }
        }

        private void RemoveAllAdorners()
        {
            if (_adorners.Count == 0) return;
            AdornerLayer layer = AdornerLayer.GetAdornerLayer(_pageCanvas);
            if (layer != null) foreach (Adorner a in _adorners) layer.Remove(a);
            _adorners.Clear();
        }

        private FrameworkElement FindVisual(PageElement e)
        {
            if (e == null) return null;
            FrameworkElement fe;
            return _visualById.TryGetValue(e.Id ?? string.Empty, out fe) ? fe : null;
        }

        private static FrameworkElement FindElementParent(DependencyObject o)
        {
            while (o != null)
            {
                string id = ScBuilder.GetElementId(o);
                if (id != null) return o as FrameworkElement;
                o = VisualTreeHelper.GetParent(o);
            }
            return null;
        }

        private Point ToDesignPoint(Point mouse, Grid design)
        {
            // 画布未挂进可视树（测试/预创建）时 TransformToVisual 会抛"无共同上级"：
            // 此时鼠标坐标本身就是设计坐标，直接返回，不让"拖入控件"静默失败。
            Point p = mouse;
            try
            {
                GeneralTransform t = design.TransformToVisual(this);
                GeneralTransform inv = t.Inverse;
                Point converted;
                if (inv.TryTransform(mouse, out converted)) p = converted;
            }
            catch (InvalidOperationException) { }
            return p;
        }

        /// <summary>
        /// 缩放手柄判定（纯函数，便于回归）：仅当命中的仍是主选中元素本体/空白、且点在 8 个真实手柄上才成立。
        /// 包围盒内部的 Move 一律返回 false —— 否则选中大容器后其内部子元素永远点不到。
        /// </summary>
        public static bool TryResizeHandle(PageElement primary, PageElement picked, Point rel, double snapTol,
            out SelectionAdorner.Handle handle)
        {
            handle = SelectionAdorner.Handle.None;
            if (primary == null || (picked != null && !ReferenceEquals(picked, primary))) return false;
            return TryPrimaryResizeHandle(primary, rel, snapTol, out handle);
        }

        /// <summary>
        /// U27-7：只按主选中元素的手柄几何判定，不看命中测试对象。
        /// 角/边手柄的中心在元素边界，容差区有一部分落在元素外——若此时依赖 HitTest 结果，
        /// 会命中到底层 Card 而把"拖角缩放"变成"选中底层面板"。GetHandleAt 对包围盒内部返回 Move，
        /// 这里排除 None/Move，故选中大容器后其内部子元素仍可正常点选。
        /// </summary>
        public static bool TryPrimaryResizeHandle(PageElement primary, Point rel, double snapTol,
            out SelectionAdorner.Handle handle)
        {
            handle = SelectionAdorner.Handle.None;
            if (primary == null) return false;
            handle = SelectionAdorner.GetHandleAt(new Size(primary.Width, primary.Height), rel, snapTol);
            if (handle == SelectionAdorner.Handle.None || handle == SelectionAdorner.Handle.Move)
            {
                handle = SelectionAdorner.Handle.None;
                return false;
            }
            return true;
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_page == null) return;
            Focus(); // 键盘就绪
            Grid design = (Grid)sender;
            Point p = ToDesignPoint(e.GetPosition(this), design);
            bool additive = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;

            // U27-7：先按手柄几何判定并立即捕获鼠标。手柄中心在元素边界，容差区一半在元素外，
            // 若先做命中测试会命中到底层 Card，使"拖角缩放"变成"焦点跳到底层面板"。
            // GetHandleAt 对包围盒内部返回 Move（此处排除），故选中大容器后内部子元素仍可点选。
            PageElement primary = SelectedElement;
            if (primary != null && !additive)
            {
                Point rel = new Point(p.X - primary.X, p.Y - primary.Y);
                SelectionAdorner.Handle h;
                if (TryPrimaryResizeHandle(primary, rel, SnapTol, out h))
                {
                    BeginDrag(design, p, h);
                    e.Handled = true;
                    return;
                }
            }

            // 再做命中测试：大容器（如 Card）被选中后，其内部子元素仍必须点得到。
            HitTestResult hit = VisualTreeHelper.HitTest(_pageCanvas, p);
            FrameworkElement fe = FindElementParent(hit != null ? hit.VisualHit : null);
            PageElement picked = fe != null ? FindElement(fe) : null;

            if (picked != null)
            {
                if (additive)
                {
                    if (_selection.Contains(picked)) RemoveFromSelection(picked);
                    else AddToSelection(picked);
                    // 加/减选后不开始拖动，避免误移动
                    e.Handled = true;
                    return;
                }
                if (!_selection.Contains(picked)) SetSelectionOnly(picked);
                // 若按在已选集合内的任一元素 → 整体移动
                _moveAllSelected = _selection.Count > 1;
                BeginDrag(design, p, SelectionAdorner.Handle.Move);
            }
            else
            {
                // 空白按下 → 框选（additive 时保留已有选择）
                if (!additive) ClearSelection(false);
                _marquee = true;
                _marqueeStart = p;
                ScCanvas.SetLeft(_marqueeBox, p.X);
                ScCanvas.SetTop(_marqueeBox, p.Y);
                _marqueeBox.Width = 0; _marqueeBox.Height = 0;
                _marqueeBox.Visibility = Visibility.Visible;
                design.CaptureMouse();
            }
            e.Handled = true;
        }

        private void BeginDrag(Grid design, Point p, SelectionAdorner.Handle handle)
        {
            _dragging = true;
            _dragHandle = handle;
            _dragStartLogical = p;
            _dragOrigins.Clear();
            foreach (PageElement el in _selection)
                _dragOrigins[el] = new double[] { el.X, el.Y, el.Width, el.Height };
            PageElement primary = SelectedElement;
            if (primary != null)
            {
                _ox = primary.X; _oy = primary.Y; _ow = primary.Width; _oh = primary.Height;
                SelectedEndX = primary.X; SelectedEndY = primary.Y;
                SelectedEndW = primary.Width; SelectedEndH = primary.Height;
            }
            design.CaptureMouse();
        }

        private PageElement FindElement(FrameworkElement fe)
        {
            if (fe == null) return null;
            string id = ScBuilder.GetElementId(fe);
            foreach (PageElement el in _page.Elements)
                if (string.Equals(el.Id, id, StringComparison.Ordinal)) return el;
            return null;
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            Grid design = (Grid)sender;
            Point p = ToDesignPoint(e.GetPosition(this), design);

            if (_marquee)
            {
                double x = Math.Min(_marqueeStart.X, p.X), y = Math.Min(_marqueeStart.Y, p.Y);
                ScCanvas.SetLeft(_marqueeBox, x);
                ScCanvas.SetTop(_marqueeBox, y);
                _marqueeBox.Width = Math.Abs(p.X - _marqueeStart.X);
                _marqueeBox.Height = Math.Abs(p.Y - _marqueeStart.Y);
                // 实时框选预览
                Rect r = new Rect(x, y, _marqueeBox.Width, _marqueeBox.Height);
                foreach (PageElement el in _page.Elements)
                {
                    bool inside = r.IntersectsWith(new Rect(el.X, el.Y, el.Width, el.Height));
                    if (inside && !_selection.Contains(el)) AddToSelection(el, false);
                    else if (!inside && _selection.Contains(el) && !r.IsEmpty && _marqueeAdded.Contains(el)) RemoveFromSelection(el, false);
                }
                e.Handled = true;
                return;
            }

            if (!_dragging) return;
            double dx = p.X - _dragStartLogical.X;
            double dy = p.Y - _dragStartLogical.Y;

            if (_dragHandle == SelectionAdorner.Handle.Move)
            {
                if (_moveAllSelected)
                {
                    foreach (PageElement el in _selection)
                    {
                        double[] o = _dragOrigins[el];
                        el.X = o[0] + dx; el.Y = o[1] + dy;
                        UpdateVisualPosition(el);
                    }
                }
                else
                {
                    PageElement el = SelectedElement;
                    if (el == null) return;
                    double nx = _ox + dx, ny = _oy + dy;
                    ApplySnap(nx, ny, _ow, _oh, ref nx, ref ny);
                    el.X = nx; el.Y = ny;
                    UpdateVisualPosition(el);
                }
            }
            else
            {
                PageElement el = SelectedElement;
                if (el == null) return;
                double nx = _ox, ny = _oy, nw = _ow, nh = _oh;
                int hh = (int)_dragHandle - 1;
                if (hh == 0 || hh == 2 || hh == 7) nw = Math.Max(16, _ow + dx);
                if (hh == 0 || hh == 1 || hh == 2) nh = Math.Max(16, _oh + dy);
                if (hh == 2 || hh == 3 || hh == 4) { nx = _ox + dx; nw = Math.Max(16, _ow - dx); }
                if (hh == 4 || hh == 5 || hh == 6) { ny = _oy + dy; nh = Math.Max(16, _oh - dy); }
                el.X = nx; el.Y = ny; el.Width = nw; el.Height = nh;
                SelectedEndX = nx; SelectedEndY = ny; SelectedEndW = nw; SelectedEndH = nh;
                UpdateVisualPosition(el);
            }
            ShowSnapGuides();
            e.Handled = true;
        }

        private readonly HashSet<PageElement> _marqueeAdded = new HashSet<PageElement>();

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            Grid design = (Grid)sender;
            if (design.IsMouseCaptured) design.ReleaseMouseCapture();

            if (_marquee)
            {
                _marqueeBox.Visibility = Visibility.Collapsed;
                _marquee = false;
                _marqueeAdded.Clear();
                RaiseSelectionChanged();
                e.Handled = true;
                return;
            }

            if (!_dragging) return;
            // 模型在拖动期间已更新到终值。命令用"拖动开始时记录的旧值"构造：
            // Do() 把模型设为终值（幂等），Undo() 回到旧值 —— 撤销真正有效。
            bool changed = false;
            if (_dragHandle == SelectionAdorner.Handle.Move)
            {
                TransformElementsCommand batch = new TransformElementsCommand();
                foreach (PageElement el in _selection)
                {
                    double[] o = _dragOrigins[el];
                    if (Math.Abs(o[0] - el.X) > 0.01 || Math.Abs(o[1] - el.Y) > 0.01)
                    {
                        batch.AddExplicit(el, o[0], o[1], el.X, el.Y);
                        changed = true;
                    }
                }
                if (changed) _undo.Execute(batch);
            }
            else
            {
                PageElement el = SelectedElement;
                if (el != null)
                {
                    double[] o = _dragOrigins[el];
                    if (Math.Abs(o[0] - SelectedEndX) > 0.01 || Math.Abs(o[1] - SelectedEndY) > 0.01 ||
                        Math.Abs(o[2] - SelectedEndW) > 0.01 || Math.Abs(o[3] - SelectedEndH) > 0.01)
                    {
                        // 用显式旧值构造，Do() 把模型从当前终值设为终值（幂等），Undo 回旧值
                        _undo.Execute(new ResizeElementCommand(el, o[0], o[1], o[2], o[3],
                            SelectedEndX, SelectedEndY, SelectedEndW, SelectedEndH));
                        changed = true;
                    }
                }
            }
            _dragging = false;
            _moveAllSelected = false;
            _dragOrigins.Clear();
            _guides.Children.Clear();
            if (changed && ContentEdited != null) ContentEdited(this, EventArgs.Empty);
            e.Handled = true;
        }

        // 缩放结束时的终值（OnMouseMove 更新，OnMouseUp 用）
        private double SelectedEndX, SelectedEndY, SelectedEndW, SelectedEndH;

        private void OnMouseLeave(object sender, MouseEventArgs e)
        {
            if (_dragging || _marquee)
            {
                _dragging = false; _marquee = false;
                _marqueeBox.Visibility = Visibility.Collapsed;
                _marqueeAdded.Clear();
                _guides.Children.Clear();
            }
        }

        private void UpdateVisualPosition(PageElement el)
        {
            FrameworkElement fe = FindVisual(el);
            if (fe == null) return;
            ScCanvas.SetLeft(fe, el.X);
            ScCanvas.SetTop(fe, el.Y);
            fe.Width = el.Width;
            fe.Height = el.Height;
            foreach (Adorner a in _adorners) a.InvalidateVisual();
        }

        private void ApplySnap(double x, double y, double w, double h, ref double nx, ref double ny)
        {
            if (_page == null) return;
            double bestDx = SnapTol + 1, bestDy = SnapTol + 1;
            foreach (PageElement other in _page.Elements)
            {
                if (_selection.Contains(other)) continue;
                TrySnapAxis(x, x + w / 2, x + w, other.X, other.X + other.Width / 2, other.X + other.Width, ref bestDx, ref nx);
                TrySnapAxis(y, y + h / 2, y + h, other.Y, other.Y + other.Height / 2, other.Y + other.Height, ref bestDy, ref ny);
            }
        }

        // 展开 3×3 比较，避免每次 new 两个 double[3]（300 元素拖动时每帧 ~600 次分配 → GC 抖动）。
        private static void TrySnapAxis(double a0, double a1, double a2, double b0, double b1, double b2, ref double best, ref double target)
        {
            TrySnapPair(a0, b0, ref best, ref target);
            TrySnapPair(a0, b1, ref best, ref target);
            TrySnapPair(a0, b2, ref best, ref target);
            TrySnapPair(a1, b0, ref best, ref target);
            TrySnapPair(a1, b1, ref best, ref target);
            TrySnapPair(a1, b2, ref best, ref target);
            TrySnapPair(a2, b0, ref best, ref target);
            TrySnapPair(a2, b1, ref best, ref target);
            TrySnapPair(a2, b2, ref best, ref target);
        }

        private static void TrySnapPair(double a, double b, ref double best, ref double target)
        {
            double d = b - a;
            if (Math.Abs(d) < Math.Abs(best) && Math.Abs(d) <= SnapTol)
            {
                best = d;
                target += d;
            }
        }

        private void ShowSnapGuides()
        {
            _guides.Children.Clear();
            PageElement el = SelectedElement;
            if (el == null) return;
            AddGuide(el.X + el.Width / 2, 0, 1, _page.DesignHeight);
            AddGuide(0, el.Y + el.Height / 2, _page.DesignWidth, 1);
        }

        private void AddGuide(double x, double y, double w, double h)
        {
            Line ln = new Line
            {
                X1 = x, Y1 = y, X2 = x + w, Y2 = y + h,
                Stroke = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0x00, 0x80)),
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection(new double[] { 3, 3 })
            };
            _guides.Children.Add(ln);
        }

        // ---- 选择集管理 ----
        private void SetSelectionOnly(PageElement e)
        {
            bool changed = _selection.Count != 1 || !_selection.Contains(e);
            ClearSelection(false);
            if (e != null) _selection.Add(e);
            ApplySelectionAdorner();
            if (changed) RaiseSelectionChanged();
        }
        private void AddToSelection(PageElement e, bool notify = true)
        {
            if (e == null || _selection.Contains(e)) return;
            _selection.Add(e); _marqueeAdded.Add(e);
            ApplySelectionAdorner();
            if (notify) RaiseSelectionChanged();
        }
        private void RemoveFromSelection(PageElement e, bool notify = true)
        {
            if (e == null || !_selection.Remove(e)) return;
            _marqueeAdded.Remove(e);
            ApplySelectionAdorner();
            if (notify) RaiseSelectionChanged();
        }
        public void ClearSelection() { ClearSelection(true); }
        private void ClearSelection(bool notify)
        {
            _selection.Clear(); _marqueeAdded.Clear();
            ApplySelectionAdorner();
            if (notify) RaiseSelectionChanged();
        }
        private void RaiseSelectionChanged()
        {
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        public void SelectById(string id)
        {
            if (_page == null) { ClearSelection(); return; }
            foreach (PageElement el in _page.Elements)
                if (string.Equals(el.Id, id, StringComparison.Ordinal)) { SetSelectionOnly(el); return; }
            ClearSelection();
        }

        /// <summary>
        /// U27-6：右键菜单前按屏幕点命中元素。命中则选中（不放大容器内部误选由命中测试保证最近元素）；
        /// 点空白时保留当前选中，使右键菜单作用于已选元素。point 为相对本画布控件的坐标。
        /// </summary>
        public void SelectElementAt(Point pointInCanvas)
        {
            if (_page == null || _designGrid == null) return;
            Point logical = ToDesignPoint(pointInCanvas, _designGrid);
            HitTestResult hit = VisualTreeHelper.HitTest(_pageCanvas, logical);
            FrameworkElement fe = FindElementParent(hit != null ? hit.VisualHit : null);
            PageElement picked = fe != null ? FindElement(fe) : null;
            if (picked != null && !_selection.Contains(picked)) SetSelectionOnly(picked);
        }

        /// <summary>调整元素层级（列表顺序即层级：末尾顶层）。可撤销，改完立即重绘并保持选中。</summary>
        public void ChangeZOrder(string id, ElementZOrderAction action)
        {
            if (_page == null || string.IsNullOrEmpty(id)) return;
            PageElement target = null;
            foreach (PageElement el in _page.Elements)
                if (string.Equals(el.Id, id, StringComparison.Ordinal)) { target = el; break; }
            if (target == null) return;
            _undo.Execute(new ReorderElementCommand(_page, target, action));
            Render();
            SetSelectionOnly(target);
            if (ContentEdited != null) ContentEdited(this, EventArgs.Empty);
            RaiseSelectionChanged();
        }

        /// <summary>
        /// 为当前页补齐可编辑的设计导航按钮（上一步 / 下一步）。
        /// 模板中的许可页若未放按钮，运行时靠宿主兜底条显示——它不是 PageElement，属性面板选不中；
        /// 本方法把它们变成真正的设计元素，样式/位置即可在属性面板调整。已有可见导航按钮时不重复添加。
        /// </summary>
        public int EnsureNavigationButtons()
        {
            if (_page == null) return 0;
            foreach (PageElement e in _page.Elements)
            {
                if (ScBuilder.IsNavigationElement(e) && e.IsVisible) return 0;
            }

            _undo.Execute(new AddElementCommand(_page, NavButton("backBtn", "上一步", "back", 400)));
            _undo.Execute(new AddElementCommand(_page, NavButton("nextBtn", "下一步", "next", 508)));
            ClearSelection();
            _selection.Add(_page.Elements[_page.Elements.Count - 1]);
            Render();
            return 2;
        }

        private static PageElement NavButton(string id, string text, string variant, double x)
        {
            PageElement e = new PageElement();
            e.Id = id; e.Type = ElementTypes.Button; e.Text = text; e.Variant = variant;
            e.X = x; e.Y = 344; e.Width = 96; e.Height = 40;
            return e;
        }

        /// <summary>从屏幕/窗口坐标把控件放到画布设计坐标（拖放落点）。</summary>
        public void AddElementAt(string type, Point windowPoint)
        {
            if (_page == null || string.IsNullOrEmpty(type) || !ElementTypes.IsAllowed(type)) return;
            Grid design = _designGrid;
            if (design == null) return;
            Point p = ToDesignPoint(windowPoint, design);
            PageElement el = new PageElement();
            el.Id = "el-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            el.Type = type;
            // 落在设计页边界内（否则用户看到"拖了但画布上没有"）；默认尺寸再按页宽高收敛
            double margin = 8;
            double width = Math.Min(80, _page.DesignWidth - 2 * margin);
            double height = Math.Min(32, _page.DesignHeight - 2 * margin);
            el.Width = Math.Max(16, width);
            el.Height = Math.Max(16, height);
            el.X = Math.Min(Math.Max(margin, p.X - el.Width / 2), Math.Max(margin, _page.DesignWidth - el.Width - margin));
            el.Y = Math.Min(Math.Max(margin, p.Y - el.Height / 2), Math.Max(margin, _page.DesignHeight - el.Height - margin));
            if (type == ElementTypes.Button || type == ElementTypes.Label || type == ElementTypes.CheckBox ||
                type == ElementTypes.RadioButton || type == ElementTypes.ToggleButton)
                el.Text = type.StartsWith("Sc", StringComparison.Ordinal) ? type.Substring(2) : type;
            _undo.Execute(new AddElementCommand(_page, el));
            Render();
            SetSelectionOnly(el);
            if (ContentEdited != null) ContentEdited(this, EventArgs.Empty);
        }

        // ---- 公开编辑 API（MainWindow 快捷键/工具栏调用）----
        public void SelectAll()
        {
            if (_page == null) return;
            ClearSelection(false);
            foreach (PageElement el in _page.Elements) _selection.Add(el);
            ApplySelectionAdorner();
            RaiseSelectionChanged();
        }

        public int DeleteSelection()
        {
            if (_selection.Count == 0 || _page == null) return 0;
            int n = _selection.Count;
            _undo.Execute(new DeleteElementsCommand(_page, new List<PageElement>(_selection)));
            ClearSelection();
            Render();
            if (ContentEdited != null) ContentEdited(this, EventArgs.Empty);
            return n;
        }

        public int DuplicateSelection()
        {
            if (_selection.Count == 0 || _page == null) return 0;
            DuplicateElementsCommand cmd = new DuplicateElementsCommand(_page, new List<PageElement>(_selection), 24);
            _undo.Execute(cmd);
            ClearSelection(false);
            foreach (PageElement c in cmd.Copies) _selection.Add(c);
            Render();
            RaiseSelectionChanged();
            if (ContentEdited != null) ContentEdited(this, EventArgs.Empty);
            return cmd.Copies.Count;
        }

        public void Nudge(double dx, double dy)
        {
            if (_selection.Count == 0) return;
            TransformElementsCommand cmd = new TransformElementsCommand();
            foreach (PageElement el in _selection) cmd.Add(el, el.X + dx, el.Y + dy);
            _undo.Execute(cmd);
            Render();
            if (ContentEdited != null) ContentEdited(this, EventArgs.Empty);
        }

        public void NudgeWithModifier(bool big) { Nudge(big ? NudgeBigStep : NudgeStep, 0); }

        public enum AlignMode { Left, CenterH, Right, Top, CenterV, Bottom, DistributeH, DistributeV }
        public void Align(AlignMode mode)
        {
            if (_selection.Count < 2 || _page == null) return;
            List<PageElement> items = new List<PageElement>(_selection);
            TransformElementsCommand cmd = new TransformElementsCommand();
            if (mode == AlignMode.DistributeH || mode == AlignMode.DistributeV)
            {
                bool h = mode == AlignMode.DistributeH;
                List<PageElement> sorted = new List<PageElement>(items);
                sorted.Sort(delegate(PageElement a, PageElement b) { return (h ? a.X : a.Y).CompareTo(h ? b.X : b.Y); });
                double first = h ? sorted[0].X : sorted[0].Y;
                PageElement last = sorted[sorted.Count - 1];
                double lastEdge = h ? last.X + last.Width : last.Y + last.Height;
                double total = lastEdge - first;
                double span = 0;
                foreach (PageElement e in sorted) span += h ? e.Width : e.Height;
                double gap = (total - span) / (sorted.Count - 1);
                double cursor = first;
                foreach (PageElement e in sorted)
                {
                    if (h) { cmd.Add(e, cursor, e.Y); cursor += e.Width + gap; }
                    else { cmd.Add(e, e.X, cursor); cursor += e.Height + gap; }
                }
            }
            else
            {
                double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
                foreach (PageElement e in items)
                {
                    minX = Math.Min(minX, e.X); maxX = Math.Max(maxX, e.X + e.Width);
                    minY = Math.Min(minY, e.Y); maxY = Math.Max(maxY, e.Y + e.Height);
                }
                foreach (PageElement e in items)
                {
                    double nx = e.X, ny = e.Y;
                    switch (mode)
                    {
                        case AlignMode.Left: nx = minX; break;
                        case AlignMode.CenterH: nx = (minX + maxX - e.Width) / 2; break;
                        case AlignMode.Right: nx = maxX - e.Width; break;
                        case AlignMode.Top: ny = minY; break;
                        case AlignMode.CenterV: ny = (minY + maxY - e.Height) / 2; break;
                        case AlignMode.Bottom: ny = maxY - e.Height; break;
                    }
                    cmd.Add(e, nx, ny);
                }
            }
            if (cmd.IsEmpty) return;
            _undo.Execute(new ArrangeElementsCommand(cmd));
            Render();
            if (ContentEdited != null) ContentEdited(this, EventArgs.Empty);
        }
    }

    /// <summary>画布所需的数据上下文承载接口。</summary>
    public interface IScPageContextHolder
    {
        SetupCraft.Core.Context.IScPageContext Context { get; }
    }
}
