using System;
using System.Collections.Generic;

namespace SetupCraft.Core.Model
{
    /// <summary>
    /// 元素类型白名单（O44：12 控件 + 布局容器 + 内容元素）。
    /// 字符串常量而非 enum：便于 JSON 描述与构建期/运行期双重校验。
    /// 只允许这里列出的字面量，白名单外的类型在构建期与运行期都必须被拒绝。
    /// </summary>
    public static class ElementTypes
    {
        // ---- 12 自建控件 ----
        public const string Button = "ScButton";
        public const string ToggleButton = "ScToggleButton";
        public const string CheckBox = "ScCheckBox";
        public const string RadioButton = "ScRadioButton";
        public const string TextBox = "ScTextBox";
        public const string PasswordBox = "ScPasswordBox";
        public const string ComboBox = "ScComboBox";
        public const string ListBox = "ScListBox";
        public const string ProgressBar = "ScProgressBar";
        public const string ScrollBar = "ScScrollBar";
        public const string ProgressRing = "ScProgressRing";
        public const string ToolTipHost = "ScToolTip";

        // ---- 布局容器 ----
        public const string Grid = "Grid";
        public const string StackPanel = "StackPanel";
        public const string DockPanel = "DockPanel";
        public const string WrapPanel = "WrapPanel";
        public const string Canvas = "Canvas";
        public const string ScrollViewer = "ScrollViewer";
        public const string UniformGrid = "UniformGrid";

        // ---- 内容/文本基元 ----
        public const string Label = "ScLabel";
        public const string Card = "ScCard";
        public const string Hyperlink = "ScHyperlink";
        public const string Image = "Image";
        public const string Border = "Border";

        // ---- 扩展控件（2026-11-19：全部映射到 WPF 原生，零新依赖）----
        public const string TextBlock = "ScTextBlock";       // 轻量只读文本
        public const string Separator = "ScSeparator";       // 分隔线
        public const string Slider = "ScSlider";             // 滑块（回写数值）
        public const string NumberBox = "ScNumberBox";       // 数字输入（回写数值）
        public const string DatePicker = "ScDatePicker";     // 日期选择
        public const string Expander = "ScExpander";         // 可折叠分组
        public const string GroupBox = "ScGroupBox";         // 带标题分组
        public const string TabControl = "ScTabControl";     // 页签容器
        public const string Calendar = "ScCalendar";         // 日历
        public const string RichTextBox = "ScRichTextBox";   // 多行富文本
        public const string ToggleSwitch = "ScToggleSwitch"; // 开关
        public const string HyperlinkButton = "ScHyperlinkButton"; // 超链接按钮
        public const string FolderPicker = "ScFolderPicker";   // 目录选择（文本框 + 树形浏览，Issue #13）

        private static readonly HashSet<string> _all = new HashSet<string>(StringComparer.Ordinal)
        {
            Button, ToggleButton, CheckBox, RadioButton, TextBox, PasswordBox,
            ComboBox, ListBox, ProgressBar, ScrollBar, ProgressRing, ToolTipHost,
            Grid, StackPanel, DockPanel, WrapPanel, Canvas, ScrollViewer, UniformGrid,
            Label, Card, Hyperlink, Image, Border,
            TextBlock, Separator, Slider, NumberBox, DatePicker, Expander, GroupBox,
            TabControl, Calendar, RichTextBox, ToggleSwitch, HyperlinkButton, FolderPicker
        };

        /// <summary>白名单判定（O44 运行期拒绝）。</summary>
        public static bool IsAllowed(string type)
        {
            return !string.IsNullOrEmpty(type) && _all.Contains(type);
        }

        /// <summary>是否为 12 个自建控件之一（用于样式选择器校验）。</summary>
        public static bool IsScControl(string type)
        {
            return !string.IsNullOrEmpty(type) &&
                   (type.StartsWith("Sc", StringComparison.Ordinal) && type != "ScrollViewer");
        }
    }
}
