using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SetupCraft.Studio.Ui
{
    /// <summary>
    /// Studio 统一视觉语言（重构：解决"面板无层次、控件拥挤、文字截断"）。
    /// 纯 C# 构造（项目不用 XAML），集中定义配色/间距/控件工厂，所有面板共用。
    /// 设计基调：浅色专业工具（VS Code / Figma 风）——品牌蓝、清晰分区、留白、可读文字。
    /// </summary>
    public static class StudioUi
    {
        // 品牌与语义色
        public static readonly Color Brand = Color.FromRgb(0x25, 0x63, 0xEB);
        public static readonly Color BrandDark = Color.FromRgb(0x1D, 0x4E, 0xD8);
        public static readonly Color Shell = Color.FromRgb(0xF1, 0xF5, 0xF9);   // 工作区背景
        public static readonly Color Surface = Colors.White;                    // 面板背景
        public static readonly Color Ink = Color.FromRgb(0x1E, 0x29, 0x3B);     // 主文字
        public static readonly Color Muted = Color.FromRgb(0x64, 0x74, 0x8B);   // 次文字
        public static readonly Color Line = Color.FromRgb(0xD8, 0xDF, 0xE9);    // 分隔线
        public static readonly Color PageHead = Color.FromRgb(0xDB, 0xEA, 0xFE);   // 页面树标题（淡蓝）
        public static readonly Color ActionHead = Color.FromRgb(0xFE, 0xED, 0xD9); // 动作树标题（淡橙）
        public static readonly Color Success = Color.FromRgb(0x16, 0xA3, 0x4A);
        public static readonly Color Warn = Color.FromRgb(0xD9, 0x77, 0x06);

        public static Brush B(Color c) { return new SolidColorBrush(c); }
        public static Brush B(byte r, byte g, byte b) { return new SolidColorBrush(Color.FromRgb(r, g, b)); }

        /// <summary>面板标题条：带底色、粗体、左 padding，替代原来拥挤的 TextBlock。</summary>
        public static Border PanelHeader(string text, Color bg, string hint)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock t = new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
                Foreground = B(Ink),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(t, 0);
            g.Children.Add(t);
            if (!string.IsNullOrEmpty(hint))
            {
                TextBlock h = new TextBlock
                {
                    Text = hint,
                    FontSize = 10,
                    Foreground = B(Muted),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(h, 1);
                g.Children.Add(h);
            }
            Border b = new Border
            {
                Background = B(bg),
                BorderBrush = B(Line),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 8, 10, 8),
                Child = g
            };
            return b;
        }

        // ── 统一按钮度量：所有按钮高度/字号/内边距一致，差异只在配色（用户明确要求 primary/default 同尺寸）──
        public const double ButtonHeight = 30;
        public const double ButtonFontSize = 12;
        public const double ButtonPaddingX = 14;
        public const double ButtonCorner = 5;

        private static Style _primaryBtnStyle, _secondaryBtnStyle, _ghostBtnStyle;

        /// <summary>
        /// 统一按钮 ControlTemplate：圆角 + hover / pressed / disabled 反馈。
        /// 三种变体（primary / secondary / ghost）尺寸完全一致，只有配色不同。
        /// 用 XAML 解析一次并缓存（纯代码工程无 XAML 资源字典）。
        /// </summary>
        private static Style ButtonStyle(string variant)
        {
            if (variant == "primary" && _primaryBtnStyle != null) return _primaryBtnStyle;
            if (variant == "ghost" && _ghostBtnStyle != null) return _ghostBtnStyle;
            if (variant != "primary" && variant != "ghost" && _secondaryBtnStyle != null) return _secondaryBtnStyle;

            string bg, border, fg, hoverBg, hoverBorder, pressedBg;
            if (variant == "primary")
            {
                bg = "#2563EB"; border = "#1D4ED8"; fg = "#FFFFFF";
                hoverBg = "#1D4ED8"; hoverBorder = "#1E40AF"; pressedBg = "#1E40AF";
            }
            else if (variant == "ghost")
            {
                bg = "Transparent"; border = "#E2E8F0"; fg = "#475569";
                hoverBg = "#F1F5F9"; hoverBorder = "#CBD5E1"; pressedBg = "#E2E8F0";
            }
            else
            {
                bg = "#FFFFFF"; border = "#D8DFE9"; fg = "#1E293B";
                hoverBg = "#EFF6FF"; hoverBorder = "#93C5FD"; pressedBg = "#DBEAFE";
            }

            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='{x:Type Button}'>" +
                "  <Setter Property='Height' Value='" + ButtonHeight + "'/>" +
                "  <Setter Property='FontSize' Value='" + ButtonFontSize + "'/>" +
                "  <Setter Property='Padding' Value='" + ButtonPaddingX + ",0," + ButtonPaddingX + ",0'/>" +
                "  <Setter Property='BorderThickness' Value='1'/>" +
                "  <Setter Property='Cursor' Value='Hand'/>" +
                "  <Setter Property='VerticalContentAlignment' Value='Center'/>" +
                "  <Setter Property='HorizontalContentAlignment' Value='Center'/>" +
                "  <Setter Property='Background' Value='" + bg + "'/>" +
                "  <Setter Property='BorderBrush' Value='" + border + "'/>" +
                "  <Setter Property='Foreground' Value='" + fg + "'/>" +
                "  <Setter Property='Template'><Setter.Value>" +
                "    <ControlTemplate TargetType='{x:Type Button}'>" +
                "      <Border x:Name='Bd' CornerRadius='" + ButtonCorner + "' " +
                "        Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' " +
                "        BorderThickness='{TemplateBinding BorderThickness}' " +
                "        SnapsToDevicePixels='True'>" +
                "        <ContentPresenter Margin='{TemplateBinding Padding}' " +
                "          HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' " +
                "          VerticalAlignment='{TemplateBinding VerticalContentAlignment}' " +
                "          RecognizesAccessKey='True'/>" +
                "      </Border>" +
                "      <ControlTemplate.Triggers>" +
                "        <Trigger Property='IsMouseOver' Value='True'>" +
                "          <Setter TargetName='Bd' Property='Background' Value='" + hoverBg + "'/>" +
                "          <Setter TargetName='Bd' Property='BorderBrush' Value='" + hoverBorder + "'/>" +
                "        </Trigger>" +
                "        <Trigger Property='IsPressed' Value='True'>" +
                "          <Setter TargetName='Bd' Property='Background' Value='" + pressedBg + "'/>" +
                "        </Trigger>" +
                "        <Trigger Property='IsEnabled' Value='False'>" +
                "          <Setter TargetName='Bd' Property='Opacity' Value='0.45'/>" +
                "        </Trigger>" +
                "        <Trigger Property='IsKeyboardFocused' Value='True'>" +
                "          <Setter TargetName='Bd' Property='BorderBrush' Value='#2563EB'/>" +
                "        </Trigger>" +
                "      </ControlTemplate.Triggers>" +
                "    </ControlTemplate>" +
                "  </Setter.Value></Setter>" +
                "</Style>";
            Style style = (Style)System.Windows.Markup.XamlReader.Parse(xaml);
            if (variant == "primary") _primaryBtnStyle = style;
            else if (variant == "ghost") _ghostBtnStyle = style;
            else _secondaryBtnStyle = style;
            return style;
        }

        /// <summary>小工具按钮：与 Primary 完全相同的尺寸，仅配色为次要（白底灰边）。</summary>
        public static Button SmallButton(string text, RoutedEventHandler click, double minWidth)
        {
            return MakeButton(text, click, minWidth, "secondary");
        }

        /// <summary>幽灵按钮：同尺寸，透明底浅边框，用于工具栏降低视觉干扰。</summary>
        public static Button GhostButton(string text, RoutedEventHandler click, double minWidth)
        {
            return MakeButton(text, click, minWidth, "ghost");
        }

        /// <summary>主操作按钮（品牌蓝）——与次要按钮等高、同字号、同内边距。</summary>
        public static Button PrimaryButton(string text, RoutedEventHandler click)
        {
            return MakeButton(text, click, 104, "primary");
        }

        private static Button MakeButton(string text, RoutedEventHandler click, double minWidth, string variant)
        {
            // 度量直接设在按钮上（不只在 Style 里）：保证反射/测试与布局看到的值一致，
            // 也避免将来有人替换 Style 时把尺寸悄悄改回去。
            Button b = new Button
            {
                Content = text,
                MinWidth = minWidth,
                Height = ButtonHeight,
                FontSize = ButtonFontSize,
                Padding = new Thickness(ButtonPaddingX, 0, ButtonPaddingX, 0),
                Margin = new Thickness(0, 0, 6, 0),
                Style = ButtonStyle(variant)
            };
            if (click != null) b.Click += click;
            return b;
        }

        /// <summary>次文字（说明/提示）。</summary>
        public static TextBlock Hint(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 11,
                Foreground = B(Muted),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            };
        }

        /// <summary>分区小标题（属性面板内部使用）。</summary>
        public static TextBlock SectionTitle(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11,
                Foreground = B(Ink),
                Margin = new Thickness(0, 10, 0, 6)
            };
        }

        /// <summary>两列表单行：左标签右输入，替代原来堆叠导致输入框过窄。</summary>
        public static Grid FieldRow(string label, UIElement input)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock t = new TextBlock
            {
                Text = label,
                FontSize = 11,
                Foreground = B(Muted),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            Grid.SetColumn(t, 0);
            g.Children.Add(t);
            Grid.SetColumn(input, 1);
            g.Children.Add(input);
            g.Margin = new Thickness(0, 0, 0, 4);
            return g;
        }

        /// <summary>标准输入框：高度与按钮一致（30px），排版不对齐的参差感在此消除。</summary>
        public static TextBox Input(string text)
        {
            return new TextBox
            {
                Text = text ?? string.Empty,
                Height = ButtonHeight,
                Padding = new Thickness(8, 4, 8, 4),
                FontSize = ButtonFontSize,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = Brushes.White,
                BorderBrush = B(Line),
                BorderThickness = new Thickness(1)
            };
        }

        /// <summary>
        /// 悬停操作列表项：默认只显示序号+主标题（统一 40px 高），鼠标移入才浮现右侧图标按钮。
        /// 解决"编辑/删除/上移小按钮挤成一团"的视觉噪音。返回 ListBoxItem，Tag 由调用方设置。
        /// </summary>
        public static ListBoxItem HoverActionRow(string index, string primary, string secondary,
            RoutedEventHandler onEdit, RoutedEventHandler onDelete)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock idx = new TextBlock
            {
                Text = index,
                FontSize = 11,
                Foreground = B(Muted),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(idx, 0);
            g.Children.Add(idx);

            StackPanel texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock
            {
                Text = primary,
                FontSize = 12,
                Foreground = B(Ink),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrEmpty(secondary))
                texts.Children.Add(new TextBlock
                {
                    Text = secondary,
                    FontSize = 10,
                    Foreground = B(Muted),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            Grid.SetColumn(texts, 1);
            g.Children.Add(texts);

            StackPanel actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Visibility = Visibility.Hidden,
                VerticalAlignment = VerticalAlignment.Center
            };
            actions.Children.Add(IconButton("✎", "编辑", onEdit));
            actions.Children.Add(IconButton("✕", "删除", onDelete));
            Grid.SetColumn(actions, 2);
            g.Children.Add(actions);

            ListBoxItem item = new ListBoxItem
            {
                Content = g,
                Height = 40,
                Padding = new Thickness(10, 0, 8, 0),
                BorderBrush = B(Line),
                BorderThickness = new Thickness(0, 0, 0, 1),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            item.Resources.Add(SystemColors.HighlightBrushKey, B(PageHead));
            item.MouseEnter += delegate(object s, MouseEventArgs e) { actions.Visibility = Visibility.Visible; };
            item.MouseLeave += delegate(object s, MouseEventArgs e) { actions.Visibility = Visibility.Hidden; };
            return item;
        }

        /// <summary>悬停操作列表项（自定义图标集）：hover 才浮现右侧的一排图标按钮。
        /// 供页面流等需要在行内直接上移/下移/编辑/删除的场景使用。</summary>
        public static ListBoxItem HoverActionRowEx(string index, string primary, string secondary,
            params ActionDef[] defs)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock idx = new TextBlock
            {
                Text = index, FontSize = 11, Foreground = B(Muted),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(idx, 0);
            g.Children.Add(idx);

            StackPanel texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock
            {
                Text = primary, FontSize = 12, Foreground = B(Ink),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrEmpty(secondary))
                texts.Children.Add(new TextBlock
                {
                    Text = secondary, FontSize = 10, Foreground = B(Muted),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            Grid.SetColumn(texts, 1);
            g.Children.Add(texts);

            StackPanel actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Visibility = Visibility.Hidden,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (defs != null)
                foreach (ActionDef d in defs)
                    if (d != null) actions.Children.Add(IconButton(d.Glyph, d.Tip, d.Click));
            Grid.SetColumn(actions, 2);
            g.Children.Add(actions);

            ListBoxItem item = new ListBoxItem
            {
                Content = g, Height = 40, Padding = new Thickness(10, 0, 8, 0),
                BorderBrush = B(Line), BorderThickness = new Thickness(0, 0, 0, 1),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            item.Resources.Add(SystemColors.HighlightBrushKey, B(PageHead));
            item.MouseEnter += delegate(object s, MouseEventArgs e) { actions.Visibility = Visibility.Visible; };
            item.MouseLeave += delegate(object s, MouseEventArgs e) { actions.Visibility = Visibility.Hidden; };
            return item;
        }

        /// <summary>悬停图标定义：字形 + 提示 + 点击处理。</summary>
        public sealed class ActionDef
        {
            public string Glyph { get; set; }
            public string Tip { get; set; }
            public RoutedEventHandler Click { get; set; }
            public ActionDef(string glyph, string tip, RoutedEventHandler click)
            { Glyph = glyph; Tip = tip; Click = click; }
        }

        /// <summary>轻量文本输入对话框（重命名等），返回 null=取消。避免为一次输入引入完整对话框框架。</summary>
        public static string PromptText(Window owner, string title, string defaultValue)
        {
            return PromptText(owner, title, defaultValue, null);
        }

        /// <summary>
        /// 带校验的文本输入：validate 返回 null 表示通过，否则返回给用户看的错误文案。
        /// 校验失败时保持对话框打开并显示错误，不再让非法名称/空值静默写入模型。
        /// </summary>
        public static string PromptText(Window owner, string title, string defaultValue, Func<string, string> validate)
        {
            Window dlg = new Window
            {
                Title = title,
                Width = 380, Height = 150,
                MinWidth = 340, MinHeight = 150,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = owner,
                ResizeMode = ResizeMode.CanResizeWithGrip,
                Background = Brushes.White
            };
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Margin = new Thickness(16, 14, 16, 12);
            TextBox tb = Input(defaultValue ?? string.Empty);
            tb.Margin = new Thickness(0, 6, 0, 4);
            Grid.SetRow(tb, 1);
            g.Children.Add(tb);

            TextBlock error = new TextBlock
            {
                Foreground = B(Color.FromRgb(0xC0, 0x39, 0x2B)),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(error, 2);
            g.Children.Add(error);

            StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            string result = null;
            Button ok = PrimaryButton("确定", delegate(object s, RoutedEventArgs e)
            {
                string text = tb.Text ?? string.Empty;
                string problem = validate == null ? null : validate(text);
                if (!string.IsNullOrEmpty(problem)) { error.Text = problem; return; }
                result = text;
                dlg.DialogResult = true;
            });
            Button cancel = SmallButton("取消", delegate(object s, RoutedEventArgs e) { dlg.DialogResult = false; }, 56);
            bar.Children.Add(cancel);
            bar.Children.Add(ok);
            Grid.SetRow(bar, 3);
            g.Children.Add(bar);
            dlg.Content = g;
            tb.Focus();
            tb.SelectAll();
            bool? shown = dlg.ShowDialog();
            return shown == true ? result : null;
        }

        /// <summary>
        /// 设置页侧边分类导航样式：淡蓝底、圆角条目、选中主色块 + 加粗，hover 淡蓝。
        /// 消除 WPF 默认 ListBox 的灰白方块 + 系统蓝高亮（与 Studio 统一视觉冲突）。
        /// </summary>
        public static Style NavListStyle()
        {
            const string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='{x:Type ListBox}'>" +
                "  <Setter Property='Background' Value='#FFF1F5F9'/>" +
                "  <Setter Property='BorderThickness' Value='0'/>" +
                "  <Setter Property='Padding' Value='6'/>" +
                "  <Setter Property='ItemContainerStyle'><Setter.Value>" +
                "    <Style TargetType='{x:Type ListBoxItem}'>" +
                "      <Setter Property='Margin' Value='2,1,2,1'/>" +
                "      <Setter Property='Padding' Value='10,8,10,8'/>" +
                "      <Setter Property='Template'><Setter.Value>" +
                "        <ControlTemplate TargetType='{x:Type ListBoxItem}'>" +
                "          <Border x:Name='Bg' Background='Transparent' CornerRadius='5' Cursor='Hand' " +
                "            Padding='{TemplateBinding Padding}' Margin='{TemplateBinding Margin}'>" +
                "            <ContentPresenter x:Name='CP' VerticalAlignment='Center' " +
                "              TextElement.FontSize='12' TextElement.Foreground='#475569'/>" +
                "          </Border>" +
                "          <ControlTemplate.Triggers>" +
                "            <Trigger Property='IsSelected' Value='True'>" +
                "              <Setter TargetName='Bg' Property='Background' Value='#FFDBEAFE'/>" +
                "              <Setter TargetName='CP' Property='TextElement.Foreground' Value='#FF2563EB'/>" +
                "              <Setter TargetName='CP' Property='TextElement.FontWeight' Value='SemiBold'/>" +
                "            </Trigger>" +
                "            <Trigger Property='IsMouseOver' Value='True'>" +
                "              <Setter TargetName='Bg' Property='Background' Value='#FFEFF6FF'/>" +
                "              <Setter TargetName='CP' Property='TextElement.Foreground' Value='#FF1D4ED8'/>" +
                "            </Trigger>" +
                "          </ControlTemplate.Triggers>" +
                "        </ControlTemplate>" +
                "      </Setter.Value></Setter>" +
                "    </Style>" +
                "  </Setter.Value></Setter>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        /// <summary>
        /// 现代 TabControl 样式：标签栏白底 + 选中项主色下划线 + hover 变色，内容区无老式凸起边框。
        /// 用完整 ControlTemplate（上次仅用 Style Trigger 改色失败：选中文字变白但背景没变）。
        /// </summary>
        public static Style ModernTabControlStyle()
        {
            const string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='{x:Type TabControl}'>" +
                "  <Setter Property='BorderThickness' Value='0'/>" +
                "  <Setter Property='Template'><Setter.Value>" +
                "    <ControlTemplate TargetType='{x:Type TabControl}'>" +
                "      <Grid Background='#FFFFFFFF'>" +
                "        <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='*'/></Grid.RowDefinitions>" +
                "        <Border Grid.Row='0' Background='#FFFFFFFF' BorderBrush='#D8DFE9' BorderThickness='0,0,0,1'>" +
                "          <StackPanel IsItemsHost='True' Orientation='Horizontal' Margin='6,0,0,0'/>" +
                "        </Border>" +
                "        <ContentPresenter Grid.Row='1' ContentSource='SelectedContent'/>" +
                "      </Grid>" +
                "    </ControlTemplate>" +
                "  </Setter.Value></Setter>" +
                "  <Setter Property='ItemContainerStyle'><Setter.Value>" +
                "    <Style TargetType='{x:Type TabItem}'>" +
                "      <Setter Property='Template'><Setter.Value>" +
                "        <ControlTemplate TargetType='{x:Type TabItem}'>" +
                "          <Border Background='Transparent' Cursor='Hand' Padding='0' Margin='0'>" +
                "            <Grid>" +
                "              <ContentPresenter x:Name='CP' ContentSource='Header' HorizontalAlignment='Center' " +
                "                VerticalAlignment='Center' Margin='13,9,13,9' " +
                "                TextElement.FontSize='11.5' TextElement.Foreground='#64748B'/>" +
                "              <Border x:Name='UL' Height='2' VerticalAlignment='Bottom' Background='Transparent'/>" +
                "            </Grid>" +
                "          </Border>" +
                "          <ControlTemplate.Triggers>" +
                "            <Trigger Property='IsSelected' Value='True'>" +
                "              <Setter TargetName='CP' Property='TextElement.Foreground' Value='#2563EB'/>" +
                "              <Setter TargetName='CP' Property='TextElement.FontWeight' Value='SemiBold'/>" +
                "              <Setter TargetName='UL' Property='Background' Value='#2563EB'/>" +
                "            </Trigger>" +
                "            <Trigger Property='IsMouseOver' Value='True'>" +
                "              <Setter TargetName='CP' Property='TextElement.Foreground' Value='#1D4ED8'/>" +
                "            </Trigger>" +
                "          </ControlTemplate.Triggers>" +
                "        </ControlTemplate>" +
                "      </Setter.Value></Setter>" +
                "    </Style>" +
                "  </Setter.Value></Setter>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        /// <summary>
        /// 顶部主工作区 TabControl（常规/多语言/Lua/打包文件）：比 ModernTabControlStyle 更大气——
        /// 42px 高标签、13px 字号、选中淡蓝底 + 品牌蓝下划线、hover 反馈，内容区无老式边框。
        /// </summary>
        public static Style ModernTopTabControlStyle()
        {
            const string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='{x:Type TabControl}'>" +
                "  <Setter Property='BorderThickness' Value='0'/>" +
                "  <Setter Property='Padding' Value='0'/>" +
                "  <Setter Property='Template'><Setter.Value>" +
                "    <ControlTemplate TargetType='{x:Type TabControl}'>" +
                "      <Grid Background='#FFFFFFFF'>" +
                "        <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='*'/></Grid.RowDefinitions>" +
                "        <StackPanel Grid.Row='0' IsItemsHost='True' Orientation='Horizontal' Margin='10,0,0,0'>" +
                "          <StackPanel.Background><SolidColorBrush Color='Transparent'/></StackPanel.Background>" +
                "        </StackPanel>" +
                "        <ContentPresenter Grid.Row='1' ContentSource='SelectedContent'/>" +
                "      </Grid>" +
                "    </ControlTemplate>" +
                "  </Setter.Value></Setter>" +
                "  <Setter Property='ItemContainerStyle'><Setter.Value>" +
                "    <Style TargetType='{x:Type TabItem}'>" +
                "      <Setter Property='MinHeight' Value='42'/>" +
                "      <Setter Property='Padding' Value='0'/>" +
                "      <Setter Property='Margin' Value='0,4,6,0'/>" +
                "      <Setter Property='Template'><Setter.Value>" +
                "        <ControlTemplate TargetType='{x:Type TabItem}'>" +
                "          <Border x:Name='Bg' Background='Transparent' Cursor='Hand' CornerRadius='6,6,0,0'>" +
                "            <Grid>" +
                "              <ContentPresenter x:Name='CP' ContentSource='Header' HorizontalAlignment='Center' " +
                "                VerticalAlignment='Center' Margin='18,0,18,0' " +
                "                TextElement.FontSize='13' TextElement.Foreground='#64748B'/>" +
                "              <Border x:Name='UL' Height='3' VerticalAlignment='Bottom' Margin='10,0,10,0' " +
                "                Background='Transparent' CornerRadius='3,3,0,0'/>" +
                "            </Grid>" +
                "          </Border>" +
                "          <ControlTemplate.Triggers>" +
                "            <Trigger Property='IsMouseOver' Value='True'>" +
                "              <Setter TargetName='Bg' Property='Background' Value='#F1F5F9'/>" +
                "              <Setter TargetName='CP' Property='TextElement.Foreground' Value='#1D4ED8'/>" +
                "            </Trigger>" +
                "            <Trigger Property='IsSelected' Value='True'>" +
                "              <Setter TargetName='Bg' Property='Background' Value='#EFF6FF'/>" +
                "              <Setter TargetName='CP' Property='TextElement.Foreground' Value='#2563EB'/>" +
                "              <Setter TargetName='CP' Property='TextElement.FontWeight' Value='SemiBold'/>" +
                "              <Setter TargetName='UL' Property='Background' Value='#2563EB'/>" +
                "            </Trigger>" +
                "          </ControlTemplate.Triggers>" +
                "        </ControlTemplate>" +
                "      </Setter.Value></Setter>" +
                "    </Style>" +
                "  </Setter.Value></Setter>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        /// <summary>
        /// 左侧竖排 TabControl：标签栏固定在左侧 88px、内容在右，解决顶部横排在窄面板里
        /// "控件箱/元素大纲/属性编辑/主题"显示不全被截断的问题。
        /// </summary>
        public static Style ModernVerticalTabControlStyle(double navWidth = 92)
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='{x:Type TabControl}'>" +
                "  <Setter Property='BorderThickness' Value='0'/>" +
                "  <Setter Property='TabStripPlacement' Value='Left'/>" +
                "  <Setter Property='Template'><Setter.Value>" +
                "    <ControlTemplate TargetType='{x:Type TabControl}'>" +
                "      <Grid Background='#FFFFFFFF'>" +
                "        <Grid.ColumnDefinitions>" +
                "          <ColumnDefinition Width='" + navWidth.ToString(System.Globalization.CultureInfo.InvariantCulture) + "'/>" +
                "          <ColumnDefinition Width='*'/>" +
                "        </Grid.ColumnDefinitions>" +
                "        <Border Grid.Column='0' Background='#F8FAFC' BorderBrush='#D8DFE9' BorderThickness='0,0,1,0'>" +
                "          <StackPanel IsItemsHost='True' Orientation='Vertical' Margin='0,8,0,0'/>" +
                "        </Border>" +
                "        <ContentPresenter Grid.Column='1' ContentSource='SelectedContent'/>" +
                "      </Grid>" +
                "    </ControlTemplate>" +
                "  </Setter.Value></Setter>" +
                "  <Setter Property='ItemContainerStyle'><Setter.Value>" +
                "    <Style TargetType='{x:Type TabItem}'>" +
                "      <Setter Property='Template'><Setter.Value>" +
                "        <ControlTemplate TargetType='{x:Type TabItem}'>" +
                "          <Border x:Name='Bg' Background='Transparent' Cursor='Hand' Margin='4,2,4,2' CornerRadius='5'>" +
                "            <Grid>" +
                "              <ContentPresenter x:Name='CP' ContentSource='Header' HorizontalAlignment='Center' " +
                "                VerticalAlignment='Center' Margin='6,10,6,10' " +
                "                TextElement.FontSize='12' TextElement.Foreground='#64748B'/>" +
                "              <Border x:Name='Bar' Width='3' HorizontalAlignment='Left' " +
                "                VerticalAlignment='Stretch' Background='Transparent' CornerRadius='2'/>" +
                "            </Grid>" +
                "          </Border>" +
                "          <ControlTemplate.Triggers>" +
                "            <Trigger Property='IsSelected' Value='True'>" +
                "              <Setter TargetName='Bg' Property='Background' Value='#EFF6FF'/>" +
                "              <Setter TargetName='CP' Property='TextElement.Foreground' Value='#2563EB'/>" +
                "              <Setter TargetName='CP' Property='TextElement.FontWeight' Value='SemiBold'/>" +
                "              <Setter TargetName='Bar' Property='Background' Value='#2563EB'/>" +
                "            </Trigger>" +
                "            <Trigger Property='IsMouseOver' Value='True'>" +
                "              <Setter TargetName='Bg' Property='Background' Value='#F1F5F9'/>" +
                "              <Setter TargetName='CP' Property='TextElement.Foreground' Value='#1D4ED8'/>" +
                "            </Trigger>" +
                "          </ControlTemplate.Triggers>" +
                "        </ControlTemplate>" +
                "      </Setter.Value></Setter>" +
                "    </Style>" +
                "  </Setter.Value></Setter>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        /// <summary>紧凑图标按钮（幽灵风格）：用于列表项悬停操作、工具栏角落。</summary>
        public static Button IconButton(string glyph, string tip, RoutedEventHandler click)
        {
            Button b = MakeButton(glyph, click, 0, "ghost");
            b.MinWidth = 0;
            b.Width = 26;
            b.Height = 26;
            b.Margin = new Thickness(2, 0, 0, 0);
            b.Padding = new Thickness(0);
            b.FontSize = 13;
            b.ToolTip = tip;
            return b;
        }

        /// <summary>列表项容器（页面/动作行）：带分隔线、充足 padding。</summary>
        public static Border ListRow(string primary, string secondary, bool selected)
        {
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            TextBlock p = new TextBlock
            {
                Text = primary,
                FontSize = 12,
                Foreground = B(Ink),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetRow(p, 0);
            g.Children.Add(p);
            if (!string.IsNullOrEmpty(secondary))
            {
                TextBlock s = new TextBlock
                {
                    Text = secondary,
                    FontSize = 10,
                    Foreground = B(Muted),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                Grid.SetRow(s, 1);
                g.Children.Add(s);
            }
            return new Border
            {
                Background = selected ? B(PageHead) : Brushes.Transparent,
                BorderBrush = B(Line),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 7, 8, 7),
                Child = g
            };
        }
    }
}
