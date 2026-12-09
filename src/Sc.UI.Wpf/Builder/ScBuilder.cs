using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SetupCraft.Core.Context;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Serialization;
using SetupCraft.Core.Text;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.UI.Wpf.Backend;
using SetupCraft.UI.Wpf.Controls;
using SetupCraft.UI.Wpf.Theme;

namespace SetupCraft.UI.Wpf.Builder
{
    /// <summary>
    /// Sc.Builder —— 页面模型 -> WPF 可视树的唯一构建器（ADR-033 / O43）。
    /// Studio 画布与 Launcher 安装器共用这一个实现 => W11 单渲染器一致性是构造性保证。
    /// 硬约束：
    ///   - O44：白名单外元素类型拒绝；
    ///   - 根容器 Canvas，绝对坐标（Q35）；
    ///   - 页面按设计尺寸渲染，宿主做等比缩放（不在构建器内重排）；
    ///   - 绑定表达式 "{Var}" 通过 IScPageContext 求值，命令走 IScCommand。
    /// 换 UI 时本文件由 WinForm/Avalonia 后端各自实现一份，核心层零改动。
    /// </summary>
    public sealed class ScBuilder
    {
        /// <summary>
        /// 设计态资源解析器：Studio 画布把 res:key 解析成工程资源的 data URI；
        /// 运行态出包已把 res:key 展开为 data URI，无需注入（保持零全局依赖）。
        /// </summary>
        public static Func<string, string> ResourceResolver { get; set; }

        /// <summary>
        /// 设计时附加属性：把可视元素反查回 PageElement.Id。
        /// Studio 画布据此实现选中/拖拽；Launcher 不读它。
        /// 附加属性不参与可视树结构与布局，因此不影响 W11 的"两次构建完全一致"。
        /// </summary>
        public static readonly DependencyProperty ElementIdProperty =
            DependencyProperty.RegisterAttached(
                "ElementId", typeof(string), typeof(ScBuilder),
                new FrameworkPropertyMetadata(null));

        public static void SetElementId(DependencyObject o, string id)
        {
            if (o != null) o.SetValue(ElementIdProperty, id);
        }

        public static string GetElementId(DependencyObject o)
        {
            return o == null ? null : o.GetValue(ElementIdProperty) as string;
        }

        private readonly IScPageContext _context;
        private readonly ScThemeTokens _theme;
        private readonly bool _suppressNavButtons;
        private readonly bool _enableFolderPicker;
        private readonly List<TextBox> _folderTargets = new List<TextBox>();
        private readonly Dictionary<string, TextBox> _boundTextboxes =
            new Dictionary<string, TextBox>(StringComparer.OrdinalIgnoreCase);
        private bool _hasDesignedBrowse;

        /// <summary>
        /// U1/U6：组件生命周期事件派发钩子（宿主注入，避免 UI 层直接依赖 Sc.Install）。
        /// 参数为 (事件名, PageElement, 附加参数)；null=不派发（Studio 设计态零副作用）。
        /// </summary>
        public Action<string, PageElement, System.Collections.Generic.Dictionary<string, string>> LifecycleEventHook { get; set; }

        public ScBuilder(IScPageContext context, ScThemeTokens theme)
            : this(context, theme, false) { }

        public ScBuilder(IScPageContext context, ScThemeTokens theme, bool suppressNavButtons)
            : this(context, theme, suppressNavButtons, false) { }

        /// <summary>
        /// suppressNavButtons=true 时跳过 Variant=next/back/cancel 的页面按钮——
        /// 导航由宿主统一导航条负责（WizardWindow 底部），避免"页面内一套 + 宿主一套"重复。
        /// Studio 设计态用默认 false（保留按钮供编辑），运行时 Launcher 用 true。
        /// </summary>
        public ScBuilder(IScPageContext context, ScThemeTokens theme, bool suppressNavButtons, bool enableFolderPicker)
        {
            if (context == null) throw new ArgumentNullException("context");
            _context = context;
            _theme = theme ?? BuiltInThemes.Light();
            _suppressNavButtons = suppressNavButtons;
            _enableFolderPicker = enableFolderPicker;
        }

        /// <summary>把页面模型构建为 WPF 可视树根（Canvas）。</summary>
        public Canvas Build(PageModel page)
        {
            if (page == null) throw new ArgumentNullException("page");
            ScStyles.EnsureBuilt();

            Canvas root = new Canvas();
            root.Width = page.DesignWidth;
            root.Height = page.DesignHeight;
            // 页面根不画背景：让设计里的圆角 Card 面板直接浮在宿主背景上。
            // 旧版给根画满 Surface，与 Card 同色却比窗口 SurfaceAlt 深，导致 Card 外多套一层矩形。
            // 宿主（Studio 工作区 / 预览窗口 / 安装向导窗口）各自用 SurfaceAlt 背景，此处透明即可 WYSIWYG。
            root.Background = null;
            root.Tag = "ScPage:" + page.Id;

            // 注入令牌资源，供 DynamicResource 解析
            ResourceDictionary tokens = WpfThemeBridge.Build(_theme);
            root.Resources.MergedDictionaries.Add(tokens);

            foreach (PageElement e in page.Elements)
            {
                if (_suppressNavButtons && IsNavButton(e)) continue;
                FrameworkElement el = BuildElement(e);
                if (el == null) continue;
                Canvas.SetLeft(el, e.X);
                Canvas.SetTop(el, e.Y);
                el.Width = e.Width;
                el.Height = e.Height;
                root.Children.Add(el);
            }
            AddBrowseButtons(root);
            return root;
        }

        /// <summary>
        /// 路径选择是宿主提供的可见能力（不是藏在双击手势里）：为每个 InstallPath 输入框
        /// 在其右侧放一个"浏览…"按钮，并相应压缩输入框宽度，保证按钮不越出设计页边界。
        /// 仅运行时 enableFolderPicker=true 时执行，Studio 设计画布零变化（WYSIWYG）。
        /// </summary>
        private void AddBrowseButtons(Canvas root)
        {
            // 设计页已放置 Variant=browse 按钮时不再自动追加，避免一个路径框冒出两个"浏览…"。
            if (!_enableFolderPicker || _hasDesignedBrowse || _folderTargets.Count == 0) return;
            ResourceDictionary tokens = WpfThemeBridge.Build(_theme);
            const double buttonWidth = 84;
            const double gap = 8;
            foreach (TextBox tb in _folderTargets)
            {
                double left = Canvas.GetLeft(tb);
                double top = Canvas.GetTop(tb);
                double width = tb.Width;
                double height = tb.Height;
                tb.Width = Math.Max(80, width - buttonWidth - gap);
                Button browse = new Button
                {
                    Content = ScLocalization.T("install.browse"),
                    Height = height,
                    Width = buttonWidth,
                    Style = ScStyles.OutlineButton,
                    ToolTip = ScLocalization.T("install.folder")
                };
                browse.Tag = "sc:browse";
                browse.Resources.MergedDictionaries.Add(tokens);
                Canvas.SetLeft(browse, left + width - buttonWidth);
                Canvas.SetTop(browse, top);
                browse.Click += delegate(object s, RoutedEventArgs args) { ShowFolderPicker(tb); };
                root.Children.Add(browse);
            }
        }

