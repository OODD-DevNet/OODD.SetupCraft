using System;
using System.Collections.Generic;
using SetupCraft.Core.Model;

namespace SetupCraft.Studio.Panels
{
    public enum FieldKind { Text, Color, VariableName, VariableExpression, PathFile, PathFolder, ResourceKey, Combo, Bool }

    /// <summary>
    /// 控件通用属性 schema：每个条目 = 分组 / prop 键 / 中文标签 / 默认值 / 提示。
    /// 全部落到 PageElement.Props（prop:&lt;key&gt;），加属性只改这张表，零模型/持久化改动。
    /// 值语义：空串=沿用主题/默认；颜色 #RRGGBB；长度数值（DIP）；枚举见提示。
    /// </summary>
    public sealed class PropDef
    {
        public string Group { get; set; }
        public string Key { get; set; }
        public string Label { get; set; }
        public string Default { get; set; }
        public string Hint { get; set; }
        public FieldKind EditorKind { get; set; }
        public string[] Choices { get; set; }

        public PropDef(string group, string key, string label, string def, string hint)
        {
            Group = group; Key = key; Label = label; Default = def ?? string.Empty; Hint = hint ?? string.Empty;
            EditorKind = FieldKind.Text; Choices = null;
        }

        public PropDef(string group, string key, string label, string def, string hint, FieldKind editorKind)
            : this(group, key, label, def, hint)
        {
            EditorKind = editorKind;
        }
    }

    public static class PropertySchema
    {
        // 分组顺序（属性面板按此顺序渲染分区）
        public static readonly string[] Groups = new string[]
        {
            "布局与对齐", "文本与字体", "颜色", "边框与阴影", "行为与交互", "数据与绑定", "图片资源", "高级 / 可见性"
        };

