using System;
using System.Collections.Generic;

namespace SetupCraft.UI.Abstractions.Theme
{
    /// <summary>
    /// 24 设计令牌（ADR-025 / docs/05 §4.5）—— 主题的单一事实源，零 UI 依赖。
    /// 颜色用 ARGB int 表示（与任何 UI 框架解耦：WPF 转 SolidColorBrush、
    /// WinForm 转 Color、Avalonia 转 Brush 各自在自己的后端做）。
    /// 换 UI 时主题零改动，这正是"UI 只是承载体"的价值。
    /// </summary>
    public sealed class ScThemeTokens
    {
        public int Primary { get; set; }
        public int PrimaryHover { get; set; }
        public int PrimaryPressed { get; set; }
        public int Surface { get; set; }
        public int SurfaceAlt { get; set; }
        public int TextPrimary { get; set; }
        public int TextSecondary { get; set; }
        public int TextDisabled { get; set; }
        public int Border { get; set; }
        public int FocusRing { get; set; }
        public int Success { get; set; }
        public int Warning { get; set; }
        public int Danger { get; set; }
        public int Info { get; set; }
        public string FontFamily { get; set; }
        public double FontSizeSmall { get; set; }
        public double FontSizeNormal { get; set; }
        public double FontSizeLarge { get; set; }
        public double FontSizeTitle { get; set; }
        public double CornerRadius { get; set; }
        public double SpacingUnit { get; set; }
        public double BorderThickness { get; set; }
        public double DisabledOpacity { get; set; }
        public string MotionEasing { get; set; }

        public ScThemeTokens()
        {
            // 浅色默认值（现代圆角）
            Primary = unchecked((int)0xFF2F6FEB);
            PrimaryHover = unchecked((int)0xFF4A84F0);
            PrimaryPressed = unchecked((int)0xFF1F57C4);
            Surface = unchecked((int)0xFFFFFFFF);
            SurfaceAlt = unchecked((int)0xFFF5F7FA);
            TextPrimary = unchecked((int)0xFF1A1D21);
            TextSecondary = unchecked((int)0xFF5B6472);
            TextDisabled = unchecked((int)0xFFA8B0BC);
            Border = unchecked((int)0xFFD8DEE6);
            FocusRing = unchecked((int)0xFF2F6FEB);
            Success = unchecked((int)0xFF16A34A);
            Warning = unchecked((int)0xFFF59E0B);
            Danger = unchecked((int)0xFFDC2626);
            Info = unchecked((int)0xFF0EA5E9);
            FontFamily = "Microsoft YaHei UI,Microsoft YaHei,SimHei,SimSun";
            FontSizeSmall = 12;
            FontSizeNormal = 14;
            FontSizeLarge = 18;
            FontSizeTitle = 26;
            CornerRadius = 6;
            SpacingUnit = 8;
            BorderThickness = 1;
            DisabledOpacity = 0.45;
            MotionEasing = "EaseOut";
        }

        /// <summary>令牌总数 = 24，供一致性门槛 W11 校验。</summary>
        public const int TokenCount = 24;
    }
}