        /// <summary>弹出文件夹浏览器：显式 owner + 错误可见，杜绝"双击没反应"的静默失败。</summary>
        private void ShowFolderPicker(TextBox target)
        {
            string picked = PickFolder(target.Text, target);
            if (picked != null) target.Text = ResolvePickedInstallPath(picked); // TextChanged 自动回写上下文
        }

        /// <summary>
        /// 目录浏览器的返回值是“父目录”，最终 InstallDir 仍是父目录 + 工程默认目录名。
        /// 例如选 D:\Installed、默认目录名 SetupCraft Studio => D:\Installed\SetupCraft Studio。
        /// </summary>
        private string ResolvePickedInstallPath(string picked)
        {
            return ResolvePickedInstallPath(picked, _context);
        }

        /// <summary>测试入口：目录浏览结果与工程默认目录名合成最终安装路径。</summary>
        public static string ResolvePickedInstallPath(string picked, IScPageContext context)
        {
            if (picked == null) return null;
            object hintObj = context == null ? null : context.GetVariable("__installDirHint");
            string hint = hintObj == null ? string.Empty : hintObj.ToString();
            string appName = context == null ? string.Empty : context.AppName;
            if (string.IsNullOrEmpty(hint)) hint = appName;
            // 「选择父目录后自动追加默认目录名」开关：缺省 true（旧 launcher / 测试零回归）。
            object appendObj = context == null ? null : context.GetVariable("__appendDirNameOnBrowse");
            bool append = true;
            if (appendObj is bool) append = (bool)appendObj;
            else if (appendObj != null)
            {
                bool parsed;
                if (bool.TryParse(appendObj.ToString(), out parsed)) append = parsed;
            }
            return InstallPathPolicy.ResolveInstallDir(picked, hint, appName, append);
        }

        private static string PickFolder(string current, FrameworkElement anchor)
        {
            try
            {
                System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog();
                dlg.Description = ScLocalization.T("install.folder");
                if (!string.IsNullOrEmpty(current) && Directory.Exists(current)) dlg.SelectedPath = current;
                Window owner = Window.GetWindow(anchor);
                System.Windows.Forms.IWin32Window win32 = null;
                if (owner != null)
                {
                    IntPtr handle = new WindowInteropHelper(owner).Handle;
                    if (handle != IntPtr.Zero) win32 = new Win32WindowHandle(handle);
                }
                System.Windows.Forms.DialogResult dr = win32 == null ? dlg.ShowDialog() : dlg.ShowDialog(win32);
                return dr == System.Windows.Forms.DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedPath)
                    ? dlg.SelectedPath : null;
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(ex.Message, ScLocalization.T("install.folder"),
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                return null;
            }
        }

        private FrameworkElement BuildElement(PageElement e)
        {
            if (!ElementTypes.IsAllowed(e.Type))
                throw new UnsupportedElementException(e.Type);

            FrameworkElement el = CreateControl(e);
            if (el == null) return null;

            el.Name = SanitizeName(e.Id);
            // 控件创建时可能已设语义 Tag（如 sc:browse / sc:capability:xxx），不要覆盖它。
            if (el.Tag == null) el.Tag = "sc:" + e.Type;
            SetElementId(el, e.Id);
            el.IsEnabled = e.IsEnabled;
            el.Visibility = e.IsVisible ? Visibility.Visible : Visibility.Collapsed;
            if (!string.IsNullOrEmpty(e.ToolTip)) el.ToolTip = ScLocalization.Translate(e.ToolTip);
            ApplyText(el, e);
            ApplyStyleOverrides(el, e);
            ApplyExtendedProps(el, e);
            ApplyImageSource(el, e);
            ApplyBinding(el, e);
            ApplyWriteBack(el, e);
            ApplyCommand(el, e);
            // U1/U6/U7：Created 在树构建完成时立即触发；其余时机由 WireComponentEvents 挂真实 WPF 事件。
            // 事件绑定存在才挂（零事件工程零开销、零行为变化）。
            FireLifecycle(SetupCraft.Core.Events.ComponentLifecycle.Created, e, el, null);
            WireComponentEvents(e, el);
            return el;
        }

        private bool HasEvents(PageElement e, string evt)
        {
            if (e.Events == null) return false;
            foreach (SetupCraft.Core.Events.EventBinding b in e.Events)
                if (b != null && string.Equals(b.Event, evt, StringComparison.OrdinalIgnoreCase) && b.Actions.Count > 0)
                    return true;
            return false;
        }

        /// <summary>
        /// U7：为组件挂真实 WPF 事件，覆盖 loaded/shown/hidden/destroyed/interacted 五个时机。
        /// 只在对应事件存在绑定时才挂，零事件工程零开销。
        /// </summary>
        private void WireComponentEvents(PageElement e, FrameworkElement el)
        {
            string loadedEvt = SetupCraft.Core.Events.ComponentLifecycle.Loaded;
            string shownEvt = SetupCraft.Core.Events.ComponentLifecycle.Shown;
            string hiddenEvt = SetupCraft.Core.Events.ComponentLifecycle.Hidden;
            string destroyedEvt = SetupCraft.Core.Events.ComponentLifecycle.Destroyed;
            string interactedEvt = SetupCraft.Core.Events.ComponentLifecycle.Interacted;

            bool hasLoaded = HasEvents(e, loadedEvt);
            bool hasShown = HasEvents(e, shownEvt);
            bool hasHidden = HasEvents(e, hiddenEvt);
            bool hasDestroyed = HasEvents(e, destroyedEvt);
            bool hasInteracted = HasEvents(e, interactedEvt);
            if (!hasLoaded && !hasShown && !hasHidden && !hasDestroyed && !hasInteracted) return;

            if (hasLoaded)
            {
                RoutedEventHandler loaded = null;
                loaded = delegate(object s, RoutedEventArgs a)
                {
                    FireLifecycle(loadedEvt, e, el, null);
                    el.Loaded -= loaded; // Loaded 每个实例至多一次
                };
                el.Loaded += loaded;
            }

            // Shown/Hidden：监听 Visibility 依赖属性而不是 IsVisibleChanged——
            // 后者依赖真实呈现树，孤立/未挂载控件（设计画布、单测）恒 false 永不触发。
            // Visibility 变化同时覆盖设计时可见开关与运行时切页，语义更稳。
            if (hasShown || hasHidden)
            {
                EventHandler visibility = null;
                visibility = delegate(object s, EventArgs a)
                {
                    FireLifecycle(el.Visibility == Visibility.Visible ? shownEvt : hiddenEvt, e, el, null);
                };
                DependencyPropertyDescriptor vpd =
                    DependencyPropertyDescriptor.FromProperty(FrameworkElement.VisibilityProperty, typeof(FrameworkElement));
                vpd.AddValueChanged(el, visibility);
                // 卸载时摘监听：descriptor 持有强引用，不摘会让整页控件无法回收。
                RoutedEventHandler unloadForVisibility = null;
                unloadForVisibility = delegate(object s, RoutedEventArgs a)
                {
                    vpd.RemoveValueChanged(el, visibility);
                    el.Unloaded -= unloadForVisibility;
                };
                el.Unloaded += unloadForVisibility;
                // Loaded 时若已可见补一次 Shown（挂载前发生的 Visibility 赋值不应算"显示"动作）。
                if (hasShown)
                {
                    RoutedEventHandler loadedForShown = null;
                    loadedForShown = delegate(object s, RoutedEventArgs a)
                    {
                        if (el.Visibility == Visibility.Visible) FireLifecycle(shownEvt, e, el, null);
                        el.Loaded -= loadedForShown;
                    };
                    el.Loaded += loadedForShown;
                }
            }

            if (hasDestroyed)
            {
                RoutedEventHandler unloaded = null;
                unloaded = delegate(object s, RoutedEventArgs a)
                {
                    FireLifecycle(destroyedEvt, e, el, null);
                    el.Unloaded -= unloaded; // Destroyed 每个实例至多一次
                };
                el.Unloaded += unloaded;
            }

            if (hasInteracted) WireInteractions(e, el, interactedEvt);
        }

