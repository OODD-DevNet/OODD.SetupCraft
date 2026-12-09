using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SetupCraft.Core.Model;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 右栏上：控件白名单箱（O44）。分组 + 两列网格 + 搜索过滤 + 最近使用 + 拖放。
    /// 点击/拖放到画布都走同一 OnAdd 入口（拖放落点由画布通过 Drop 事件传入设计坐标）。
    /// </summary>
    public sealed class ToolboxPanel : UserControl
    {
        private readonly StudioViewModel _vm;
        private TextBox _search;
        private StackPanel _body;
        private static readonly List<string> _recent = new List<string>(); // 进程级最近使用（会话内）
        /// <summary>画布拖放的显式数据格式，避免只依赖 DataFormats.StringFormat 的隐式转换。</summary>
        public const string StudioDragFormat = "SetupCraft.ElementType";

        private static readonly string[] Common = new string[]
        {
            ElementTypes.Label, ElementTypes.TextBlock, ElementTypes.Button, ElementTypes.TextBox,
            ElementTypes.NumberBox, ElementTypes.CheckBox, ElementTypes.RadioButton,
            ElementTypes.ToggleSwitch, ElementTypes.ComboBox
        };
        private static readonly string[] Inputs = new string[]
        {
            ElementTypes.PasswordBox, ElementTypes.ToggleButton, ElementTypes.Slider,
            ElementTypes.DatePicker, ElementTypes.Calendar, ElementTypes.ListBox,
            ElementTypes.RichTextBox, ElementTypes.HyperlinkButton, ElementTypes.Image,
            ElementTypes.FolderPicker
        };
        private static readonly string[] Containers = new string[]
        {
            ElementTypes.Card, ElementTypes.Grid, ElementTypes.StackPanel, ElementTypes.DockPanel,
            ElementTypes.WrapPanel, ElementTypes.Canvas, ElementTypes.ScrollViewer,
            ElementTypes.UniformGrid, ElementTypes.GroupBox, ElementTypes.Expander,
            ElementTypes.TabControl
        };
        private static readonly string[] Advanced = new string[]
        {
            ElementTypes.ProgressBar, ElementTypes.ProgressRing, ElementTypes.ScrollBar,
            ElementTypes.ToolTipHost, ElementTypes.Border, ElementTypes.Hyperlink,
            ElementTypes.Separator
        };

        public ToolboxPanel(StudioViewModel vm)
        {
            _vm = vm;
            DockPanel root = new DockPanel { Background = Brushes.White };
            Border header = StudioUi.PanelHeader("控件箱", StudioUi.PageHead, "点击添加 / 拖到画布");
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            _search = StudioUi.Input("");
            _search.Margin = new Thickness(10, 8, 10, 4);
            _search.ToolTip = "搜索控件（名称或类型）";
            _search.TextChanged += delegate(object s, TextChangedEventArgs e) { Rebuild(); };
            DockPanel.SetDock(_search, Dock.Top);
            root.Children.Add(_search);

            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _body = new StackPanel { Margin = new Thickness(10, 4, 10, 10) };
            sv.Content = _body;
            root.Children.Add(sv);
            Content = root;
            Rebuild();
        }

        private void Rebuild()
        {
            _body.Children.Clear();
            string q = (_search == null ? string.Empty : _search.Text ?? string.Empty).Trim();
            if (_recent.Count > 0 && string.IsNullOrEmpty(q))
                AddGroup(_body, "最近使用", _recent.ToArray(), true);
            AddGroupFiltered(_body, "常用", Common, q);
            AddGroupFiltered(_body, "输入", Inputs, q);
            AddGroupFiltered(_body, "容器", Containers, q);
            AddGroupFiltered(_body, "高级", Advanced, q);
            if (_body.Children.Count == 0)
                _body.Children.Add(StudioUi.Hint("没有匹配的控件"));
        }

        private void AddGroupFiltered(StackPanel body, string name, string[] types, string query)
        {
            List<string> matched = new List<string>();
            foreach (string t in types)
                if (string.IsNullOrEmpty(query) ||
                    DisplayName(t).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    matched.Add(t);
            if (matched.Count > 0) AddGroup(body, name, matched.ToArray(), false);
        }

        private void AddGroup(StackPanel body, string name, string[] types, bool recent)
        {
            body.Children.Add(StudioUi.SectionTitle(name));
            UniformGrid grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 4) };
            foreach (string type in types)
            {
                if (!ElementTypes.IsAllowed(type)) continue;
                Button b = StudioUi.SmallButton(DisplayName(type), null, 0);
                b.Tag = type;
                b.Margin = new Thickness(0, 0, 6, 6);
                b.ToolTip = type + "（点击添加 / 拖到画布）";
                // 点击与拖放共用同一控件：超过 5 DIP 才进入拖放，拖完抑制 Click，
                // 避免"轻轻一拖却同时在默认位置新增一个控件"的双重副作用。
                bool dragged = false;
                Point down = new Point();
                b.PreviewMouseDown += delegate(object s, MouseButtonEventArgs e)
                {
                    if (e.ChangedButton != MouseButton.Left) return;
                    down = e.GetPosition(b);
                    dragged = false;
                };
                b.PreviewMouseMove += delegate(object s, MouseEventArgs e)
                {
                    if (e.LeftButton != MouseButtonState.Pressed || dragged) return;
                    Vector delta = e.GetPosition(b) - down;
                    if (delta.Length < 5) return;
                    string dragType = ((Button)s).Tag as string;
                    if (string.IsNullOrEmpty(dragType)) return;
                    dragged = true;
                    DataObject data = new DataObject();
                    data.SetData(StudioDragFormat, dragType);
                    data.SetData(DataFormats.StringFormat, dragType);
                    DragDrop.DoDragDrop((Button)s, data, DragDropEffects.Copy);
                };
                b.Click += delegate(object s, RoutedEventArgs e)
                {
                    if (dragged) { dragged = false; return; }
                    OnAdd(s, e);
                };
                grid.Children.Add(b);
            }
            body.Children.Add(grid);
        }

        private static string DisplayName(string type)
        {
            switch (type)
            {
                case ElementTypes.Label: return "标签";
                case ElementTypes.Button: return "按钮";
                case ElementTypes.TextBox: return "输入框";
                case ElementTypes.PasswordBox: return "密码框";
                case ElementTypes.CheckBox: return "复选框";
                case ElementTypes.RadioButton: return "单选框";
                case ElementTypes.ToggleButton: return "开关";
                case ElementTypes.ComboBox: return "下拉框";
                case ElementTypes.ListBox: return "列表";
                case ElementTypes.ProgressBar: return "进度条";
                case ElementTypes.ProgressRing: return "等待圈";
                case ElementTypes.Card: return "卡片";
                case ElementTypes.Grid: return "网格";
                case ElementTypes.StackPanel: return "纵向布局";
                case ElementTypes.DockPanel: return "停靠布局";
                case ElementTypes.WrapPanel: return "换行布局";
                case ElementTypes.Canvas: return "绝对画布";
                case ElementTypes.ScrollViewer: return "滚动视图";
                case ElementTypes.UniformGrid: return "均分网格";
                case ElementTypes.Image: return "图片";
                case ElementTypes.ScrollBar: return "滚动条";
                case ElementTypes.ToolTipHost: return "提示文本";
                case ElementTypes.Hyperlink: return "超链接";
                case ElementTypes.Border: return "边框";
                case ElementTypes.TextBlock: return "文本块";
                case ElementTypes.Separator: return "分隔线";
                case ElementTypes.Slider: return "滑块";
                case ElementTypes.NumberBox: return "数字框";
                case ElementTypes.DatePicker: return "日期选择";
                case ElementTypes.Expander: return "折叠面板";
                case ElementTypes.GroupBox: return "分组框";
                case ElementTypes.TabControl: return "页签容器";
                case ElementTypes.Calendar: return "日历";
                case ElementTypes.RichTextBox: return "多行文本";
                case ElementTypes.ToggleSwitch: return "开关";
                case ElementTypes.HyperlinkButton: return "链接按钮";
                case ElementTypes.FolderPicker: return "目录选择";
                default: return type.StartsWith("Sc", StringComparison.Ordinal) ? type.Substring(2) : type;
            }
        }

        private void OnAdd(object sender, RoutedEventArgs e)
        {
            Button b = sender as Button;
            if (b != null) AddElement(b.Tag as string, null);
        }

        /// <summary>添加一个控件。pos 为空时智能落点（网格排布 + 避让已有元素）。</summary>
        public void AddElement(string type, Point? pos)
        {
            if (_vm == null || _vm.Project == null || _vm.CurrentPage == null) return;
            if (!ElementTypes.IsAllowed(type)) return;
            PageElement el = new PageElement();
            el.Id = "el-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            el.Type = type;
            if (pos.HasValue) { el.X = Math.Max(0, pos.Value.X); el.Y = Math.Max(0, pos.Value.Y); }
            else PlaceSmartly(el);
            if (type == ElementTypes.Button || type == ElementTypes.Label || type == ElementTypes.CheckBox ||
                type == ElementTypes.RadioButton || type == ElementTypes.ToggleButton || type == ElementTypes.TextBlock ||
                type == ElementTypes.ToggleSwitch || type == ElementTypes.HyperlinkButton || type == ElementTypes.GroupBox ||
                type == ElementTypes.Expander || type == ElementTypes.TextBox || type == ElementTypes.NumberBox ||
                type == ElementTypes.Hyperlink)
                el.Text = DisplayName(type);
            // 容器类给宽松默认尺寸，避免添加后看不见
            if (type == ElementTypes.Grid || type == ElementTypes.StackPanel || type == ElementTypes.DockPanel ||
                type == ElementTypes.WrapPanel || type == ElementTypes.Canvas || type == ElementTypes.UniformGrid ||
                type == ElementTypes.ScrollViewer || type == ElementTypes.GroupBox || type == ElementTypes.Expander ||
                type == ElementTypes.TabControl)
            { el.Width = 260; el.Height = 160; }
            _vm.Execute(new AddElementCommand(_vm.CurrentPage, el));
            Remember(type);
            Rebuild();
        }

        /// <summary>智能落点：按已有元素数网格推进，并跳过与现有元素重叠的位置。</summary>
        private void PlaceSmartly(PageElement el)
        {
            List<PageElement> items = _vm.CurrentPage.Elements;
            const double cw = 160, ch = 48, left = 56, top = 96, cols = 3;
            int slot = items.Count;
            double x, y;
            for (int guard = 0; guard < 200; guard++)
            {
                x = left + (slot % cols) * cw;
                y = top + (slot / cols) * ch;
                bool free = true;
                foreach (PageElement other in items)
                    if (Math.Abs(other.X - x) < 8 && Math.Abs(other.Y - y) < 8) { free = false; break; }
                if (free) { el.X = x; el.Y = y; return; }
                slot++;
            }
            el.X = left + (slot % cols) * cw;
            el.Y = top + (slot / cols) * ch;
        }

        private static void Remember(string type)
        {
            if (string.IsNullOrEmpty(type)) return;
            _recent.Remove(type);
            _recent.Insert(0, type);
            while (_recent.Count > 6) _recent.RemoveAt(_recent.Count - 1);
        }

        /// <summary>测试入口：最近使用列表快照。</summary>
        public static IList<string> RecentTypes { get { return new List<string>(_recent); } }
        /// <summary>测试入口：中文显示名映射。</summary>
        public static string DisplayNameFor(string type) { return DisplayName(type); }
    }
}
