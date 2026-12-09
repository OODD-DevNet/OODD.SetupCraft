using System;
using SetupCraft.Core.Context;
using SetupCraft.Core.Model;
using SetupCraft.UI.Abstractions.Theme;

namespace SetupCraft.UI.Abstractions.Contracts
{
    /// <summary>
    /// UI 承载体契约 —— 整个"可换 UI"架构的支点（用户核心诉求）。
    ///
    /// 核心层（Sc.Core / Sc.UI.Abstractions）只认识这个接口，不认识任何具体控件框架。
    /// 要换 WinForm / Avalonia / TTY，只需新写一个实现 IScUiBackend 的程序集：
    ///   - Sc.UI.Wpf       （已实现，本仓库）
    ///   - Sc.UI.WinForms  （未来）
    ///   - Sc.UI.Avalonia  （未来）
    /// 宿主通过一个工厂选中后端，其余代码零改动。
    ///
    /// CreatePage 的语义：把"页面模型 + 数据上下文 + 主题"投影为一个视图句柄。
    /// 页面模型是唯一输入（JSON -> 模型由 Sc.Core 完成），保证不同后端渲染同一份模型。
    /// </summary>
    public interface IScUiBackend
    {
        /// <summary>后端标识，如 "wpf" / "winforms" / "avalonia"。</summary>
        string Id { get; }

        /// <summary>后端是否在本机可用（如 WPF 需 Windows + .NET FW）。</summary>
        bool IsAvailable { get; }

        /// <summary>根据页面模型构建视图（不显示）。Studio 预览与 Launcher 共用此路径。</summary>
        IScPageView CreatePage(PageModel page, IScPageContext context, ScThemeTokens theme);

        /// <summary>承载体的能力声明（供 build 期校验 / 降级链判断）。</summary>
        ScBackendCapabilities Capabilities { get; }
    }

    /// <summary>
    /// 视图句柄 —— 承载体产出的"一页"。核心层通过它驱动显示，不触碰具体控件对象。
    /// Show/Close 由承载体实现；Title/DesignWidth 供宿主做窗口装载与等比缩放。
    /// </summary>
    public interface IScPageView
    {
        string Title { get; }
        double DesignWidth { get; }
        double DesignHeight { get; }
        void Show();
        void Close();
        /// <summary>供测试/W11 校验：视图的可视树结构签名（结构哈希）。</summary>
        string VisualTreeSignature();
    }

    /// <summary>承载体能力集（对应 NFR 的降级链判断）。</summary>
    public sealed class ScBackendCapabilities
    {
        public bool SupportsIme { get; set; }
        public bool SupportsThemes { get; set; }
        public bool SupportsHighDpi { get; set; }
        public bool IsGraphical { get; set; }

        public ScBackendCapabilities()
        {
            SupportsIme = true;
            SupportsThemes = true;
            SupportsHighDpi = true;
            IsGraphical = true;
        }
    }

    /// <summary>
    /// 承载体注册表 —— 宿主用 Id 选择后端。未来注册 WinForms/Avalonia 只加一行。
    /// 零 UI 依赖：注册的是契约实例，不是控件类型。
    /// </summary>
    public sealed class ScUiBackendRegistry
    {
        private readonly System.Collections.Generic.Dictionary<string, IScUiBackend> _backends =
            new System.Collections.Generic.Dictionary<string, IScUiBackend>(StringComparer.OrdinalIgnoreCase);

        public void Register(IScUiBackend backend)
        {
            if (backend == null) throw new ArgumentNullException("backend");
            _backends[backend.Id] = backend;
        }

        public IScUiBackend Resolve(string id)
        {
            IScUiBackend b;
            if (!string.IsNullOrEmpty(id) && _backends.TryGetValue(id, out b)) return b;
            return null;
        }

        public string[] RegisteredIds()
        {
            string[] ids = new string[_backends.Count];
            _backends.Keys.CopyTo(ids, 0);
            return ids;
        }
    }
}