        /// <summary>
        /// U7：按控件原生类型接 Interacted，附加参数统一含 interactionType 与当前值文本。
        /// ButtonBase 覆盖 Button/CheckBox/ToggleButton/RadioButton（含 checked 状态）；
        /// 其余覆盖文本/选择/滑块/日期/展开等主流交互控件。一个控件可同时命中多类，互不冲突。
        /// </summary>
        private void WireInteractions(PageElement e, FrameworkElement el, string interactedEvt)
        {
            ButtonBase button = el as ButtonBase;
            if (button != null)
            {
                button.Click += delegate(object s, RoutedEventArgs a)
                {
                    Dictionary<string, string> x = InteractionValues(el);
                    x["interactionType"] = "click";
                    FireLifecycle(interactedEvt, e, el, x);
                };
                return; // ButtonBase 已覆盖勾选类，避免 Click + Checked 双触发
            }
            TextBox textBox = el as TextBox;
            if (textBox != null)
            {
                textBox.TextChanged += delegate(object s, TextChangedEventArgs a)
                {
                    Dictionary<string, string> x = InteractionValues(el);
                    x["interactionType"] = "textChanged";
                    FireLifecycle(interactedEvt, e, el, x);
                };
                return;
            }
            PasswordBox password = el as PasswordBox;
            if (password != null)
            {
                password.PasswordChanged += delegate(object s, RoutedEventArgs a)
                {
                    Dictionary<string, string> x = InteractionValues(el);
                    x["interactionType"] = "passwordChanged";
                    FireLifecycle(interactedEvt, e, el, x);
                };
                return;
            }
            RichTextBox rich = el as RichTextBox;
            if (rich != null)
            {
                rich.TextChanged += delegate(object s, TextChangedEventArgs a)
                {
                    Dictionary<string, string> x = InteractionValues(el);
                    x["interactionType"] = "textChanged";
                    FireLifecycle(interactedEvt, e, el, x);
                };
                return;
            }
            Selector selector = el as Selector;
            if (selector != null)
            {
                selector.SelectionChanged += delegate(object s, SelectionChangedEventArgs a)
                {
                    Dictionary<string, string> x = InteractionValues(el);
                    x["interactionType"] = "selectionChanged";
                    FireLifecycle(interactedEvt, e, el, x);
                };
                return;
            }
            Slider slider = el as Slider;
            if (slider != null)
            {
                slider.ValueChanged += delegate(object s, RoutedPropertyChangedEventArgs<double> a)
                {
                    Dictionary<string, string> x = InteractionValues(el);
                    x["interactionType"] = "valueChanged";
                    FireLifecycle(interactedEvt, e, el, x);
                };
                return;
            }
            DatePicker date = el as DatePicker;
            if (date != null)
            {
                date.SelectedDateChanged += delegate(object s, SelectionChangedEventArgs a)
                {
                    Dictionary<string, string> x = InteractionValues(el);
                    x["interactionType"] = "dateChanged";
                    FireLifecycle(interactedEvt, e, el, x);
                };
                return;
            }
            Expander expander = el as Expander;
            if (expander != null)
            {
                RoutedEventHandler exp = delegate(object s, RoutedEventArgs a)
                {
                    Dictionary<string, string> x = InteractionValues(el);
                    x["interactionType"] = "expanded";
                    FireLifecycle(interactedEvt, e, el, x);
                };
                RoutedEventHandler col = delegate(object s, RoutedEventArgs a)
                {
                    Dictionary<string, string> x = InteractionValues(el);
                    x["interactionType"] = "collapsed";
                    FireLifecycle(interactedEvt, e, el, x);
                };
                expander.Expanded += exp;
                expander.Collapsed += col;
            }
        }

        /// <summary>交互事件统一参数：text / value / checked 由控件当前状态提取，缺失项为空串。</summary>
        private static Dictionary<string, string> InteractionValues(FrameworkElement el)
        {
            Dictionary<string, string> x = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            x["text"] = string.Empty;
            x["value"] = string.Empty;
            x["checked"] = "false";
            TextBox tb = el as TextBox;
            if (tb != null) x["text"] = tb.Text ?? string.Empty;
            PasswordBox pb = el as PasswordBox;
            if (pb != null) x["text"] = pb.Password ?? string.Empty;
            ContentControl cc = el as ContentControl;
            if (cc != null && cc.Content != null) x["text"] = Convert.ToString(cc.Content, CultureInfo.InvariantCulture);
            TextBlock block = el as TextBlock;
            if (block != null) x["text"] = block.Text ?? string.Empty;
            Selector sel = el as Selector;
            if (sel != null && sel.SelectedItem != null) x["value"] = Convert.ToString(sel.SelectedItem, CultureInfo.InvariantCulture);
            Slider s = el as Slider;
            if (s != null) x["value"] = s.Value.ToString(CultureInfo.InvariantCulture);
            ToggleButton toggle = el as ToggleButton;
            if (toggle != null) x["checked"] = toggle.IsChecked == true ? "true" : "false";
            return x;
        }

        /// <summary>
        /// 派发一次事件。宿主 DispatchElementEvent 内部按 EventBinding 遍历动作，
        /// 因此这里必须只调用一次 hook —— 早期版本按 binding 逐个调用会导致 N 个绑定执行 N² 次。
        /// </summary>
        private void FireLifecycle(string evt, PageElement e, FrameworkElement el, Dictionary<string, string> extra)
        {
            if (LifecycleEventHook == null || !HasEvents(e, evt)) return;
            Dictionary<string, string> args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            args["componentId"] = e.Id;
            args["componentType"] = e.Type;
            if (extra != null)
                foreach (KeyValuePair<string, string> kv in extra) args[kv.Key] = kv.Value;
            LifecycleEventHook(evt, e, args);
        }

