using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using SetupCraft.UI.Abstractions.Theme;

namespace SetupCraft.UI.Wpf.Controls
{
    /// <summary>
    /// 12 自建控件的 WPF 样式工厂（docs/05 §6.3）。
    /// 纯 C# 构造 Style/ControlTemplate，避免 net40 引入 XAML 资源字典的编译复杂度。
    /// 纪律：显式 TargetType；颜色走 DynamicResource 指向令牌；FocusVisualStyle 自绘；
    ///      TextBox 只改边框/背景，不碰文本渲染层（保 IME）。
    /// </summary>
    public static class ScStyles
    {
        // [ThreadStatic]：WPF Style/ControlTemplate 绑定创建它的线程 Dispatcher；
        // 线程间共享会导致"调用线程无法访问此对象"。每个 UI 线程各持一份样式实例。
        [ThreadStatic] private static Style _button, _checkBox, _textBox, _passwordBox, _progressBar;
        [ThreadStatic] private static Style _label, _card, _comboBox, _listBox, _radioButton, _toggleButton;
        [ThreadStatic] private static Style _outlineButton, _titleLabel, _subtitleLabel;

        public static void EnsureBuilt()
        {
            if (_button != null) return;
            _button = BuildButton();
            _outlineButton = BuildOutlineButton();
            _checkBox = BuildCheckBox();
            _textBox = BuildTextBox();
            _passwordBox = BuildPasswordBox();
            _progressBar = BuildProgressBar();
            _label = BuildLabel();
            _titleLabel = BuildTitleLabel();
            _subtitleLabel = BuildSubtitleLabel();
            _card = BuildCard();
            _comboBox = BuildComboBox();
            _listBox = BuildListBox();
            _radioButton = BuildRadioButton();
            _toggleButton = BuildToggleButton();
        }

        public static Style Button { get { EnsureBuilt(); return _button; } }
        public static Style OutlineButton { get { EnsureBuilt(); return _outlineButton; } }
        public static Style TitleLabel { get { EnsureBuilt(); return _titleLabel; } }
        public static Style SubtitleLabel { get { EnsureBuilt(); return _subtitleLabel; } }
        public static Style CheckBox { get { EnsureBuilt(); return _checkBox; } }
        public static Style TextBox { get { EnsureBuilt(); return _textBox; } }
        public static Style PasswordBox { get { EnsureBuilt(); return _passwordBox; } }
        public static Style ProgressBar { get { EnsureBuilt(); return _progressBar; } }
        public static Style Label { get { EnsureBuilt(); return _label; } }
        public static Style Card { get { EnsureBuilt(); return _card; } }
        public static Style ComboBox { get { EnsureBuilt(); return _comboBox; } }
        public static Style ListBox { get { EnsureBuilt(); return _listBox; } }
        public static Style RadioButton { get { EnsureBuilt(); return _radioButton; } }
        public static Style ToggleButton { get { EnsureBuilt(); return _toggleButton; } }

        private static void Set(Style s, DependencyProperty p, object v)
        {
            s.Setters.Add(new Setter(p, v));
        }

        private static void SetNamed(Trigger t, DependencyProperty p, object v, string target)
        {
            t.Setters.Add(new Setter(p, v, target));
        }

