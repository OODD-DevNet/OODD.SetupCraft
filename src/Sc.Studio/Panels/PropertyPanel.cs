using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.Studio.Canvas;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 右栏属性检查器（docs/05 §4.4，重构版）：
    ///  - 元素大纲：当前页元素列表，选中驱动画布选中；
    ///  - 选中元素属性：基本信息 / 位置尺寸 / 内容数据 分区两列表单，字段不再堆叠挤压；
    ///  - 属性编辑页内嵌「属性 / 事件」子页：事件页挂组件/页面 EventBinding 与 Lua 动作；
    ///  - 主题预设切换（24 token 入口）。
    /// 关键防坑（历史教训）：TextBox.TextChanged 是延迟事件，程序化赋值时置 suppress 布尔无效，
    /// 必须用值相等守卫（_lastSet）避免重建死循环。
    /// </summary>
    public sealed class PropertyPanel : UserControl
    {
        private readonly StudioViewModel _vm;
        private readonly StudioCanvas _canvas;
        private readonly ListBox _outline;
        private readonly TextBlock _outlineCount;
        private readonly StackPanel _props;
        private readonly ScrollViewer _propsScroll;
        private readonly ContentControl _themeHost;
        private PageElement _selected;
        private readonly Dictionary<string, TextBox> _fields = new Dictionary<string, TextBox>();
        private readonly Dictionary<string, NumberBox> _numberFields = new Dictionary<string, NumberBox>();
        private readonly Dictionary<string, CheckBox> _checks = new Dictionary<string, CheckBox>();
        private readonly Dictionary<string, ComboBox> _combos = new Dictionary<string, ComboBox>();
        private readonly Dictionary<string, string> _lastSet = new Dictionary<string, string>();
        private bool _rebuilding;

        public event EventHandler ThemeChanged;

        /// <summary>属性行容器（测试/宿主定位用，不依赖「属性编辑」内层 Tab 的嵌套层级）。</summary>
        public StackPanel PropsPanel { get { return _props; } }

        public PropertyPanel(StudioViewModel vm, StudioCanvas canvas)
        {
            _vm = vm;
            _canvas = canvas;
            _canvas.SelectionChanged += delegate(object s, EventArgs e) { OnCanvasSelection(); };
            _canvas.ContentEdited += delegate(object s, EventArgs e) { RefreshValues(); };
            _vm.CurrentPageChanged += delegate(object s, EventArgs e) { RefreshOutline(); };

            // 右侧改成左导航 Tab：导航竖排固定在左侧，解决顶部横排在窄面板里显示不全。
            TabControl tabs = new TabControl { Style = StudioUi.ModernVerticalTabControlStyle(), Background = Brushes.White };
            tabs.Items.Add(new TabItem { Header = "控件箱", Content = new ToolboxPanel(_vm) });

            _outlineCount = new TextBlock { Text = "", FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted) };
            _outline = new ListBox
            {
                BorderThickness = new Thickness(0),
                Background = Brushes.White,
                Padding = new Thickness(0, 4, 0, 4)
            };
            _outline.SelectionChanged += OnOutlineSelect;
            Grid outlinePage = new Grid();
            outlinePage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            outlinePage.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            outlinePage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(_outlineCount, 0);
            outlinePage.Children.Add(_outlineCount);
            Grid.SetRow(_outline, 1);
            outlinePage.Children.Add(_outline);

            StackPanel layerBar = BuildLayerBar();
            Grid.SetRow(layerBar, 2);
            outlinePage.Children.Add(layerBar);

            TabItem outlineTab = new TabItem { Header = "元素大纲", Content = outlinePage };
            tabs.Items.Add(outlineTab);

            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _propsScroll = sv;
            // U19：滚轮滑过未聚焦的下拉框时，WPF 会让 ComboBox 自己改选中项并写回模型，
            // 连带触发画布重绘与选中态抖动。这里在隧道阶段拦下并改为滚动属性列表。
            _propsScroll.PreviewMouseWheel += OnPropsPreviewWheel;
            _props = new StackPanel { Margin = new Thickness(12, 8, 12, 16) };
            sv.Content = _props;
            // 属性编辑内嵌「属性 / 事件」两个子页：事件页编辑组件/页面的 EventBinding 与 Lua 动作，
            // 数据随工程 JSON 往返到 PAGES 与卸载页清单（此前只有手写 JSON 才能挂事件）。
            TabControl editorTabs = new TabControl { Style = StudioUi.ModernTabControlStyle(), Background = Brushes.White };
            editorTabs.Items.Add(new TabItem { Header = "属性", Content = sv });
            editorTabs.Items.Add(new TabItem { Header = "事件", Content = new EventPanel(_vm, _canvas) });
            tabs.Items.Add(new TabItem { Header = "属性编辑", Content = editorTabs });

            _themeHost = new ContentControl();
            ScrollViewer themeSv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _themeHost };
            tabs.Items.Add(new TabItem { Header = "主题", Content = themeSv });

            Content = tabs;
            RefreshOutline();
            BuildProps();
        }

        /// <summary>U19：滚轮落在未聚焦的下拉框上时，应滚动列表而不是改属性值。</summary>
        public static bool ShouldScrollInsteadOfChange(DependencyObject source)
        {
            ComboBox cb = FindAncestor<ComboBox>(source);
            return cb != null && !cb.IsKeyboardFocusWithin;
        }

        private void OnPropsPreviewWheel(object sender, MouseWheelEventArgs e)
        {
            if (!ShouldScrollInsteadOfChange(e.OriginalSource as DependencyObject)) return;
            // WPF 一档滚轮约 3 行 ≈ 48 DIP；隧道阶段处理后 ComboBox 不会再改选中项。
            _propsScroll.ScrollToVerticalOffset(_propsScroll.VerticalOffset - e.Delta / 120.0 * 48.0);
            e.Handled = true;
        }

        private static T FindAncestor<T>(DependencyObject o) where T : DependencyObject
        {
            while (o != null)
            {
                if (o is T) return (T)o;
                o = VisualTreeHelper.GetParent(o);
            }
            return null;
        }

        /// <summary>层级按钮条：元素大纲页与属性编辑页共用，避免"层级"只在另一个 Tab 里找不到。</summary>
        private StackPanel BuildLayerBar()
        {
            StackPanel bar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(8, 6, 8, 8)
            };
            bar.Children.Add(LayerButton("置顶", ElementZOrderAction.BringToFront));
            bar.Children.Add(LayerButton("上移", ElementZOrderAction.BringForward));
            bar.Children.Add(LayerButton("下移", ElementZOrderAction.SendBackward));
            bar.Children.Add(LayerButton("置底", ElementZOrderAction.SendToBack));
            return bar;
        }

        private Button LayerButton(string text, ElementZOrderAction action)
        {
            return StudioUi.SmallButton(text, delegate(object s, RoutedEventArgs e)
            {
                if (_selected == null) return;
                _canvas.ChangeZOrder(_selected.Id, action);
                RefreshOutline();
            }, 48);
        }

        private void RefreshOutline()
        {
            _outline.Items.Clear();
            if (_vm.CurrentPage == null) { _outlineCount.Text = ""; return; }
            // 大纲自顶向下：列表末尾的元素是顶层（后放的覆盖先放的），与画布 ZIndex 一致。
            int i = _vm.CurrentPage.Elements.Count;
            for (int n = _vm.CurrentPage.Elements.Count - 1; n >= 0; n--)
            {
                PageElement e = _vm.CurrentPage.Elements[n];
                ListBoxItem item = new ListBoxItem();
                string name = string.IsNullOrEmpty(e.Id) ? e.Type : e.Id;
                item.Content = "T" + i.ToString("D2") + "   " + name + "  (" + e.Type + ")";
                item.Tag = e;
                item.Padding = new Thickness(10, 5, 8, 5);
                item.FontSize = 11;
                item.BorderBrush = StudioUi.B(StudioUi.Line);
                item.BorderThickness = new Thickness(0, 0, 0, 1);
                item.Resources.Add(SystemColors.HighlightBrushKey, StudioUi.B(StudioUi.PageHead));
                _outline.Items.Add(item);
                i--;
            }
            _outlineCount.Text = _vm.CurrentPage.Elements.Count + " 个元素（上方 = 顶层）";
            SyncOutlineSelection();
        }

        private void SyncOutlineSelection()
        {
            if (_selected == null) return;
            _outline.SelectionChanged -= OnOutlineSelect;
            foreach (object o in _outline.Items)
            {
                ListBoxItem item = o as ListBoxItem;
                PageElement el = item == null ? null : item.Tag as PageElement;
                if (el != null && ReferenceEquals(el, _selected)) { _outline.SelectedItem = item; break; }
            }
            _outline.SelectionChanged += OnOutlineSelect;
        }

        private void OnOutlineSelect(object sender, SelectionChangedEventArgs e)
        {
            ListBoxItem item = _outline.SelectedItem as ListBoxItem;
            PageElement el = item == null ? null : item.Tag as PageElement;
            if (el != null) _canvas.SelectById(el.Id);
        }

        private void OnCanvasSelection()
        {
            PageElement incoming = _canvas.SelectedElement;
            // U28：选中未变且用户正在属性面板输入时不重建表单。
            // BuildProps 会 Clear() 掉 _props.Children 并新建所有 TextBox——若在打字间隙被
            // 一次冗余的 SelectionChanged 触发，当前输入框会被销毁 → 失焦、复制粘贴失效。
            if (ReferenceEquals(incoming, _selected) && _props.IsKeyboardFocusWithin)
            {
                SyncOutlineSelection();
                return;
            }
            _selected = incoming;
            BuildProps();
            SyncOutlineSelection();
        }

        private void BuildProps()
        {
            _rebuilding = true;
            _props.Children.Clear();
            _fields.Clear();
            _numberFields.Clear();
            _checks.Clear();
            _combos.Clear();
            _lastSet.Clear();
            if (_selected == null)
            {
                _props.Children.Add(StudioUi.Hint("在画布中选中一个元素，或点击上方“元素大纲”中的条目，即可在此编辑属性。"));
            }
            else
            {
                _props.Children.Add(new TextBlock
                {
                    Text = "选中元素  ·  " + _selected.Type,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 12,
                    Foreground = StudioUi.B(StudioUi.Ink),
                    Margin = new Thickness(0, 2, 0, 2)
                });

                // 层级入口与「元素大纲」页同源：在属性编辑页也能直接置顶/上移/下移/置底。
                _props.Children.Add(StudioUi.SectionTitle("层级"));
                _props.Children.Add(BuildLayerBar());

                _props.Children.Add(StudioUi.SectionTitle("基本信息"));
                AddField("Id", "标识", _selected.Id, false);
                AddField("Type", "类型", _selected.Type, false);
                AddCheckField("IsEnabled", "启用", _selected.IsEnabled);
                AddCheckField("IsVisible", "可见", _selected.IsVisible);

                _props.Children.Add(StudioUi.SectionTitle("位置与尺寸"));
                AddField("X", "X 坐标", _selected.X.ToString(), true);
                AddField("Y", "Y 坐标", _selected.Y.ToString(), true);
                AddField("Width", "宽度", _selected.Width.ToString(), true);
                AddField("Height", "高度", _selected.Height.ToString(), true);

                // 按钮动作 = 导航 6 项 + 能力库 17 项（声明式，零代码执行；Lua 已搁置）。
                if (string.Equals(_selected.Type, ElementTypes.Button, StringComparison.OrdinalIgnoreCase))
                {
                    List<string[]> choices = new List<string[]>
                    {
                        new string[] { "", "普通按钮" },
                        new string[] { "next", "下一步（末页才安装）" },
                        new string[] { "install", "立即安装（装完继续后面页）" },
                        new string[] { "back", "上一步" },
                        new string[] { "cancel", "取消安装" },
                        new string[] { "finish", "完成 / 关闭安装器" },
                        new string[] { "browse", "浏览安装目录" }
                    };
                    foreach (CapabilityInfo cap in CapabilityCatalog.All())
                        choices.Add(new string[]
                        {
                            "capability:" + cap.Kind,
                            "能力 · " + cap.Name + "（" + cap.Risk + "）"
                        });
                    AddVariantSection("按钮动作 / 能力库", "点击后",
                        "「下一步」普通翻页（仅末页触发安装）；「立即安装」在当前页开始安装、装完自动继续后面的配置/完成页；能力=点击时把声明式动作加入队列，安装阶段统一执行。",
                        choices.ToArray());
                }
                if (string.Equals(_selected.Type, ElementTypes.ComboBox, StringComparison.OrdinalIgnoreCase))
                    AddVariantSection("组合框用途", "用途",
                        "语言=列出工程「多语言」页配置的语种，切换即时生效；留空为普通下拉。",
                        new string[][]
                        {
                            new string[] { "", "普通下拉框" },
                            new string[] { "language", "语言选择（支持语种由工程配置）" }
                        });

                bool hasContentData = ControlPropertyCatalog.ShowText(_selected.Type) ||
                                      ControlPropertyCatalog.ShowBinding(_selected.Type) ||
                                      ControlPropertyCatalog.ShowWriteVar(_selected.Type) ||
                                      ControlPropertyCatalog.ShowVariant(_selected.Type);
                if (hasContentData)
                {
                    _props.Children.Add(StudioUi.SectionTitle("内容与数据"));
                    if (ControlPropertyCatalog.ShowText(_selected.Type))
                        AddField("Text", "文本", _selected.Text, false);
                    if (ControlPropertyCatalog.ShowBinding(_selected.Type))
                        AddField("Binding", "绑定变量", _selected.Binding, false, FieldKind.VariableExpression);
                    bool isCapabilityButton = _selected.Type == ElementTypes.Button &&
                        (_selected.Variant ?? string.Empty).StartsWith("capability:", StringComparison.OrdinalIgnoreCase);
                    if (ControlPropertyCatalog.ShowWriteVar(_selected.Type))
                        AddField("WriteVar", isCapabilityButton ? "能力参数(JSON)" : "回写变量", _selected.WriteVar, false,
                            isCapabilityButton ? FieldKind.Text : FieldKind.VariableName);
                    bool variantHasDropdown =
                        string.Equals(_selected.Type, ElementTypes.Button, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(_selected.Type, ElementTypes.ComboBox, StringComparison.OrdinalIgnoreCase);
                    if (ControlPropertyCatalog.ShowVariant(_selected.Type) && !variantHasDropdown)
                        AddField("Variant", "变体（按钮动作）", _selected.Variant, false);
                    AddField("ToolTip", "提示", _selected.ToolTip, false);
                    _props.Children.Add(StudioUi.Hint("绑定=上下文→界面（{变量名}）；回写=界面→上下文（如 InstallPath/LicenseAccepted）。按钮动作见上方下拉，对应 Variant 字段。"));
                }
                else
                {
                    AddField("ToolTip", "提示", _selected.ToolTip, false);
                }

                bool showStyle = ControlPropertyCatalog.ShowStyle(_selected.Type) || ControlPropertyCatalog.ShowCorner(_selected.Type);
                if (showStyle)
                {
                    _props.Children.Add(StudioUi.SectionTitle("样式覆盖（留空沿用主题）"));
                    if (ControlPropertyCatalog.ShowCorner(_selected.Type))
                        AddField("CornerRadius", "圆角", _selected.CornerRadius, false);
                    if (ControlPropertyCatalog.ShowStyle(_selected.Type))
                    {
                        AddField("FontSize", "字号", _selected.FontSize, false);
                        AddField("FontWeight", "字重", _selected.FontWeight, false);
                        AddField("Background", "背景色", _selected.Background, false, FieldKind.Color);
                        AddField("Foreground", "文字色", _selected.Foreground, false, FieldKind.Color);
                        AddField("BorderBrush", "边框色", _selected.BorderBrush, false, FieldKind.Color);
                        AddField("BorderThickness", "边框粗细", _selected.BorderThickness, false);
                        AddField("Padding", "内边距", _selected.Padding, false);
                    }
                    _props.Children.Add(StudioUi.Hint("只显示当前控件真实支持的属性；颜色填 #RRGGBB 或颜色名；粗细/内边距填 1、2 或 4 个逗号分隔数值。"));
                }

                // ---- 通用属性（按控件类型过滤：面板可见 == ScBuilder 真实消费）----
                foreach (string group in PropertySchema.Groups)
                {
                    List<PropDef> defs = new List<PropDef>();
                    foreach (PropDef def in PropertySchema.OfElementType(_selected.Type))
                        if (string.Equals(def.Group, group, StringComparison.OrdinalIgnoreCase)) defs.Add(def);
                    if (defs.Count == 0) continue;
                    _props.Children.Add(StudioUi.SectionTitle(group + "（高级）"));
                    foreach (PropDef def in defs)
                        AddField("prop:" + def.Key, def.Label, _selected.GetProp(def.Key, def.Default), false, def.EditorKind, def.Choices);
                    _props.Children.Add(StudioUi.Hint("只显示当前控件真实支持的属性；留空=沿用主题/默认。所有属性随工程保存，改完即时重绘。"));
                }
            }

            // 主题独立成 Tab，不再塞进属性表单末尾；每次重建属性时同步其控件值
            _themeHost.Content = BuildThemeSection();
            _rebuilding = false;
        }

        /// <summary>
        /// Variant 的可见配置入口（按钮动作 / 组合框用途共用）：把魔法字符串映射成中文下拉，
        /// 选中即写回模型并刷新画布。原来只有一个裸"变体"文本框，用户根本不知道功能从哪配。
        /// </summary>
        private void AddVariantSection(string title, string rowLabel, string hint, string[][] choices)
        {
            _props.Children.Add(StudioUi.SectionTitle(title));
            ComboBox cb = new ComboBox { Height = StudioUi.ButtonHeight, FontSize = StudioUi.ButtonFontSize, Margin = new Thickness(0, 0, 0, 4) };
            // Tag 为写回 Variant 的真实值（与 ScBuilder 的识别值一致）
            foreach (string[] choice in choices)
                cb.Items.Add(new ComboBoxItem { Content = choice[1], Tag = choice[0] });
            string current = (_selected.Variant ?? string.Empty).Trim();
            bool matched = false;
            foreach (ComboBoxItem item in cb.Items)
            {
                if (string.Equals((string)item.Tag, current, StringComparison.OrdinalIgnoreCase))
                { cb.SelectedItem = item; matched = true; break; }
            }
            if (!matched) cb.SelectedIndex = 0;
            cb.SelectionChanged += delegate(object s, SelectionChangedEventArgs e)
            {
                if (_rebuilding || _selected == null) return;
                ComboBoxItem item = cb.SelectedItem as ComboBoxItem;
                if (item == null) return;
                string variant = (string)item.Tag ?? string.Empty;
                if (string.Equals(variant, _selected.Variant ?? string.Empty, StringComparison.Ordinal)) return;
                _vm.Execute(new SetPropertyCommand(_selected, "Variant", variant));
                SetTextIfChanged("Variant", variant);
                _canvas.RequestRender();
            };
            _props.Children.Add(StudioUi.FieldRow(rowLabel, cb));
            _props.Children.Add(StudioUi.Hint(hint));
        }

        private void AddField(string key, string label, string value, bool numeric, FieldKind kind = FieldKind.Text,
            string[] choices = null)
        {
            if (kind == FieldKind.Bool)
            {
                bool bv;
                bool.TryParse(value, out bv);
                AddCheckField(key, label, bv);
                return;
            }
            if (kind == FieldKind.Combo)
            {
                AddComboField(key, label, value, choices);
                return;
            }
            if (numeric)
            {
                double initial;
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out initial)) initial = 0;
                NumberBox nb = new NumberBox(initial, key == "Width" || key == "Height" ? 16 : -100000, 100000,
                    key == "X" || key == "Y" ? 1 : 1);
                nb.ValueChanged += delegate(object s, NumberBoxValueEventArgs e)
                {
                    if (_rebuilding || _selected == null) return;
                    SetNumeric(key, e.Value);
                    _canvas.RequestRender();
                };
                _numberFields[key] = nb;
                _props.Children.Add(StudioUi.FieldRow(label, nb));
                return;
            }
            TextBox tb = StudioUi.Input(value);
            _lastSet[key] = value ?? string.Empty;
            tb.TextChanged += delegate(object s, TextChangedEventArgs e) { OnFieldChanged(key, tb.Text); };
            _fields[key] = tb;
            UIElement editor = tb;
            if (kind == FieldKind.Color) editor = StudioFieldEditors.Color(tb);
            else if (kind == FieldKind.VariableName || kind == FieldKind.VariableExpression)
                editor = StudioFieldEditors.Variable(tb, VariableCatalog.Names(_vm.Project), kind == FieldKind.VariableExpression);
            else if (kind == FieldKind.PathFile) editor = StudioFieldEditors.BrowseFile(tb, "选择文件", "所有文件 (*.*)|*.*");
            else if (kind == FieldKind.PathFolder) editor = StudioFieldEditors.BrowseFolder(tb, "选择文件夹");
            else if (kind == FieldKind.ResourceKey) editor = StudioFieldEditors.Resource(tb, _vm.Project == null ? null : _vm.Project.Resources);
            _props.Children.Add(StudioUi.FieldRow(label, editor));
        }

        /// <summary>
        /// U27-4：固定枚举属性下拉。ComboBoxItem.Tag 存真实写回值（与运行时消费值一致），
        /// 首项空串表示“默认/沿用主题”。值相等守卫避免重建与延迟事件造成无限泵。
        /// </summary>
        private void AddComboField(string key, string label, string value, string[] choices)
        {
            ComboBox cb = new ComboBox
            {
                Height = StudioUi.ButtonHeight,
                FontSize = StudioUi.ButtonFontSize,
                Margin = new Thickness(0, 0, 0, 4)
            };
            string[] values = choices == null ? new string[0] : choices;
            foreach (string option in values)
                cb.Items.Add(new ComboBoxItem { Content = string.IsNullOrEmpty(option) ? "（默认）" : option, Tag = option ?? string.Empty });
            string current = value ?? string.Empty;
            bool matched = false;
            foreach (ComboBoxItem item in cb.Items)
            {
                if (string.Equals((string)item.Tag, current, StringComparison.OrdinalIgnoreCase))
                { cb.SelectedItem = item; matched = true; break; }
            }
            if (!matched && cb.Items.Count > 0) cb.SelectedIndex = 0;
            _lastSet[key] = matched ? current : string.Empty;
            _combos[key] = cb;
            cb.SelectionChanged += delegate(object s, SelectionChangedEventArgs e)
            {
                if (_rebuilding || _selected == null) return;
                ComboBoxItem item = cb.SelectedItem as ComboBoxItem;
                if (item == null) return;
                string chosen = (string)item.Tag ?? string.Empty;
                if (string.Equals(chosen, _lastSet[key], StringComparison.Ordinal)) return;
                _vm.Execute(new SetPropertyCommand(_selected, key, chosen));
                _lastSet[key] = chosen;
                _canvas.RequestRender();
            };
            _props.Children.Add(StudioUi.FieldRow(label, cb));
        }

        /// <summary>bool 字段勾选框：值相等守卫同样必须（CheckBox 事件经 Dispatcher 延迟抛出）。</summary>
        private void AddCheckField(string key, string label, bool value)
        {
            CheckBox cb = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 2, 0, 2) };
            cb.Checked += delegate(object s, RoutedEventArgs e) { OnCheckChanged(key, true); };
            cb.Unchecked += delegate(object s, RoutedEventArgs e) { OnCheckChanged(key, false); };
            _lastSet[key] = value ? "true" : "false";
            _checks[key] = cb;
            _props.Children.Add(cb);
        }

        private void OnCheckChanged(string key, bool value)
        {
            if (_rebuilding || _selected == null) return;
            bool current = string.Equals(_lastSet[key], "true", StringComparison.Ordinal);
            if (current == value) return;
            _vm.Execute(new SetPropertyCommand(_selected, key, value ? "true" : "false"));
            _lastSet[key] = value ? "true" : "false";
            _canvas.RequestRender();
        }

        private void OnFieldChanged(string key, string text)
        {
            if (_rebuilding || _selected == null) return;
            if (string.Equals(_lastSet[key], text, StringComparison.Ordinal)) return; // 值相等守卫
            if (key == "X" || key == "Y" || key == "Width" || key == "Height") return;
            _vm.Execute(new SetPropertyCommand(_selected, key, text));
            _lastSet[key] = text;
            _canvas.RequestRender();
        }

        private void SetNumeric(string key, double v)
        {
            double nx = _selected.X, ny = _selected.Y, nw = _selected.Width, nh = _selected.Height;
            if (key == "X") nx = v; else if (key == "Y") ny = v;
            else if (key == "Width") nw = Math.Max(16, v); else if (key == "Height") nh = Math.Max(16, v);
            _vm.Execute(new ResizeElementCommand(_selected, nx, ny, nw, nh));
        }

        private void RefreshValues()
        {
            if (_selected == null) return;
            SetNumberIfChanged("X", _selected.X);
            SetNumberIfChanged("Y", _selected.Y);
            SetNumberIfChanged("Width", _selected.Width);
            SetNumberIfChanged("Height", _selected.Height);
        }

        private void SetNumberIfChanged(string key, double v)
        {
            NumberBox nb;
            if (_numberFields.TryGetValue(key, out nb) && Math.Abs(nb.Value - v) > 0.001) nb.SetValueSilently(v);
        }

        private void SetTextIfChanged(string key, string v)
        {
            TextBox tb;
            if (_fields.TryGetValue(key, out tb) && !string.Equals(tb.Text, v, StringComparison.Ordinal)) tb.Text = v;
            _lastSet[key] = v;
        }

        private StackPanel BuildThemeSection()
        {
            StackPanel s = new StackPanel();
            s.Children.Add(StudioUi.SectionTitle("主题（24 Token）"));
            ComboBox cb = new ComboBox { Height = 24, FontSize = 11 };
            foreach (string name in BuiltInThemes.AllNames()) cb.Items.Add(name);
            cb.SelectedItem = _vm.Project != null ? _vm.Project.ThemeName : "Light";
            cb.SelectionChanged += delegate(object o, SelectionChangedEventArgs args)
            {
                string name = cb.SelectedItem as string;
                if (name == null) return;
                if (_vm.Project != null) _vm.Project.ThemeName = name;
                if (ThemeChanged != null) ThemeChanged(this, EventArgs.Empty);
            };
            s.Children.Add(StudioUi.FieldRow("预设", cb));
            s.Children.Add(StudioUi.Hint("预设即全部 24 token 的一组取值；高级 token 编辑见后续版本。"));
            return s;
        }
    }
}
