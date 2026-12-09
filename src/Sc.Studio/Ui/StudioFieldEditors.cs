using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Studio.Project;

namespace SetupCraft.Studio.Ui
{
    /// <summary>属性输入框旁的专用编辑器：颜色、文件/目录、变量插入。</summary>
    public static class StudioFieldEditors
    {
        public static Grid WithAction(TextBox input, Button action)
        {
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(input, 0);
            grid.Children.Add(input);
            Grid.SetColumn(action, 1);
            grid.Children.Add(action);
            return grid;
        }

        public static Grid Color(TextBox input)
        {
            // U27-3：色块用独立 Border 作为按钮内容，Button 的 hover/pressed 触发器只改按钮底色，
            // 不会覆盖色块本身；空值显示可见占位（白底灰边 + “默认”），如实反映“当前色”。
            Border chip = new Border
            {
                Width = 26,
                Height = 16,
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                SnapsToDevicePixels = true
            };
            Button swatch = StudioUi.SmallButton("", null, 34);
            swatch.Content = chip;
            swatch.Padding = new Thickness(0);
            swatch.ToolTip = "点击选择颜色；右键清空并沿用主题色";
            swatch.Margin = new Thickness(4, 0, 0, 0);
            ColorChanged(input, chip);
            input.TextChanged += delegate(object s, TextChangedEventArgs e) { ColorChanged(input, chip); };
            swatch.Click += delegate(object s, RoutedEventArgs e)
            {
                System.Windows.Forms.ColorDialog dlg = new System.Windows.Forms.ColorDialog
                { AnyColor = true, FullOpen = true };
                string current = input.Text == null ? string.Empty : input.Text.Trim();
                if (current.StartsWith("#", StringComparison.Ordinal))
                {
                    try { dlg.Color = System.Drawing.ColorTranslator.FromHtml(current); }
                    catch { }
                }
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    input.Text = ToHex(dlg.Color);
            };
            swatch.MouseRightButtonUp += delegate(object s, System.Windows.Input.MouseButtonEventArgs e)
            {
                input.Text = string.Empty;
                e.Handled = true;
            };
            return WithAction(input, swatch);
        }

        public static Grid BrowseFile(TextBox input, string title, string filter)
        {
            Button button = StudioUi.SmallButton("浏览…", null, 62);
            button.Margin = new Thickness(4, 0, 0, 0);
            button.ToolTip = title;
            button.Click += delegate(object s, RoutedEventArgs e)
            {
                Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter };
                string current = input.Text == null ? string.Empty : input.Text.Trim();
                if (current.Length > 0 && System.IO.File.Exists(current))
                {
                    dlg.InitialDirectory = System.IO.Path.GetDirectoryName(current);
                    dlg.FileName = System.IO.Path.GetFileName(current);
                }
                if (dlg.ShowDialog(Window.GetWindow(input)) == true) input.Text = dlg.FileName;
            };
            return WithAction(input, button);
        }

        public static Grid BrowseFolder(TextBox input, string title)
        {
            Button button = StudioUi.SmallButton("选择…", null, 62);
            button.Margin = new Thickness(4, 0, 0, 0);
            button.ToolTip = title;
            button.Click += delegate(object s, RoutedEventArgs e)
            {
                string[] picked = MultiFolderPicker.PickFolders(Window.GetWindow(input), title);
                if (picked != null && picked.Length > 0) input.Text = picked[0];
            };
            return WithAction(input, button);
        }

        public static Grid Resource(TextBox input, IEnumerable<ResourceEntry> resources)
        {
            Button button = StudioUi.SmallButton("▾ 资源", null, 62);
            button.Margin = new Thickness(4, 0, 0, 0);
            button.ToolTip = "从工程资源库选择图片";
            ContextMenu menu = new ContextMenu();
            List<ResourceEntry> list = resources == null ? new List<ResourceEntry>() : new List<ResourceEntry>(resources);
            if (list.Count == 0)
            {
                MenuItem empty = new MenuItem { Header = "（资源库为空，请先在顶部“资源库”导入图片）", IsEnabled = false };
                menu.Items.Add(empty);
            }
            foreach (ResourceEntry r in list)
            {
                if (r == null || string.IsNullOrWhiteSpace(r.Key)) continue;
                MenuItem item = new MenuItem { Header = string.IsNullOrEmpty(r.Name) ? r.Key : (r.Name + " (" + r.Key + ")") };
                string token = "res:" + r.Key;
                item.Click += delegate(object s, RoutedEventArgs e) { input.Text = token; input.Focus(); };
                menu.Items.Add(item);
            }
            button.Click += delegate(object s, RoutedEventArgs e) { menu.PlacementTarget = button; menu.IsOpen = true; };
            return WithAction(input, button);
        }

        public static Grid Variable(TextBox input, IEnumerable<string> variables, bool wrapInBraces)
        {
            Button button = StudioUi.SmallButton("▾ 变量", null, 62);
            button.Margin = new Thickness(4, 0, 0, 0);
            button.ToolTip = "从工程变量中选择，插入到光标处";
            ContextMenu menu = new ContextMenu();
            List<string> names = new List<string>(variables ?? new string[0]);
            if (names.Count == 0)
            {
                MenuItem empty = new MenuItem { Header = "（工程暂无变量）", IsEnabled = false };
                menu.Items.Add(empty);
            }
            foreach (string name in names)
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                MenuItem item = new MenuItem { Header = name };
                string captured = name;
                item.Click += delegate(object s, RoutedEventArgs e)
                {
                    InsertAtCaret(input, captured, wrapInBraces);
                };
                menu.Items.Add(item);
            }
            button.Click += delegate(object s, RoutedEventArgs e) { menu.PlacementTarget = button; menu.IsOpen = true; };
            return WithAction(input, button);
        }

        public static void InsertAtCaret(TextBox input, string variableName, bool wrapInBraces)
        {
            if (input == null || string.IsNullOrWhiteSpace(variableName)) return;
            string token = wrapInBraces ? "{" + variableName + "}" : variableName;
            int start = input.SelectionStart;
            int length = input.SelectionLength;
            string text = input.Text ?? string.Empty;
            if (start < 0 || start > text.Length) start = text.Length;
            if (length < 0 || start + length > text.Length) length = 0;
            input.Text = text.Substring(0, start) + token + text.Substring(start + length);
            input.SelectionStart = start + token.Length;
            input.SelectionLength = 0;
            input.Focus();
        }

        private static void ColorChanged(TextBox input, Border chip)
        {
            string text = input.Text == null ? string.Empty : input.Text.Trim();
            if (text.Length == 0)
            {
                chip.Background = Brushes.White;
                chip.BorderBrush = StudioUi.B(StudioUi.Line);
                chip.Child = new TextBlock
                {
                    Text = "默认",
                    FontSize = 8,
                    Foreground = StudioUi.B(StudioUi.Muted),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                return;
            }
            Brush brush = null;
            try { brush = new BrushConverter().ConvertFromString(text) as Brush; }
            catch { brush = null; }
            brush = brush ?? Brushes.White;
            chip.Background = brush;
            chip.BorderBrush = StudioUi.B(StudioUi.Line);
            chip.Child = null;
        }

        private static string ToHex(System.Drawing.Color c)
        {
            return c.A == 255
                ? string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B)
                : string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", c.A, c.R, c.G, c.B);
        }
    }
}