        /// <summary>
        /// 逐元素样式覆盖：字段留空时完全沿用主题样式（零回归）；填写后像直接改 WPF 属性一样生效。
        /// 圆角对 Border/Card 生效，其余字体/颜色/边框/内边距对所有 Control 生效。
        /// </summary>
        private static void ApplyStyleOverrides(FrameworkElement el, PageElement e)
        {
            Control c = el as Control;
            if (c != null)
            {
                double fs;
                if (double.TryParse(e.FontSize, NumberStyles.Float, CultureInfo.InvariantCulture, out fs) && fs > 0)
                    c.FontSize = fs;
                FontWeight? fw = ParseFontWeight(e.FontWeight);
                if (fw.HasValue) c.FontWeight = fw.Value;
                Brush brush;
                if (TryBrush(e.Background, out brush)) c.Background = brush;
                if (TryBrush(e.Foreground, out brush)) c.Foreground = brush;
                if (TryBrush(e.BorderBrush, out brush)) c.BorderBrush = brush;
                Thickness th;
                if (TryThickness(e.BorderThickness, out th)) c.BorderThickness = th;
                if (TryThickness(e.Padding, out th)) c.Padding = th;
            }
            Border border = el as Border;
            if (border != null)
            {
                Thickness th;
                if (TryThickness(e.CornerRadius, out th))
                    border.CornerRadius = new CornerRadius(th.Left, th.Top, th.Right, th.Bottom);
            }
        }

