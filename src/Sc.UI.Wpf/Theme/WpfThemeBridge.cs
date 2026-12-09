using System;
using System.Windows;
using System.Windows.Media;
using SetupCraft.UI.Abstractions.Theme;

namespace SetupCraft.UI.Wpf.Theme
{
    /// <summary>
    /// 24 设计令牌 -> WPF ResourceDictionary（docs/05 §6：自建样式，禁用 SystemColors 动态资源）。
    /// 样式结构用 StaticResource，颜色用 DynamicResource —— 换主题只需替换画刷字典，
    /// 不需要重建可视树（主题热更新 ≤300ms）。
    /// </summary>
    public static class WpfThemeBridge
    {
        public static ResourceDictionary Build(ScThemeTokens t)
        {
            ResourceDictionary d = new ResourceDictionary();
            d["Primary"] = Brush(t.Primary);
            d["PrimaryHover"] = Brush(t.PrimaryHover);
            d["PrimaryPressed"] = Brush(t.PrimaryPressed);
            d["Surface"] = Brush(t.Surface);
            d["SurfaceAlt"] = Brush(t.SurfaceAlt);
            d["TextPrimary"] = Brush(t.TextPrimary);
            d["TextSecondary"] = Brush(t.TextSecondary);
            d["TextDisabled"] = Brush(t.TextDisabled);
            d["Border"] = Brush(t.Border);
            d["FocusRing"] = Brush(t.FocusRing);
            d["Success"] = Brush(t.Success);
            d["Warning"] = Brush(t.Warning);
            d["Danger"] = Brush(t.Danger);
            d["Info"] = Brush(t.Info);
            d["FontFamily"] = new FontFamily(t.FontFamily);
            d["FontSizeSmall"] = t.FontSizeSmall;
            d["FontSizeNormal"] = t.FontSizeNormal;
            d["FontSizeLarge"] = t.FontSizeLarge;
            d["FontSizeTitle"] = t.FontSizeTitle;
            d["CornerRadius"] = new CornerRadius(t.CornerRadius);
            d["SpacingUnit"] = t.SpacingUnit;
            d["BorderThickness"] = new Thickness(t.BorderThickness);
            d["DisabledOpacity"] = t.DisabledOpacity;
            d["MotionEasing"] = t.MotionEasing;
            return d;
        }

        /// <summary>ARGB int -> SolidColorBrush（冻结以保证跨线程安全与性能）。</summary>
        public static SolidColorBrush Brush(int argb)
        {
            Color c = Color.FromArgb(
                (byte)(argb >> 24),
                (byte)((argb >> 16) & 0xFF),
                (byte)((argb >> 8) & 0xFF),
                (byte)(argb & 0xFF));
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
    }
}