        private static readonly List<PropDef> _all = new List<PropDef>
        {
            // ---- 布局与对齐 ----
            new PropDef("布局与对齐", "Margin", "外边距", "", "1/2/4 个逗号分隔数值，如 8 或 8,4,8,4"),
            new PropDef("布局与对齐", "HorizontalAlignment", "水平对齐", "", "Left/Center/Right/Stretch", FieldKind.Combo)
                { Choices = new string[] { "", "Left", "Center", "Right", "Stretch" } },
            new PropDef("布局与对齐", "VerticalAlignment", "垂直对齐", "", "Top/Center/Bottom/Stretch", FieldKind.Combo)
                { Choices = new string[] { "", "Top", "Center", "Bottom", "Stretch" } },
            new PropDef("布局与对齐", "HorizontalContentAlignment", "内容水平对齐", "", "Left/Center/Right/Stretch", FieldKind.Combo)
                { Choices = new string[] { "", "Left", "Center", "Right", "Stretch" } },
            new PropDef("布局与对齐", "VerticalContentAlignment", "内容垂直对齐", "", "Top/Center/Bottom/Stretch", FieldKind.Combo)
                { Choices = new string[] { "", "Top", "Center", "Bottom", "Stretch" } },
            new PropDef("布局与对齐", "MinWidth", "最小宽度", "", "DIP 数值"),
            new PropDef("布局与对齐", "MinHeight", "最小高度", "", "DIP 数值"),
            new PropDef("布局与对齐", "MaxWidth", "最大宽度", "", "DIP 数值"),
            new PropDef("布局与对齐", "MaxHeight", "最大高度", "", "DIP 数值"),

            // ---- 文本与字体 ----
            new PropDef("文本与字体", "FontFamily", "字体", "", "如 Microsoft YaHei / Consolas"),
            new PropDef("文本与字体", "FontStyle", "字体样式", "", "Normal/Italic/Oblique", FieldKind.Combo)
                { Choices = new string[] { "", "Normal", "Italic", "Oblique" } },
            new PropDef("文本与字体", "TextAlignment", "文本对齐", "", "Left/Center/Right/Justify", FieldKind.Combo)
                { Choices = new string[] { "", "Left", "Center", "Right", "Justify" } },
            new PropDef("文本与字体", "TextWrapping", "文本换行", "", "NoWrap/Wrap/WrapWithOverflow", FieldKind.Combo)
                { Choices = new string[] { "", "NoWrap", "Wrap", "WrapWithOverflow" } },
            new PropDef("文本与字体", "LineHeight", "行高", "", "DIP 数值"),
            new PropDef("文本与字体", "CharacterSpacing", "字间距", "", "DIP 数值"),

            // ---- 颜色 ----
            new PropDef("颜色", "HoverBackground", "悬停背景", "", "#RRGGBB 或颜色名") { EditorKind = FieldKind.Color },
            new PropDef("颜色", "HoverForeground", "悬停文字色", "", "#RRGGBB 或颜色名") { EditorKind = FieldKind.Color },
            new PropDef("颜色", "SelectionBrush", "选中色", "", "#RRGGBB 或颜色名，列表/文本选中") { EditorKind = FieldKind.Color },
            new PropDef("颜色", "CaretBrush", "光标色", "", "#RRGGBB 或颜色名，输入框光标") { EditorKind = FieldKind.Color },

            // ---- 边框与阴影 ----
            new PropDef("边框与阴影", "Opacity", "不透明度", "", "0~1，如 0.8"),

            // ---- 行为与交互 ----
            new PropDef("行为与交互", "IsReadOnly", "只读", "", "输入框不可编辑", FieldKind.Bool),
            new PropDef("行为与交互", "IsTabStop", "参与 Tab 导航", "", "", FieldKind.Bool),
            new PropDef("行为与交互", "TabIndex", "Tab 顺序", "", "整数"),
            new PropDef("行为与交互", "MaxLength", "最大字符数", "", "整数，0=不限"),
            new PropDef("行为与交互", "AcceptsReturn", "允许多行", "", "输入框回车换行", FieldKind.Bool),
            new PropDef("行为与交互", "PasswordChar", "密码掩码字符", "", "单字符，如 *"),
            new PropDef("行为与交互", "Minimum", "最小值", "", "数值，滑块/数字框"),
            new PropDef("行为与交互", "Maximum", "最大值", "", "数值，滑块/数字框"),
            new PropDef("行为与交互", "Interval", "步长", "", "数值，滑块"),
            new PropDef("行为与交互", "IsChecked", "默认勾选", "", "复选/开关", FieldKind.Bool),
            new PropDef("行为与交互", "SelectedIndex", "默认选中项", "", "整数，列表/下拉"),

            // ---- 数据与绑定 ----
            new PropDef("数据与绑定", "ItemsSource", "列表项来源", "", "分号分隔的候选项（作用于下拉/列表；E3 已实现）"),

            // ---- 图片资源（只对 Image 暴露，运行时 ScBuilder 真实消费）----
            new PropDef("图片资源", "Source", "图片来源", "", "从工程资源库选择；也可填 data URI 或本地文件路径", FieldKind.ResourceKey),
            new PropDef("图片资源", "Stretch", "拉伸方式", "Uniform", "None / Fill / Uniform / UniformToFill", FieldKind.Combo)
                { Choices = new string[] { "", "None", "Fill", "Uniform", "UniformToFill" } },
            new PropDef("图片资源", "StretchDirection", "拉伸方向", "Both", "Both / OnlyUp / OnlyDown", FieldKind.Combo)
                { Choices = new string[] { "", "Both", "OnlyUp", "OnlyDown" } },

            // ---- 高级 / 可见性 ----
            new PropDef("高级 / 可见性", "ZIndex", "层级", "", "整数，越大越靠前"),
            new PropDef("高级 / 可见性", "Tag", "自定义标记", "", "任意文本，供 Lua/能力读取"),
            new PropDef("高级 / 可见性", "AutomationId", "自动化标识", "", "UIA 自动化标识")
        };

        public static IEnumerable<PropDef> All() { return _all; }

        public static IEnumerable<PropDef> OfGroup(string group)
        {
            foreach (PropDef d in _all)
                if (string.Equals(d.Group, group, StringComparison.OrdinalIgnoreCase)) yield return d;
        }

        /// <summary>按控件类型返回“面板显示且运行时消费”的属性，避免图片控件显示文本框属性。</summary>
        public static IEnumerable<PropDef> OfElementType(string elementType)
        {
            string[] allowed = ControlPropertyCatalog.PropKeysFor(elementType);
            foreach (PropDef d in _all)
                if (Array.IndexOf(allowed, d.Key) >= 0) yield return d;
        }
    }
}