        /// <summary>
        /// 通用属性（PageElement.Props）应用：把属性面板 schema 里的高频可见字段落到 WPF 元素。
        /// 用"属性名白名单 + 反射"统一处理，空串=沿用主题（零回归）；未知/非法值静默忽略。
        /// </summary>
        private static void ApplyExtendedProps(FrameworkElement el, PageElement e)
        {
            if (e.Props == null || e.Props.Count == 0) return;

            // 对齐（FrameworkElement / Control 均有，直接强转优先）
            SetHAlign(el, e.GetProp("HorizontalAlignment"));
            SetVAlign(el, e.GetProp("VerticalAlignment"));
            SetThicknessProp(el, "Margin", e.GetProp("Margin"));

            Control c = el as Control;
            if (c != null)
            {
                SetHAlign(c, e.GetProp("HorizontalContentAlignment"), true);
                SetVAlign(c, e.GetProp("VerticalContentAlignment"), true);
                SetBrushProp(c, "Background", e.GetProp("HoverBackground")); // 悬停色作静态兜底预览
                SetBrushProp(c, "Foreground", e.GetProp("HoverForeground"));
                SetBrushProp(c, "SelectionBrush", e.GetProp("SelectionBrush"));
                SetBrushProp(c, "CaretBrush", e.GetProp("CaretBrush"));
                SetBoolProp(c, "IsReadOnly", e.GetProp("IsReadOnly"));
                SetBoolProp(c, "IsTabStop", e.GetProp("IsTabStop"));
                SetIntProp(c, "TabIndex", e.GetProp("TabIndex"));
                SetIntProp(c, "MaxLength", e.GetProp("MaxLength"));
                SetBoolProp(c, "AcceptsReturn", e.GetProp("AcceptsReturn"));
                SetDoubleProp(c, "MinWidth", e.GetProp("MinWidth"));
                SetDoubleProp(c, "MinHeight", e.GetProp("MinHeight"));
                SetDoubleProp(c, "MaxWidth", e.GetProp("MaxWidth"));
                SetDoubleProp(c, "MaxHeight", e.GetProp("MaxHeight"));
                SetFontFamilyProp(c, e.GetProp("FontFamily"));
                SetFontStyleProp(c, e.GetProp("FontStyle"));
                SetTextAlignmentProp(c, e.GetProp("TextAlignment"));
                SetTextWrappingProp(c, e.GetProp("TextWrapping"));
                SetDoubleProp(c, "LineHeight", e.GetProp("LineHeight"));
                SetDoubleProp(c, "CharacterSpacing", e.GetProp("CharacterSpacing"));
            }
            SetBoolProp(el, "IsChecked", e.GetProp("IsChecked"));
            SetIntProp(el, "SelectedIndex", e.GetProp("SelectedIndex"));
            SetDoubleProp(el, "Minimum", e.GetProp("Minimum"));
            SetDoubleProp(el, "Maximum", e.GetProp("Maximum"));
            // E10：Interval（步长）对 Slider 映射为 TickFrequency（WPF 真实存在的属性）；
            // 其它控件无对应原生属性，设了也不会生效（属性面板后续应隐藏该项避免误导）。
            if (el is Slider)
                SetDoubleProp(el, "TickFrequency", e.GetProp("Interval"));
            int z;
            if (int.TryParse(e.GetProp("ZIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out z))
                Panel.SetZIndex(el, z);
            SetStringProp(el, "Tag", e.GetProp("Tag"));
            SetStringProp(el, "AutomationId", e.GetProp("AutomationId"), AutomationProperties.AutomationIdProperty);

            double opacity;
            if (double.TryParse(e.GetProp("Opacity"), NumberStyles.Float, CultureInfo.InvariantCulture, out opacity))
                el.Opacity = Math.Max(0, Math.Min(1, opacity));

            string pwd = e.GetProp("PasswordChar");
            PasswordBox pb = el as PasswordBox;
            if (pb != null && !string.IsNullOrEmpty(pwd) && pwd.Length > 0) pb.PasswordChar = pwd[0];
        }

        /// <summary>
        /// Image 专用消费者：Source 支持 res:key（设计态解析器）、data URI 与本地路径；
        /// Stretch/StretchDirection 直接映射 WPF 原生属性。没有资源的旧工程零行为变化。
        /// </summary>
        private static void ApplyImageSource(FrameworkElement el, PageElement e)
        {
            Image image = el as Image;
            if (image == null) return;
            string source = e.GetProp("Source");
            if (!string.IsNullOrEmpty(source) &&
                source.StartsWith("res:", StringComparison.OrdinalIgnoreCase) &&
                ResourceResolver != null)
            {
                string resolved = ResourceResolver(source);
                if (!string.IsNullOrEmpty(resolved)) source = resolved;
            }
            ImageSource bitmap = TryLoadImageSource(source);
            if (bitmap != null) image.Source = bitmap;

            Stretch stretch;
            if (Enum.TryParse(e.GetProp("Stretch"), true, out stretch)) image.Stretch = stretch;
            StretchDirection direction;
            if (Enum.TryParse(e.GetProp("StretchDirection"), true, out direction)) image.StretchDirection = direction;
        }

        public static ImageSource TryLoadImageSource(string source)
        {
            if (string.IsNullOrWhiteSpace(source)) return null;
            try
            {
                const string DataPrefix = "data:";
                if (source.StartsWith(DataPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    int comma = source.IndexOf(',');
                    if (comma < 0 || comma + 1 >= source.Length) return null;
                    string meta = source.Substring(DataPrefix.Length, comma - DataPrefix.Length);
                    if (meta.IndexOf("base64", StringComparison.OrdinalIgnoreCase) < 0) return null;
                    byte[] bytes = Convert.FromBase64String(source.Substring(comma + 1));
                    using (MemoryStream ms = new MemoryStream(bytes))
                    {
                        BitmapImage bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.StreamSource = ms;
                        bmp.EndInit();
                        if (bmp.CanFreeze) bmp.Freeze();
                        return bmp;
                    }
                }
                if (File.Exists(source))
                {
                    BitmapImage fileBmp = new BitmapImage();
                    fileBmp.BeginInit();
                    fileBmp.CacheOption = BitmapCacheOption.OnLoad;
                    fileBmp.UriSource = new Uri(Path.GetFullPath(source), UriKind.Absolute);
                    fileBmp.EndInit();
                    if (fileBmp.CanFreeze) fileBmp.Freeze();
                    return fileBmp;
                }
            }
            catch { }
            return null;
        }

        private static void SetHAlign(FrameworkElement el, string v, bool content = false)
        {
            if (string.IsNullOrEmpty(v)) return;
            HorizontalAlignment a;
            if (!Enum.TryParse(v, true, out a)) return;
            if (content) { Control c = el as Control; if (c != null) c.HorizontalContentAlignment = a; }
            else el.HorizontalAlignment = a;
        }

        private static void SetVAlign(FrameworkElement el, string v, bool content = false)
        {
            if (string.IsNullOrEmpty(v)) return;
            VerticalAlignment a;
            if (!Enum.TryParse(v, true, out a)) return;
            if (content) { Control c = el as Control; if (c != null) c.VerticalContentAlignment = a; }
            else el.VerticalAlignment = a;
        }

        private static void SetThicknessProp(FrameworkElement el, string name, string v)
        {
            Thickness th;
            if (!string.IsNullOrEmpty(v) && TryThickness(v, out th)) SetValue(el, name, th);
        }

        private static void SetBrushProp(DependencyObject o, string name, string v)
        {
            Brush b;
            if (!string.IsNullOrEmpty(v) && TryBrush(v, out b)) SetValue(o, name, b);
        }

        private static void SetBoolProp(DependencyObject o, string name, string v)
        {
            bool b;
            if (bool.TryParse(v, out b)) SetValue(o, name, b);
        }

        private static void SetIntProp(DependencyObject o, string name, string v)
        {
            int n;
            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) SetValue(o, name, n);
        }

        private static void SetDoubleProp(DependencyObject o, string name, string v)
        {
            double n;
            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out n)) SetValue(o, name, n);
        }

        private static void SetStringProp(DependencyObject o, string name, string v, DependencyProperty dp = null)
        {
            if (string.IsNullOrEmpty(v)) return;
            if (dp != null) o.SetValue(dp, v);
            else SetValue(o, name, v);
        }

        private static void SetFontFamilyProp(Control c, string v)
        {
            if (string.IsNullOrEmpty(v)) return;
            try { c.FontFamily = new FontFamily(v); } catch { }
        }

        private static void SetFontStyleProp(Control c, string v)
        {
            FontStyle s;
            if (!string.IsNullOrEmpty(v) && Enum.TryParse(v, true, out s)) c.FontStyle = s;
        }

        private static void SetTextAlignmentProp(Control c, string v)
        {
            TextAlignment a;
            if (string.IsNullOrEmpty(v) || !Enum.TryParse(v, true, out a)) return;
            SetValue(c, "TextAlignment", a); // TextBox 等有；Control 无，反射安全跳过
        }

        private static void SetTextWrappingProp(Control c, string v)
        {
            TextWrapping w;
            if (string.IsNullOrEmpty(v) || !Enum.TryParse(v, true, out w)) return;
            SetValue(c, "TextWrapping", w); // TextBlock/TextBox 有；反射安全跳过
        }

        private static void SetValue(DependencyObject o, string name, object value)
        {
            if (o == null) return;
            System.Reflection.PropertyInfo pi = o.GetType().GetProperty(name);
            if (pi == null || !pi.CanWrite) return;
            try
            {
                if (pi.PropertyType.IsInstanceOfType(value)) pi.SetValue(o, value, null);
            }
            catch { }
        }

        private static FontWeight? ParseFontWeight(string text)
        {
            string s = (text ?? string.Empty).Trim().ToLowerInvariant();
            if (s == "bold") return FontWeights.Bold;
            if (s == "semibold") return FontWeights.SemiBold;
            if (s == "light") return FontWeights.Light;
            if (s == "normal") return FontWeights.Normal;
            return null;
        }

        private static bool TryBrush(string text, out Brush brush)
        {
            brush = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            try
            {
                brush = (Brush)new BrushConverter().ConvertFromString(text.Trim());
                return brush != null;
            }
            catch (Exception) { return false; }
        }

        private static bool TryThickness(string text, out Thickness th)
        {
            th = new Thickness();
            if (string.IsNullOrWhiteSpace(text)) return false;
            string[] parts = text.Split(',');
            double[] v = new double[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]))
                    return false;
            if (v.Length == 1) th = new Thickness(v[0]);
            else if (v.Length == 2) th = new Thickness(v[0], v[1], v[0], v[1]);
            else if (v.Length == 4) th = new Thickness(v[0], v[1], v[2], v[3]);
            else return false;
            return true;
        }