        private static Style FocusVisual()
        {
            Style s = new Style(typeof(Control));
            ControlTemplate ct = new ControlTemplate(typeof(Control));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BorderBrushProperty, Dyn("FocusRing"));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(2));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            border.SetValue(Border.MarginProperty, new Thickness(-3));
            ct.VisualTree = border;
            Set(s, Control.TemplateProperty, ct);
            return s;
        }

        private static Style BuildButton()
        {
            Style s = new Style(typeof(Button));
            Set(s, Control.BackgroundProperty, Dyn("Primary"));
            Set(s, Control.ForegroundProperty, Dyn("Surface"));
            Set(s, Control.FontFamilyProperty, Dyn("FontFamily"));
            Set(s, Control.FontSizeProperty, Dyn("FontSizeNormal"));
            Set(s, Control.PaddingProperty, new Thickness(16, 8, 16, 8));
            Set(s, Control.BorderThicknessProperty, new Thickness(0));
            Set(s, Control.FocusVisualStyleProperty, FocusVisual());
            Set(s, Control.CursorProperty, System.Windows.Input.Cursors.Hand);

            ControlTemplate ct = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border), "Bd");
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.CornerRadiusProperty, Dyn("CornerRadius"));
            FrameworkElementFactory content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(content);
            ct.VisualTree = border;

            Trigger hover = new Trigger { Property = Control.IsMouseOverProperty, Value = true };
            SetNamed(hover, Control.BackgroundProperty, Dyn("PrimaryHover"), "Bd");
            ct.Triggers.Add(hover);
            Trigger pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            SetNamed(pressed, Control.BackgroundProperty, Dyn("PrimaryPressed"), "Bd");
            ct.Triggers.Add(pressed);
            Trigger disabled = new Trigger { Property = Control.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(Control.OpacityProperty, Dyn("DisabledOpacity")));
            ct.Triggers.Add(disabled);
            Set(s, Control.TemplateProperty, ct);
            return s;
        }

        /// <summary>描边按钮（次按钮）：白底 + 主色边框/文字，hover 淡主色。用于"上一步/取消"。</summary>
        private static Style BuildOutlineButton()
        {
            Style s = new Style(typeof(Button));
            Set(s, Control.BackgroundProperty, Dyn("Surface"));
            Set(s, Control.ForegroundProperty, Dyn("Primary"));
            Set(s, Control.FontFamilyProperty, Dyn("FontFamily"));
            Set(s, Control.FontSizeProperty, Dyn("FontSizeNormal"));
            Set(s, Control.PaddingProperty, new Thickness(16, 8, 16, 8));
            Set(s, Control.BorderThicknessProperty, new Thickness(0));
            Set(s, Control.FocusVisualStyleProperty, FocusVisual());
            Set(s, Control.CursorProperty, System.Windows.Input.Cursors.Hand);

            ControlTemplate ct = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border), "Bd");
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.ForegroundProperty));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
            border.SetValue(Border.CornerRadiusProperty, Dyn("CornerRadius"));
            FrameworkElementFactory content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(content);
            ct.VisualTree = border;

            Trigger hover = new Trigger { Property = Control.IsMouseOverProperty, Value = true };
            SetNamed(hover, Border.BackgroundProperty, Dyn("SurfaceAlt"), "Bd");
            ct.Triggers.Add(hover);
            Trigger pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            SetNamed(pressed, Border.BackgroundProperty, Dyn("Border"), "Bd");
            ct.Triggers.Add(pressed);
            Trigger disabled = new Trigger { Property = Control.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(Control.OpacityProperty, Dyn("DisabledOpacity")));
            ct.Triggers.Add(disabled);
            Set(s, Control.TemplateProperty, ct);
            return s;
        }

        private static Style BuildCheckBox()
        {
            Style s = new Style(typeof(CheckBox));
            Set(s, Control.ForegroundProperty, Dyn("TextPrimary"));
            Set(s, Control.FontFamilyProperty, Dyn("FontFamily"));
            Set(s, Control.FontSizeProperty, Dyn("FontSizeNormal"));
            Set(s, Control.FocusVisualStyleProperty, FocusVisual());

            ControlTemplate ct = new ControlTemplate(typeof(CheckBox));
            // 水平栈：勾选框与文字必须各占一列。旧版用无列定义的 Grid，两者都落在 (0,0)，
            // 英文长文案下勾选框直接压在单词中间（用户截图：lic[√]ense agreement）。
            FrameworkElementFactory panel = new FrameworkElementFactory(typeof(StackPanel));
            panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            panel.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            FrameworkElementFactory box = new FrameworkElementFactory(typeof(Border), "Box");
            box.SetValue(FrameworkElement.WidthProperty, 16.0);
            box.SetValue(FrameworkElement.HeightProperty, 16.0);
            box.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            box.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            box.SetValue(Border.BackgroundProperty, Dyn("Surface"));
            box.SetValue(Border.BorderBrushProperty, Dyn("Border"));
            box.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            box.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            FrameworkElementFactory check = new FrameworkElementFactory(typeof(Path), "Check");
            check.SetValue(Path.DataProperty, Geometry.Parse("M1,5 L4,8 L9,2"));
            check.SetValue(Path.StrokeProperty, Dyn("Surface"));
            check.SetValue(Path.StrokeThicknessProperty, 2.0);
            check.SetValue(FrameworkElement.WidthProperty, 10.0);
            check.SetValue(FrameworkElement.HeightProperty, 10.0);
            check.SetValue(Path.StretchProperty, Stretch.Uniform);
            check.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            check.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            check.SetValue(FrameworkElement.VisibilityProperty, Visibility.Collapsed);
            box.AppendChild(check);
            FrameworkElementFactory content = new FrameworkElementFactory(typeof(ContentPresenter), "Text");
            content.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            panel.AppendChild(box);
            panel.AppendChild(content);
            ct.VisualTree = panel;

            Trigger checkedOn = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
            SetNamed(checkedOn, Border.BackgroundProperty, Dyn("Primary"), "Box");
            SetNamed(checkedOn, Border.BorderBrushProperty, Dyn("Primary"), "Box");
            SetNamed(checkedOn, FrameworkElement.VisibilityProperty, Visibility.Visible, "Check");
            ct.Triggers.Add(checkedOn);
            Set(s, Control.TemplateProperty, ct);
            return s;
        }

        private static Style BuildTextBox()
        {
            Style s = new Style(typeof(TextBox));
            Set(s, Control.BackgroundProperty, Dyn("Surface"));
            Set(s, Control.ForegroundProperty, Dyn("TextPrimary"));
            Set(s, Control.BorderBrushProperty, Dyn("Border"));
            Set(s, Control.BorderThicknessProperty, new Thickness(1));
            Set(s, Control.FontFamilyProperty, Dyn("FontFamily"));
            Set(s, Control.FontSizeProperty, Dyn("FontSizeNormal"));
            Set(s, Control.PaddingProperty, new Thickness(8, 6, 8, 6));
            Set(s, Control.FocusVisualStyleProperty, FocusVisual());
            ControlTemplate ct = BuildTextHostTemplate(typeof(TextBox));
            Trigger focus = new Trigger { Property = Control.IsFocusedProperty, Value = true };
            SetNamed(focus, Border.BorderBrushProperty, Dyn("FocusRing"), "Bd");
            ct.Triggers.Add(focus);
            Set(s, Control.TemplateProperty, ct);
            return s;
        }

        private static Style BuildPasswordBox()
        {
            Style s = new Style(typeof(PasswordBox));
            Set(s, Control.BackgroundProperty, Dyn("Surface"));
            Set(s, Control.ForegroundProperty, Dyn("TextPrimary"));
            Set(s, Control.BorderBrushProperty, Dyn("Border"));
            Set(s, Control.BorderThicknessProperty, new Thickness(1));
            Set(s, Control.FontFamilyProperty, Dyn("FontFamily"));
            Set(s, Control.FontSizeProperty, Dyn("FontSizeNormal"));
            Set(s, Control.FocusVisualStyleProperty, FocusVisual());
            Set(s, Control.TemplateProperty, BuildTextHostTemplate(typeof(PasswordBox)));
            return s;
        }

        private static ControlTemplate BuildTextHostTemplate(Type target)
        {
            ControlTemplate ct = new ControlTemplate(target);
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border), "Bd");
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, Dyn("CornerRadius"));
            FrameworkElementFactory scroll = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            scroll.SetValue(FrameworkElement.MarginProperty, new Thickness(2));
            border.AppendChild(scroll);
            ct.VisualTree = border;
            return ct;
        }

        private static Style BuildProgressBar()
        {
            Style s = new Style(typeof(ProgressBar));
            Set(s, Control.BackgroundProperty, Dyn("SurfaceAlt"));
            Set(s, Control.BorderThicknessProperty, new Thickness(0));
            Set(s, FrameworkElement.HeightProperty, 8.0);
            ControlTemplate ct = new ControlTemplate(typeof(ProgressBar));
            FrameworkElementFactory grid = new FrameworkElementFactory(typeof(Grid));
            FrameworkElementFactory track = new FrameworkElementFactory(typeof(Border));
            track.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            FrameworkElementFactory bar = new FrameworkElementFactory(typeof(Border), "PART_Indicator");
            bar.SetValue(Border.BackgroundProperty, Dyn("Primary"));
            bar.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            bar.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            grid.AppendChild(track);
            grid.AppendChild(bar);
            ct.VisualTree = grid;
            Set(s, Control.TemplateProperty, ct);
            return s;
        }

        private static Style BuildLabel()
        {
            Style s = new Style(typeof(Label));
            Set(s, Control.ForegroundProperty, Dyn("TextPrimary"));
            Set(s, Control.FontFamilyProperty, Dyn("FontFamily"));
            Set(s, Control.FontSizeProperty, Dyn("FontSizeNormal"));
            Set(s, Control.PaddingProperty, new Thickness(0));
            Set(s, Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            return s;
        }

        /// <summary>标题 Label：28px 加粗，用于页面大标题（Variant="title"）。</summary>
        private static Style BuildTitleLabel()
        {
            Style s = new Style(typeof(Label));
            Set(s, Control.ForegroundProperty, Dyn("TextPrimary"));
            Set(s, Control.FontFamilyProperty, Dyn("FontFamily"));
            Set(s, Control.FontSizeProperty, 28.0);
            Set(s, Control.FontWeightProperty, FontWeights.Bold);
            Set(s, Control.PaddingProperty, new Thickness(0));
            Set(s, Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            return s;
        }

        /// <summary>副标题 Label：14px 灰色说明文字，用于标题下方描述。</summary>
        private static Style BuildSubtitleLabel()
        {
            Style s = new Style(typeof(Label));
            Set(s, Control.ForegroundProperty, Dyn("TextSecondary"));
            Set(s, Control.FontFamilyProperty, Dyn("FontFamily"));
            Set(s, Control.FontSizeProperty, 14.0);
            Set(s, Control.PaddingProperty, new Thickness(0));
            Set(s, Control.VerticalContentAlignmentProperty, VerticalAlignment.Top);
            return s;
        }

        private static Style BuildCard()
        {
            Style s = new Style(typeof(Border));
            Set(s, Border.BackgroundProperty, Dyn("Surface"));
            Set(s, Border.BorderBrushProperty, Dyn("Border"));
            Set(s, Border.BorderThicknessProperty, new Thickness(1));
            Set(s, Border.CornerRadiusProperty, new CornerRadius(4));
            Set(s, Border.PaddingProperty, new Thickness(12));
            // 柔和的高级悬浮阴影（0 8 24 rgba(0,0,0,.05)）：更轻盈、更有层次，不显脏
            Set(s, UIElement.EffectProperty,
                new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = System.Windows.Media.Colors.Black,
                    Opacity = 0.05,
                    BlurRadius = 24,
                    ShadowDepth = 8,
                    Direction = 90
                });
            return s;
        }

        private static Style BuildComboBox()
        {
            Style s = new Style(typeof(ComboBox));
            Set(s, Control.BackgroundProperty, Dyn("Surface"));
            Set(s, Control.ForegroundProperty, Dyn("TextPrimary"));
            Set(s, Control.BorderBrushProperty, Dyn("Border"));
            Set(s, Control.FontFamilyProperty, Dyn("FontFamily"));
            Set(s, Control.FontSizeProperty, Dyn("FontSizeNormal"));
            Set(s, Control.FocusVisualStyleProperty, FocusVisual());
            return s;
        }

        private static Style BuildListBox()
        {
            Style s = new Style(typeof(ListBox));
            Set(s, Control.BackgroundProperty, Dyn("Surface"));
            Set(s, Control.ForegroundProperty, Dyn("TextPrimary"));
            Set(s, Control.BorderBrushProperty, Dyn("Border"));
            Set(s, Control.FontFamilyProperty, Dyn("FontFamily"));
            Set(s, Control.FontSizeProperty, Dyn("FontSizeNormal"));
            return s;
        }

        private static Style BuildRadioButton()
        {
            Style s = new Style(typeof(RadioButton));
            Set(s, Control.ForegroundProperty, Dyn("TextPrimary"));
            Set(s, Control.FontFamilyProperty, Dyn("FontFamily"));
            Set(s, Control.FontSizeProperty, Dyn("FontSizeNormal"));
            Set(s, Control.FocusVisualStyleProperty, FocusVisual());
            return s;
        }

        private static Style BuildToggleButton()
        {
            Style s = new Style(typeof(ToggleButton));
            Set(s, Control.BackgroundProperty, Dyn("SurfaceAlt"));
            Set(s, Control.ForegroundProperty, Dyn("TextPrimary"));
            Set(s, Control.FontFamilyProperty, Dyn("FontFamily"));
            Set(s, Control.FontSizeProperty, Dyn("FontSizeNormal"));
            Set(s, Control.PaddingProperty, new Thickness(12, 6, 12, 6));
            Set(s, Control.FocusVisualStyleProperty, FocusVisual());
            ControlTemplate ct = new ControlTemplate(typeof(ToggleButton));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border), "Bd");
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.CornerRadiusProperty, Dyn("CornerRadius"));
            FrameworkElementFactory content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(content);
            ct.VisualTree = border;
            Trigger on = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
            SetNamed(on, Border.BackgroundProperty, Dyn("Primary"), "Bd");
            on.Setters.Add(new Setter(Control.ForegroundProperty, Dyn("Surface")));
            ct.Triggers.Add(on);
            Set(s, Control.TemplateProperty, ct);
            return s;
        }

        private static DynamicResourceExtension Dyn(string key)
        {
            return new DynamicResourceExtension(key);
        }
    }
}
