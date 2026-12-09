using System;
using System.Collections.Generic;
using SetupCraft.Core.Plan;

namespace SetupCraft.Core.Model
{
    /// <summary>
    /// 页面模型 —— PAGES 区段的根（docs/07、ADR-032：区段内全 JSON）。
    /// 纯数据，零 UI 依赖：只描述"长什么样"，绝不描述"装什么"。
    /// 页面根容器为 Canvas（Q35）：所有元素用设计坐标系下的绝对定位。
    /// </summary>
    public sealed class PageModel
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public double DesignWidth { get; set; }
        public double DesignHeight { get; set; }
        public List<PageElement> Elements { get; set; }
        /// <summary>页面进入/离开钩子（独立于安装期生命周期钩子）。</summary>
        public List<PageHook> Hooks { get; set; }
        /// <summary>
        /// U9：页面级事件绑定（pageEntered/pageLeft）——与组件事件同一套 EventBinding 契约，
        /// 由 SetupRuntime 在切页时经统一派发器执行。缺省空；旧工程零回归。
        /// </summary>
        public List<SetupCraft.Core.Events.EventBinding> Events { get; set; }

        public PageModel()
        {
            Id = string.Empty;
            Title = string.Empty;
            DesignWidth = 640;
            DesignHeight = 440;
            Elements = new List<PageElement>();
            Hooks = new List<PageHook>();
            Events = new List<SetupCraft.Core.Events.EventBinding>();
        }
    }

    /// <summary>
    /// 页面中的一个可视元素。Type 必须是白名单内的类型（O44）。
    /// X/Y/Width/Height 为设计坐标（设备无关像素 DIP），等比缩放由宿主负责。
    /// Binding 为绑定表达式（如 "{InstallPath}"），由 IScPageContext 求值。
    /// </summary>
    public sealed class PageElement
    {
        public string Id { get; set; }
        public string Type { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public string Text { get; set; }
        public string Binding { get; set; }
        /// <summary>
        /// 回写变量名：控件值变化（TextBox 输入 / CheckBox 勾选）时把值写入 IScPageContext 的该变量。
        /// 空=不回写。这是"页面→上下文"的数据流出口，与 Binding（上下文→页面）成对。
        /// 遵守显示≠安装纪律：写的是上下文变量，真正的安装动作仍由 MANIFEST 决定。
        /// </summary>
        public string WriteVar { get; set; }
        public string Variant { get; set; }
        public string ToolTip { get; set; }
        public bool IsEnabled { get; set; }
        public bool IsVisible { get; set; }

        // ---- 逐元素样式覆盖（空串=沿用主题，像 WPF 直接改属性一样灵活）----
        /// <summary>圆角：单值或四值逗号分隔，对卡片/边框类元素生效。</summary>
        public string CornerRadius { get; set; }
        public string FontSize { get; set; }
        /// <summary>字重：Normal/Bold/SemiBold/Light。</summary>
        public string FontWeight { get; set; }
        /// <summary>颜色：#RRGGBB / #AARRGGBB / 已知颜色名。</summary>
        public string Background { get; set; }
        public string Foreground { get; set; }
        public string BorderBrush { get; set; }
        /// <summary>边框粗细/内边距：1 个值、2 个值或 4 个逗号分隔值。</summary>
        public string BorderThickness { get; set; }
        public string Padding { get; set; }

        /// <summary>
        /// 通用属性袋：承载任意控件属性（布局/文本/颜色/行为/数据/高级），
        /// 键大小写不敏感，空串=沿用主题。属性面板与两套序列化器统一读写它，
        /// 加新属性无需改模型与持久化，真正做到"属性越多越灵活"。
        /// </summary>
        public Dictionary<string, string> Props { get; set; }

        /// <summary>
        /// U1/U6：组件事件绑定——每个事件节点挂一组可执行动作（lua/cmd/powershell）。
        /// 由 ScBuilder 在组件生命周期时机派发，随工程 JSON 往返（缺省空；旧工程零回归）。
        /// </summary>
        public List<SetupCraft.Core.Events.EventBinding> Events { get; set; }

        public string GetProp(string key, string fallback = "")
        {
            string v;
            return key != null && Props != null && Props.TryGetValue(key, out v) ? (v ?? fallback) : fallback;
        }

        public void SetProp(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return;
            if (Props == null) Props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(value)) Props.Remove(key);
            else Props[key] = value;
        }

        public PageElement()
        {
            Id = string.Empty;
            Type = ElementTypes.Label;
            Text = string.Empty;
            Binding = string.Empty;
            WriteVar = string.Empty;
            Variant = string.Empty;
            ToolTip = string.Empty;
            IsEnabled = true;
            IsVisible = true;
            CornerRadius = string.Empty;
            FontSize = string.Empty;
            FontWeight = string.Empty;
            Background = string.Empty;
            Foreground = string.Empty;
            BorderBrush = string.Empty;
            BorderThickness = string.Empty;
            Padding = string.Empty;
            Width = 120;
            Height = 32;
            Props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Events = new List<SetupCraft.Core.Events.EventBinding>();
        }
    }
}
