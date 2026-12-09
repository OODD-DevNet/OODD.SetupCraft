using System;
using System.Collections.Generic;
using System.Linq;

namespace SetupCraft.Core.Model
{
    /// <summary>
    /// 控件属性契约：同一份表同时驱动 Studio 属性面板可见字段与 ScBuilder 运行时消费字段。
    /// 目标：消灭“图片控件显示文本框属性 / 面板显示但渲染器不读”的假属性。
    /// 只列真实被 ScBuilder 或原生控件消费的 prop:* 键；强类型基础字段由 ShowXxx 判定。
    /// </summary>
    public static class ControlPropertyCatalog
    {
        private static readonly string[] Common =
        {
            "Margin", "HorizontalAlignment", "VerticalAlignment", "ZIndex", "Tag", "AutomationId", "Opacity"
        };

        private static readonly string[] ControlSurface =
        {
            "HorizontalContentAlignment", "VerticalContentAlignment",
            "MinWidth", "MinHeight", "MaxWidth", "MaxHeight",
            "FontFamily", "FontStyle", "TextAlignment", "TextWrapping",
            "LineHeight", "CharacterSpacing",
            "HoverBackground", "HoverForeground", "SelectionBrush", "CaretBrush"
        };

        private static readonly string[] InputBehavior =
        {
            "IsReadOnly", "IsTabStop", "TabIndex", "MaxLength", "AcceptsReturn"
        };

        private static readonly string[] ToggleBehavior = { "IsChecked" };
        private static readonly string[] SelectorBehavior = { "ItemsSource", "SelectedIndex" };
        private static readonly string[] RangeBehavior = { "Minimum", "Maximum", "Interval" };
        private static readonly string[] ImageBehavior = { "Source", "Stretch", "StretchDirection" };
        private static readonly string[] PasswordBehavior = { "PasswordChar" };

        private static readonly HashSet<string> TextTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ElementTypes.Button, ElementTypes.ToggleButton, ElementTypes.CheckBox, ElementTypes.RadioButton,
            ElementTypes.TextBox, ElementTypes.PasswordBox, ElementTypes.ComboBox, ElementTypes.ListBox,
            ElementTypes.Label, ElementTypes.Hyperlink, ElementTypes.TextBlock, ElementTypes.NumberBox,
            ElementTypes.Expander, ElementTypes.GroupBox, ElementTypes.RichTextBox, ElementTypes.ToggleSwitch,
            ElementTypes.HyperlinkButton, ElementTypes.FolderPicker, ElementTypes.ToolTipHost
        };

        private static readonly HashSet<string> BindingTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ElementTypes.TextBox, ElementTypes.PasswordBox, ElementTypes.CheckBox, ElementTypes.ComboBox,
            ElementTypes.ListBox, ElementTypes.ProgressBar, ElementTypes.Label, ElementTypes.Button,
            ElementTypes.Expander, ElementTypes.GroupBox, ElementTypes.ScrollViewer, ElementTypes.TabControl
        };

        private static readonly HashSet<string> WriteVarTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ElementTypes.TextBox, ElementTypes.PasswordBox, ElementTypes.CheckBox, ElementTypes.ComboBox,
            ElementTypes.ListBox, ElementTypes.TabControl
        };

        private static readonly HashSet<string> VariantTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ElementTypes.Button, ElementTypes.ComboBox, ElementTypes.Label, ElementTypes.HyperlinkButton
        };

        private static readonly HashSet<string> StyleTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ElementTypes.Button, ElementTypes.ToggleButton, ElementTypes.CheckBox, ElementTypes.RadioButton,
            ElementTypes.TextBox, ElementTypes.PasswordBox, ElementTypes.ComboBox, ElementTypes.ListBox,
            ElementTypes.ProgressBar, ElementTypes.ScrollBar, ElementTypes.ProgressRing, ElementTypes.ToolTipHost,
            ElementTypes.Label, ElementTypes.Hyperlink, ElementTypes.Separator, ElementTypes.Slider,
            ElementTypes.NumberBox, ElementTypes.DatePicker, ElementTypes.Expander, ElementTypes.GroupBox,
            ElementTypes.TabControl, ElementTypes.Calendar, ElementTypes.RichTextBox, ElementTypes.ToggleSwitch,
            ElementTypes.HyperlinkButton, ElementTypes.FolderPicker, ElementTypes.ScrollViewer
        };

        private static readonly HashSet<string> InputTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ElementTypes.TextBox, ElementTypes.NumberBox, ElementTypes.RichTextBox, ElementTypes.FolderPicker
        };

        private static readonly HashSet<string> ToggleTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ElementTypes.ToggleButton, ElementTypes.CheckBox, ElementTypes.RadioButton, ElementTypes.ToggleSwitch
        };

        private static readonly HashSet<string> SelectorTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ElementTypes.ComboBox, ElementTypes.ListBox, ElementTypes.TabControl
        };

        private static readonly HashSet<string> RangeTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ElementTypes.ProgressBar, ElementTypes.ScrollBar, ElementTypes.Slider
        };

        private static readonly HashSet<string> BorderTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ElementTypes.Card, ElementTypes.Border
        };

        public static bool ShowText(string type) { return TextTypes.Contains(type ?? string.Empty); }
        public static bool ShowBinding(string type) { return BindingTypes.Contains(type ?? string.Empty); }
        public static bool ShowWriteVar(string type) { return WriteVarTypes.Contains(type ?? string.Empty); }
        public static bool ShowVariant(string type) { return VariantTypes.Contains(type ?? string.Empty); }
        public static bool ShowStyle(string type) { return StyleTypes.Contains(type ?? string.Empty); }
        public static bool ShowCorner(string type) { return BorderTypes.Contains(type ?? string.Empty); }

        public static string[] PropKeysFor(string type)
        {
            List<string> keys = new List<string>(Common);
            if (StyleTypes.Contains(type ?? string.Empty)) keys.AddRange(ControlSurface);
            if (InputTypes.Contains(type ?? string.Empty)) keys.AddRange(InputBehavior);
            if (string.Equals(ElementTypes.PasswordBox, type, StringComparison.OrdinalIgnoreCase)) keys.AddRange(PasswordBehavior);
            if (ToggleTypes.Contains(type ?? string.Empty)) keys.AddRange(ToggleBehavior);
            if (SelectorTypes.Contains(type ?? string.Empty)) keys.AddRange(SelectorBehavior);
            if (RangeTypes.Contains(type ?? string.Empty)) keys.AddRange(RangeBehavior);
            if (string.Equals(ElementTypes.Image, type, StringComparison.OrdinalIgnoreCase)) keys.AddRange(ImageBehavior);
            return keys.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public static bool AllowsProp(string type, string key)
        {
            return PropKeysFor(type).Contains(key ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        }
    }
}
