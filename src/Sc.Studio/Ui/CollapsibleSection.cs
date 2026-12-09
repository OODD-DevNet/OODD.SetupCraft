using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace SetupCraft.Studio.Ui
{
    /// <summary>
    /// 可折叠分区（Accordion）：点击标题栏展开/收起内容，用于右侧属性区等 Dense 面板。
    /// 默认展开；标题栏带 ▼/▶ 指示与淡色底，收起后只占一行。
    /// 纯 WPF、net48/C#5 兼容，无 XAML。
    /// </summary>
    public sealed class CollapsibleSection : UserControl
    {
        private readonly ToggleButton _header;
        private readonly ContentPresenter _body;
        private readonly TextBlock _arrow;

        public string Title { get { return _header.Tag as string; } }
        public bool IsOpen { get { return _header.IsChecked == true; } set { _header.IsChecked = value; ApplyState(); } }
        public object SectionContent { get { return _body.Content; } set { _body.Content = value; } }

        public CollapsibleSection(string title, object content, bool expanded)
        {
            DockPanel root = new DockPanel { Background = Brushes.White };
            _header = new ToggleButton
            {
                Tag = title,
                IsChecked = expanded,
                Height = 32,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = StudioUi.B(StudioUi.Surface),
                BorderThickness = new Thickness(0, 0, 0, 1),
                BorderBrush = StudioUi.B(StudioUi.Line),
                Padding = new Thickness(10, 0, 10, 0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            Grid hg = new Grid();
            hg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _arrow = new TextBlock { Text = expanded ? "▼" : "▶", FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted), Margin = new Thickness(0, 0, 8, 0) };
            TextBlock label = new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = StudioUi.B(StudioUi.Ink) };
            Grid.SetColumn(_arrow, 0); hg.Children.Add(_arrow);
            Grid.SetColumn(label, 1); hg.Children.Add(label);
            _header.Content = hg;
            _header.Checked += delegate(object s, RoutedEventArgs e) { ApplyState(); };
            _header.Unchecked += delegate(object s, RoutedEventArgs e) { ApplyState(); };
            DockPanel.SetDock(_header, Dock.Top);
            root.Children.Add(_header);

            _body = new ContentPresenter { Content = content };
            root.Children.Add(_body);
            Content = root;
            ApplyState();
        }

        private void ApplyState()
        {
            bool open = _header.IsChecked == true;
            _body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            _arrow.Text = open ? "▼" : "▶";
        }
    }
}
