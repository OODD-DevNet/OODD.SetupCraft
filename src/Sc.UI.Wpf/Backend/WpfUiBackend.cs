using System;
using SetupCraft.Core.Context;
using SetupCraft.Core.Model;
using SetupCraft.UI.Abstractions.Contracts;
using SetupCraft.UI.Abstractions.Theme;

namespace SetupCraft.UI.Wpf.Backend
{
    /// <summary>
    /// IScUiBackend 的 WPF 实现 —— 第一个 UI 承载体。
    /// 用户诉求"UI 只是承载体，可换 WinForm/Avalonia"的落点：
    /// 将来新增 Sc.UI.WinForms / Sc.UI.Avalonia 各实现一个 WpfUiBackend  Equivalent 即可，
    /// Sc.Core / Sc.UI.Abstractions / 宿主逻辑零改动。
    /// </summary>
    public sealed class WpfUiBackend : IScUiBackend
    {
        public string Id { get { return "wpf"; } }

        public bool IsAvailable
        {
            get
            {
                // WPF 仅在 Windows + .NET Framework 上可用；当前程序集本身就是 net40 WPF，
                // 能加载到这里即代表可用。
                return true;
            }
        }

        public ScBackendCapabilities Capabilities
        {
            get
            {
                return new ScBackendCapabilities
                {
                    SupportsIme = true,       // 保留原生 TextBox 文本层
                    SupportsThemes = true,    // 24 令牌自建样式
                    SupportsHighDpi = true,
                    IsGraphical = true
                };
            }
        }

        public IScPageView CreatePage(PageModel page, IScPageContext context, ScThemeTokens theme)
        {
            return new ScPageHost(page, context, theme);
        }
    }
}