        private static bool IsNavButton(PageElement e)
        {
            string v = (e.Variant ?? string.Empty).Trim();
            return string.Equals(v, "next", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(v, "back", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(v, "cancel", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(v, "finish", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(v, "install", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>测试入口：某按钮元素是否为导航按钮（Variant=next/back/cancel）。</summary>
        public static bool IsNavigationElement(PageElement e) { return e != null && IsNavButton(e); }

        private static bool IsSecondaryButton(PageElement e)
        {
            string v = (e.Variant ?? string.Empty).Trim();
            return string.Equals(v, "back", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(v, "cancel", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTitle(PageElement e)
        {
            return string.Equals((e.Variant ?? string.Empty).Trim(), "title", StringComparison.OrdinalIgnoreCase);
        }

        private static Style LabelStyleFor(PageElement e)
        {
            string v = (e.Variant ?? string.Empty).Trim();
            if (string.Equals(v, "title", StringComparison.OrdinalIgnoreCase)) return ScStyles.TitleLabel;
            if (string.Equals(v, "subtitle", StringComparison.OrdinalIgnoreCase)) return ScStyles.SubtitleLabel;
            return ScStyles.Label;
        }

        private FrameworkElement CreateControl(PageElement e)
        {
            switch (e.Type)
            {
                case ElementTypes.Button:
                    return CreateButton(e);
                case ElementTypes.ToggleButton:
                    return new ToggleButton { Style = ScStyles.ToggleButton };
                case ElementTypes.CheckBox:
                    return new CheckBox { Style = ScStyles.CheckBox };
                case ElementTypes.RadioButton:
                    return new RadioButton { Style = ScStyles.RadioButton };
                case ElementTypes.TextBox:
                    return new TextBox { Style = ScStyles.TextBox };
                case ElementTypes.FolderPicker:
                    // Issue #13：目录选择控件 = 路径文本框 + 树形浏览（FolderBrowserDialog）。
                    // 文本框负责变量回写，浏览按钮由 AddBrowseButtons 统一追加，双击亦可弹树形选择。
                    return new TextBox { Style = ScStyles.TextBox };
                case ElementTypes.PasswordBox:
                    return new PasswordBox { Style = ScStyles.PasswordBox };
                case ElementTypes.ComboBox:
                    return CreateComboBox(e);
                case ElementTypes.ListBox:
                    {
                        ListBox lb = new ListBox { Style = ScStyles.ListBox };
                        string[] items = ComboItems(e);
                        if (items != null) lb.ItemsSource = items;
                        return lb;
                    }
                case ElementTypes.ProgressBar:
                    return new ProgressBar { Style = ScStyles.ProgressBar, Minimum = 0, Maximum = 1 };
                case ElementTypes.ScrollBar:
                    return new ScrollBar();
                case ElementTypes.ProgressRing:
                    return new ProgressBar { Style = ScStyles.ProgressBar, IsIndeterminate = true };
                case ElementTypes.ToolTipHost:
                    return new Label { Style = ScStyles.Label };
                case ElementTypes.Label:
                case ElementTypes.Hyperlink:
                    return new Label { Style = LabelStyleFor(e) };
                case ElementTypes.Card:
                case ElementTypes.Border:
                    return new Border { Style = ScStyles.Card };
                case ElementTypes.Image:
                    return new Image { Stretch = Stretch.Uniform };
                case ElementTypes.Grid:
                    return new Grid();
                case ElementTypes.StackPanel:
                    return new StackPanel();
                case ElementTypes.DockPanel:
                    return new DockPanel();
                case ElementTypes.WrapPanel:
                    return new WrapPanel();
                case ElementTypes.Canvas:
                    return new Canvas();
                case ElementTypes.ScrollViewer:
                    return new ScrollViewer();
                case ElementTypes.UniformGrid:
                    return new UniformGrid();
                // ---- 扩展控件（WPF 原生映射，零新依赖）----
                case ElementTypes.TextBlock:
                    return new TextBlock { TextWrapping = TextWrapping.Wrap };
                case ElementTypes.Separator:
                    return new Separator();
                case ElementTypes.Slider:
                    return new Slider { Minimum = 0, Maximum = 100 };
                case ElementTypes.NumberBox:
                    return new TextBox();
                case ElementTypes.DatePicker:
                    return new DatePicker();
                case ElementTypes.Expander:
                    return new Expander();
                case ElementTypes.GroupBox:
                    return new GroupBox();
                case ElementTypes.TabControl:
                    return new TabControl();
                case ElementTypes.Calendar:
                    return new System.Windows.Controls.Calendar();
                case ElementTypes.RichTextBox:
                    return new RichTextBox { AcceptsReturn = true };
                case ElementTypes.ToggleSwitch:
                    return new ToggleButton();
                case ElementTypes.HyperlinkButton:
                    return new Button();
                default:
                    return null; // IsAllowed 已挡住，防御性兜底
            }
        }

        /// <summary>
        /// 按钮：Variant=browse 时是用户可自行摆放的"浏览安装目录"按钮，点击弹目录框并回写
        /// WriteVar（默认 InstallPath）；设计态不弹框，保持所见即所得编辑手感。
        /// </summary>
        private Button CreateButton(PageElement e)
        {
            Button b = new Button { Style = IsSecondaryButton(e) ? ScStyles.OutlineButton : ScStyles.Button };
            string variant = (e.Variant ?? string.Empty).Trim();

            // 能力库按钮：Variant="capability:<kind>"，WriteVar 承载 JSON 参数对象。
            // 点击只把能力动作写入上下文 pending 队列（显示≠安装 O41）：真正的副作用
            // 留到安装阶段由 SetupRuntime 统一并入 InstallPlan 执行——设计态点击零副作用。
            if (variant.StartsWith("capability:", StringComparison.OrdinalIgnoreCase))
            {
                string kind = variant.Substring("capability:".Length).Trim();
                string args = string.IsNullOrEmpty(e.WriteVar) ? "{}" : e.WriteVar;
                b.Tag = "sc:capability:" + kind;
                b.Click += delegate(object s, RoutedEventArgs args2)
                {
                    WriteBackVariable(SetupCraft.Core.Install.CapabilityCatalog.PendingVarPrefix + kind, args);
                };
                return b;
            }

            if (!string.Equals(variant, "browse", StringComparison.OrdinalIgnoreCase))
                return b;

            b.Tag = "sc:browse";
            _hasDesignedBrowse = true;
            string targetVar = string.IsNullOrEmpty(e.WriteVar) ? "InstallPath" : e.WriteVar;
            b.Click += delegate(object s, RoutedEventArgs args)
            {
                if (!_enableFolderPicker) return;
                TextBox tb;
                string current = null;
                if (_boundTextboxes.TryGetValue(targetVar, out tb)) current = tb.Text;
                else if (string.Equals(targetVar, "InstallPath", StringComparison.OrdinalIgnoreCase))
                    current = _context.InstallPath;
                string picked = PickFolder(current, b);
                if (picked == null) return;
                string resolved = string.Equals(targetVar, "InstallPath", StringComparison.OrdinalIgnoreCase)
                    ? ResolvePickedInstallPath(picked) : picked;
                if (_boundTextboxes.TryGetValue(targetVar, out tb)) tb.Text = resolved; // TextChanged→回写
                else WriteBackVariable(targetVar, resolved);
            };
            return b;
        }

        /// <summary>
        /// ComboBox：Variant=language 时作为工程支持语言下拉（语种由工程 I18N 配置决定），
        /// 切换即刻改写当前语言并持久化；其余情况保持普通下拉零行为变化。
        /// </summary>
        /// <summary>
        /// E3：普通下拉/列表的候选项来源——优先 Props["ItemsSource"]，否则 Text 按分号拆分。
        /// 二者皆空时返回 null（保持空列表，行为与旧版一致）。
        /// </summary>
        private static string[] ComboItems(PageElement e)
        {
            string src = e.GetProp("ItemsSource");
            if (string.IsNullOrEmpty(src)) src = e.Text;
            if (string.IsNullOrEmpty(src)) return null;
            string[] parts = src.Split(';');
            List<string> items = new List<string>();
            foreach (string p in parts)
            {
                string v = p.Trim();
                if (!string.IsNullOrEmpty(v)) items.Add(v);
            }
            return items.Count > 0 ? items.ToArray() : null;
        }

        private ComboBox CreateComboBox(PageElement e)
        {
            ComboBox cb = new ComboBox { Style = ScStyles.ComboBox };
            if (!string.Equals((e.Variant ?? string.Empty).Trim(), "language", StringComparison.OrdinalIgnoreCase))
            {
                // E3：普通 ComboBox 此前 ItemsSource 永远为空（只支持 language 变体），
                // 属性面板却提供"普通下拉框"与 ItemsSource——现按配置填充候选项。
                string[] items = ComboItems(e);
                if (items != null) cb.ItemsSource = items;
                return cb;
            }

            cb.ItemsSource = ScLocalization.SupportedLanguages;
            cb.DisplayMemberPath = "NativeName";
            SyncLanguageCombo(cb);
            cb.SelectionChanged += delegate(object s, SelectionChangedEventArgs args)
            {
                ScLanguageInfo info = cb.SelectedItem as ScLanguageInfo;
                if (info == null) return;
                if (ScLocalization.SetLanguage(info.Code)) ScLocalization.SaveUserPreference();
            };
            EventHandler onLanguageChanged = delegate(object s, EventArgs args)
            {
                if (cb.Dispatcher.CheckAccess()) SyncLanguageCombo(cb);
                else cb.Dispatcher.BeginInvoke(new Action(delegate { SyncLanguageCombo(cb); }));
            };
            ScLocalization.LanguageChanged += onLanguageChanged;
            cb.Unloaded += delegate(object s, RoutedEventArgs args)
            { ScLocalization.LanguageChanged -= onLanguageChanged; };
            return cb;
        }

        private static void SyncLanguageCombo(ComboBox cb)
        {
            foreach (ScLanguageInfo info in ScLocalization.SupportedLanguages)
                if (string.Equals(info.Code, ScLocalization.CurrentCode, StringComparison.OrdinalIgnoreCase))
                { cb.SelectedItem = info; return; }
        }

        private void ApplyText(FrameworkElement el, PageElement e)
        {
            if (string.IsNullOrEmpty(e.Text)) return;
            // 多语言：工程 I18N 表按整句替换设计文案，未收录语种保持原文；再展开 {Var}。
            string text = ExpandTemplate(ScLocalization.Translate(e.Text));
            ContentControl cc = el as ContentControl;
            if (cc != null) { cc.Content = text; return; }
            Label lbl = el as Label;
            if (lbl != null) { lbl.Content = text; return; }
            TextBlock tb = el as TextBlock;
            if (tb != null) { tb.Text = text; return; }
            TextBox input = el as TextBox;
            if (input != null) { input.Text = text; return; }
            RichTextBox rtb = el as RichTextBox;
            if (rtb != null) rtb.AppendText(text);
        }

        /// <summary>
        /// 文本模板替换：把 Text 中的 {VarName} 用上下文/已知属性的值替换。
        /// 与 ApplyBinding 同源求值，保证 Studio 画布与运行时安装器显示一致。
        /// 未解析的占位符原样保留（宽容降级，便于设计时预览）。
        /// </summary>
        private string ExpandTemplate(string text)
        {
            int i = 0;
            while (i < text.Length)
            {
                int open = text.IndexOf('{', i);
                if (open < 0) break;
                int close = text.IndexOf('}', open + 1);
                if (close < 0) break;
                string name = text.Substring(open + 1, close - open - 1);
                object value = _context.GetVariable(name);
                if (value == null) value = ResolveKnown(name);
                string rep = value == null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
                if (rep != null)
                {
                    text = text.Substring(0, open) + rep + text.Substring(close + 1);
                    i = open + rep.Length;
                }
                else i = close + 1;
            }
            return text;
        }

        /// <summary>
        /// 绑定表达式：{VarName} -> 从 IScPageContext 取值。
        /// 用 Binding + 自定义 Converter 桥接 IScPageContext（零 UI 依赖的上下文）。
        /// 未解析的表达式保留原文本，不抛异常（宽容降级）。
        /// </summary>
        private void ApplyBinding(FrameworkElement el, PageElement e)
        {
            if (string.IsNullOrEmpty(e.Binding)) return;
            string expr = e.Binding;
            if (expr.StartsWith("{") && expr.EndsWith("}") && expr.Length > 2)
                expr = expr.Substring(1, expr.Length - 2);

            // 组件选择：Binding="component:<id>" 的 CheckBox 初值取 SelectedComponents 集合
            if (expr.StartsWith("component:", StringComparison.OrdinalIgnoreCase))
            {
                CheckBox componentBox = el as CheckBox;
                if (componentBox != null)
                    componentBox.IsChecked = _context.IsComponentSelected(expr.Substring("component:".Length));
                return;
            }

            object value = _context.GetVariable(expr);
            if (value == null)
            {
                // 也尝试常见上下文属性（InstallPath / AppName 等）
                value = ResolveKnown(expr);
            }
            if (value == null) return;

            TextBox tb = el as TextBox;
            if (tb != null) { tb.Text = Convert.ToString(value, CultureInfo.InvariantCulture); return; }
            PasswordBox pb = el as PasswordBox;
            if (pb != null) { pb.Password = Convert.ToString(value, CultureInfo.InvariantCulture); return; }
            ProgressBar bar = el as ProgressBar;
            if (bar != null)
            {
                double d;
                if (double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out d))
                    bar.Value = d;
                return;
            }
            CheckBox cb = el as CheckBox;
            if (cb != null) { cb.IsChecked = value is bool && (bool)value; return; }
            // E3：ComboBox/ListBox 绑定变量值 → 选中同字符串的候选项（款项由 ItemsSource/Text 提供）
            Selector selector = el as Selector;
            if (selector != null)
            {
                string wanted = Convert.ToString(value, CultureInfo.InvariantCulture);
                for (int i = 0; i < selector.Items.Count; i++)
                    if (string.Equals(Convert.ToString(selector.Items[i], CultureInfo.InvariantCulture), wanted, StringComparison.OrdinalIgnoreCase))
                    { selector.SelectedIndex = i; break; }
                return;
            }
            ContentControl cc = el as ContentControl;
            if (cc != null) { cc.Content = Convert.ToString(value, CultureInfo.InvariantCulture); }
        }

        private object ResolveKnown(string name)
        {
            if (string.Equals(name, "InstallPath", StringComparison.OrdinalIgnoreCase)) return _context.InstallPath;
            // 安装期动作使用的变量名也是 {InstallDir}；页面文本/确认页应与之一致可展开
            if (string.Equals(name, "InstallDir", StringComparison.OrdinalIgnoreCase)) return _context.InstallPath;
            if (string.Equals(name, "AppName", StringComparison.OrdinalIgnoreCase)) return _context.AppName;
            if (string.Equals(name, "AppVersion", StringComparison.OrdinalIgnoreCase)) return _context.AppVersion;
            if (string.Equals(name, "Publisher", StringComparison.OrdinalIgnoreCase)) return _context.Publisher;
            if (string.Equals(name, "Progress", StringComparison.OrdinalIgnoreCase)) return _context.Progress;
            if (string.Equals(name, "LicenseText", StringComparison.OrdinalIgnoreCase)) return _context.LicenseText;
            return null;
        }

        /// <summary>
        /// 页面→上下文回写（数据流出口）：控件值变化时写入 WriteVar 指定的变量。
        /// 未显式声明 WriteVar 时，按约定对 Binding=InstallPath/LicenseAccepted 的常见控件自动回写，
        /// 这样"输入安装路径"、"勾选我同意"无需配置即可生效（主流安装工具的基础行为）。
        /// 严格遵守显示≠安装：只写上下文变量，不触发任何安装动作。
        /// </summary>
        private void ApplyWriteBack(FrameworkElement el, PageElement e)
        {
            string var = e.WriteVar;
            if (string.IsNullOrEmpty(var))
            {
                // 约定回写：绑定 InstallPath 的 TextBox/PasswordBox、绑定 LicenseAccepted 的 CheckBox
                string binding = (e.Binding ?? string.Empty).Trim().Trim('{', '}');
                if (string.Equals(binding, "InstallPath", StringComparison.OrdinalIgnoreCase) &&
                    (el is TextBox || el is PasswordBox)) var = "InstallPath";
                else if (string.Equals(binding, "LicenseAccepted", StringComparison.OrdinalIgnoreCase) && el is CheckBox)
                    var = "LicenseAccepted";
                // Issue #13：FolderPicker 未显式 WriteVar 时默认回写 InstallPath（目录选择控件惯例）
                else if (string.Equals(e.Type, ElementTypes.FolderPicker, StringComparison.Ordinal) && el is TextBox)
                    var = "InstallPath";
            }
            if (string.IsNullOrEmpty(var)) return;

            TextBox tb = el as TextBox;
            if (tb != null)
            {
                string captured = var;
                _boundTextboxes[captured] = tb; // Variant=browse 按钮按变量名定位目标输入框
                tb.TextChanged += delegate(object s, TextChangedEventArgs args)
                {
                    WriteBackVariable(captured, ((TextBox)s).Text);
                };
                // 安装路径框 / Issue #13 FolderPicker：可见"浏览…"按钮（Build 末尾统一追加）+ 双击快捷手势
                bool isFolderPicker = string.Equals(e.Type, ElementTypes.FolderPicker, StringComparison.Ordinal);
                if (_enableFolderPicker &&
                    (isFolderPicker || string.Equals(var, "InstallPath", StringComparison.OrdinalIgnoreCase)))
                {
                    tb.ToolTip = ScLocalization.T("install.pathTip");
                    _folderTargets.Add(tb);
                    tb.MouseDoubleClick += delegate(object s, System.Windows.Input.MouseButtonEventArgs args)
                    {
                        ShowFolderPicker((TextBox)s);
                        args.Handled = true;
                    };
                }
                return;
            }
            PasswordBox pb = el as PasswordBox;
            if (pb != null)
            {
                string captured = var;
                pb.PasswordChanged += delegate(object s, RoutedEventArgs args)
                {
                    WriteBackVariable(captured, ((PasswordBox)s).Password);
                };
                return;
            }
            CheckBox cb = el as CheckBox;
            if (cb != null)
            {
                string captured = var;
                cb.Checked += delegate(object s, RoutedEventArgs args) { WriteBackVariable(captured, true); };
                cb.Unchecked += delegate(object s, RoutedEventArgs args) { WriteBackVariable(captured, false); };
                return;
            }
            // E3：ComboBox/ListBox 的「回写变量」此前完全不生效，现按选中项字符串回写。
            Selector selector = el as Selector;
            if (selector != null)
            {
                string captured = var;
                selector.SelectionChanged += delegate(object s, SelectionChangedEventArgs args)
                {
                    Selector src = (Selector)s;
                    if (src.SelectedItem != null)
                        WriteBackVariable(captured, Convert.ToString(src.SelectedItem, CultureInfo.InvariantCulture));
                };
            }
        }

        /// <summary>把控件值写入上下文：强类型属性 + 变量字典双写，保证绑定与 Plan 变量求值同源。</summary>
        private void WriteBackVariable(string name, object value)
        {
            if (string.Equals(name, "InstallPath", StringComparison.OrdinalIgnoreCase))
            {
                string s = value == null ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture);
                _context.InstallPath = s;
                _context.SetVariable("InstallPath", s);
                // 与安装期 {InstallDir} 保持同源：确认页/后续页的文本展开实时跟随路径输入
                _context.SetVariable("InstallDir", s);
            }
            else if (string.Equals(name, "LicenseAccepted", StringComparison.OrdinalIgnoreCase))
            {
                bool b = value is bool && (bool)value;
                _context.LicenseAccepted = b;
                _context.SetVariable("LicenseAccepted", b);
            }
            else if (name.StartsWith("component:", StringComparison.OrdinalIgnoreCase))
            {
                // 组件选择回写：勾选→加入 SelectedComponents，取消→移除（驱动 PlanCompiler 裁剪）
                _context.SetComponentSelected(name.Substring("component:".Length), value is bool && (bool)value);
            }
            else _context.SetVariable(name, value);
        }

        /// <summary>把 PageElement 的 action 意图映射到上下文命令（按钮点击 -> NextCommand 等）。</summary>
        private void ApplyCommand(FrameworkElement el, PageElement e)
        {
            ButtonBase bb = el as ButtonBase;
            if (bb == null || string.IsNullOrEmpty(e.Variant)) return;
            IScCommand cmd = null;
            if (string.Equals(e.Variant, "next", StringComparison.OrdinalIgnoreCase)) cmd = _context.NextCommand;
            else if (string.Equals(e.Variant, "back", StringComparison.OrdinalIgnoreCase)) cmd = _context.BackCommand;
            else if (string.Equals(e.Variant, "finish", StringComparison.OrdinalIgnoreCase))
                cmd = _context.FinishCommand ?? _context.CancelCommand; // 修复：finish 绑定 Cancel 在完成页点不动
            else if (string.Equals(e.Variant, "cancel", StringComparison.OrdinalIgnoreCase)) cmd = _context.CancelCommand;
            else if (string.Equals(e.Variant, "install", StringComparison.OrdinalIgnoreCase))
                cmd = _context.InstallCommand ?? _context.NextCommand; // U32：立即安装；未接线宿主回落 Next 零回归
            if (cmd != null) bb.Command = new ScCommandAdapter(cmd);
        }

        private static string SanitizeName(string id)
        {
            if (string.IsNullOrEmpty(id)) return string.Empty;
            string s = id.Replace("-", "_").Replace(".", "_").Replace(" ", "_");
            if (s.Length > 0 && char.IsDigit(s[0])) s = "_" + s;
            return s;
        }
    }
}
