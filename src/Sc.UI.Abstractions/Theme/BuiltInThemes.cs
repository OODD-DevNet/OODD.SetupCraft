using System;
using System.Collections.Generic;

namespace SetupCraft.UI.Abstractions.Theme
{
    /// <summary>内置预设主题（docs/05 §4.5：浅色/深色/高对比）。V1 先给三套，风格扩展留 V1.1。</summary>
    public static class BuiltInThemes
    {
        public static ScThemeTokens Light()
        {
            return new ScThemeTokens();
        }

        public static ScThemeTokens Dark()
        {
            ScThemeTokens t = new ScThemeTokens();
            t.Primary = unchecked((int)0xFF60A5FA);
            t.PrimaryHover = unchecked((int)0xFF93C5FD);
            t.PrimaryPressed = unchecked((int)0xFF3B82F6);
            t.Surface = unchecked((int)0xFF1E2229);
            t.SurfaceAlt = unchecked((int)0xFF282E37);
            t.TextPrimary = unchecked((int)0xFFF3F4F6);
            t.TextSecondary = unchecked((int)0xFFB7C0CC);
            t.TextDisabled = unchecked((int)0xFF6B7280);
            t.Border = unchecked((int)0xFF3A424E);
            t.FocusRing = unchecked((int)0xFF60A5FA);
            t.Success = unchecked((int)0xFF4ADE80);
            t.Warning = unchecked((int)0xFFFBBF24);
            t.Danger = unchecked((int)0xFFF87171);
            t.Info = unchecked((int)0xFF38BDF8);
            return t;
        }

        public static ScThemeTokens HighContrast()
        {
            ScThemeTokens t = new ScThemeTokens();
            t.Primary = unchecked((int)0xFFFFFF00);
            t.PrimaryHover = unchecked((int)0xFFFFFF66);
            t.PrimaryPressed = unchecked((int)0xFFCCCC00);
            t.Surface = unchecked((int)0xFF000000);
            t.SurfaceAlt = unchecked((int)0xFF0A0A0A);
            t.TextPrimary = unchecked((int)0xFFFFFFFF);
            t.TextSecondary = unchecked((int)0xFFFFFFCC);
            t.TextDisabled = unchecked((int)0xFF999999);
            t.Border = unchecked((int)0xFFFFFFFF);
            t.FocusRing = unchecked((int)0xFFFFFF00);
            t.CornerRadius = 0;
            t.BorderThickness = 2;
            return t;
        }

        public static string[] AllNames()
        {
            return new string[] { "Light", "Dark", "HighContrast" };
        }

        public static ScThemeTokens ByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return Light();
            if (string.Equals(name, "Dark", StringComparison.OrdinalIgnoreCase)) return Dark();
            if (string.Equals(name, "HighContrast", StringComparison.OrdinalIgnoreCase)) return HighContrast();
            return Light();
        }
    }
}
