using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Core.Context;
using SetupCraft.Core.Model;
using SetupCraft.UI.Abstractions.Contracts;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.UI.Wpf.Builder;
using SetupCraft.UI.Wpf.Theme;

namespace SetupCraft.UI.Wpf.Backend
{
    /// <summary>
    /// WPF 的 IScPageView 实现 —— 页面的宿主窗口（docs/02 §6.3：按设计尺寸渲染，
    /// 窗口缩放时等比缩放居中、不重排）。内部用 Viewbox 承载 Sc.Builder 产出的 Canvas。
    /// Studio 预览与 Launcher 都用它，因此"所见即所得"是同一构建器的构造性保证。
    /// </summary>
    public sealed class ScPageHost : Window, IScPageView
    {
        private readonly PageModel _page;
        private string _signature;

        public new string Title { get { return _page != null ? _page.Title : string.Empty; } }
        public double DesignWidth { get { return _page != null ? _page.DesignWidth : 0; } }
        public double DesignHeight { get { return _page != null ? _page.DesignHeight : 0; } }

        public ScPageHost(PageModel page, IScPageContext context, ScThemeTokens theme)
        {
            if (page == null) throw new ArgumentNullException("page");
            _page = page;

            base.Title = page.Title;
            Width = page.DesignWidth + 32;
            Height = page.DesignHeight + 80;
            MinWidth = 320;
            MinHeight = 240;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = WpfThemeBridge.Brush(theme != null ? theme.SurfaceAlt : BuiltInThemes.Light().SurfaceAlt);

            ScBuilder builder = new ScBuilder(context, theme);
            Canvas visual = builder.Build(page);
            _signature = ComputeSignature(visual);

            Viewbox vb = new Viewbox();
            vb.Stretch = Stretch.Uniform;
            vb.StretchDirection = StretchDirection.Both;
            vb.Child = visual;
            Content = vb;
        }

        /// <summary>可视树结构签名（W11 校验用）：按 type+tag 拼接，不含布局度量。</summary>
        public string VisualTreeSignature()
        {
            return _signature;
        }

        private static string ComputeSignature(DependencyObject root)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            Walk(root, sb);
            return sb.ToString();
        }

        private static void Walk(DependencyObject node, System.Text.StringBuilder sb)
        {
            if (node == null) return;
            sb.Append(node.GetType().Name);
            FrameworkElement fe = node as FrameworkElement;
            if (fe != null && fe.Tag != null) sb.Append('[').Append(fe.Tag).Append(']');
            sb.Append('/');
            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++) Walk(VisualTreeHelper.GetChild(node, i), sb);
        }
    }
}
