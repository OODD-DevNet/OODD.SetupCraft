using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 工程变量面板（从工程设置拆出）：维护 {变量名} 占位符的值。
    /// LicenseText 由工程设置的许可文本框单独维护，此处不重复显示、保存时不覆盖它。
    /// 直接改 StudioProject.Variables 活对象，保存时 NotifyProjectChanged。
    /// </summary>
    public sealed class VariablesPanel : UserControl
    {
        private readonly StudioViewModel _vm;
        private readonly StackPanel _varRows;
        private readonly List<TextBox> _varNameBoxes = new List<TextBox>();
        private readonly List<TextBox> _varValueBoxes = new List<TextBox>();
        private readonly TextBlock _status;
        private bool _loading;

        public VariablesPanel(StudioViewModel vm)
        {
            _vm = vm;
            DockPanel root = new DockPanel { Background = Brushes.White };

            Border header = StudioUi.PanelHeader("工程变量 / Variables", StudioUi.ActionHead, "{变量名} 占位符");
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            StackPanel body = new StackPanel { Margin = new Thickness(16, 12, 16, 16) };
            body.Children.Add(StudioUi.Hint(
                "设计页文本里写 {SupportSite}，运行时替换成这里的值。"
                + " 内置可读：{AppName}/{AppVersion}/{Publisher}/{InstallDir}。"
                + " 许可文本 {LicenseText} 在工程设置页维护。"));

            // 表头
            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            head.Children.Add(HeadCell("变量名", 0));
            head.Children.Add(HeadCell("值（支持 {内置变量} 引用）", 1));
            head.Margin = new Thickness(0, 6, 0, 4);
            body.Children.Add(head);

            _varRows = new StackPanel();
            body.Children.Add(_varRows);

            StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 6) };
            bar.Children.Add(StudioUi.SmallButton("+ 添加变量",
                delegate(object s, RoutedEventArgs e) { AddVarRow(string.Empty, string.Empty); }, 96));
            bar.Children.Add(StudioUi.PrimaryButton("保存变量", OnSave));
            body.Children.Add(bar);

            _status = new TextBlock
            {
                FontSize = 11, Foreground = StudioUi.B(StudioUi.Muted),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0)
            };
            body.Children.Add(_status);

            sv.Content = body;
            root.Children.Add(sv);
            Content = root;

            _vm.ProjectChanged += delegate(object s, EventArgs e) { Load(); };
            Load();
        }

        private static TextBlock HeadCell(string text, int column)
        {
            TextBlock t = new TextBlock
            {
                Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold,
                Foreground = StudioUi.B(StudioUi.Muted),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(t, column);
            return t;
        }

        private void Load()
        {
            _loading = true;
            try
            {
                _varRows.Children.Clear();
                _varNameBoxes.Clear();
                _varValueBoxes.Clear();
                if (_vm.Project == null) { _status.Text = "尚未载入工程。"; return; }
                List<string> keys = new List<string>(_vm.Project.Variables.Keys);
                keys.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string key in keys)
                    if (!string.Equals(key, "LicenseText", StringComparison.OrdinalIgnoreCase))
                        AddVarRow(key, _vm.Project.Variables[key] ?? string.Empty);
                _status.Text = "共 " + _varNameBoxes.Count + " 个变量。修改后点「保存变量」写入工程。";
            }
            finally { _loading = false; }
        }

        private void AddVarRow(string name, string value)
        {
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            TextBox nameBox = StudioUi.Input(name);
            TextBox valueBox = StudioUi.Input(value);
            Button del = StudioUi.IconButton("✕", "删除该变量", delegate(object s, RoutedEventArgs e)
            {
                _varNameBoxes.Remove(nameBox);
                _varValueBoxes.Remove(valueBox);
                _varRows.Children.Remove(row);
            });
            Grid.SetColumn(nameBox, 0);
            nameBox.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(valueBox, 1);
            Grid.SetColumn(del, 2);
            row.Children.Add(nameBox);
            row.Children.Add(valueBox);
            row.Children.Add(del);
            row.Margin = new Thickness(0, 0, 0, 6);
            _varRows.Children.Add(row);
            _varNameBoxes.Add(nameBox);
            _varValueBoxes.Add(valueBox);
        }

        private void OnSave(object sender, RoutedEventArgs e)
        {
            if (_loading || _vm.Project == null) return;
            List<string> dynamicKeys = new List<string>();
            foreach (string key in _vm.Project.Variables.Keys)
                if (!string.Equals(key, "LicenseText", StringComparison.OrdinalIgnoreCase)) dynamicKeys.Add(key);
            foreach (string key in dynamicKeys) _vm.Project.Variables.Remove(key);
            int written = 0;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _varNameBoxes.Count && i < _varValueBoxes.Count; i++)
            {
                string key = (_varNameBoxes[i].Text ?? string.Empty).Trim();
                if (key.Length == 0 || string.Equals(key, "LicenseText", StringComparison.OrdinalIgnoreCase)) continue;
                if (!seen.Add(key)) { _status.Text = "变量名重复：" + key + "，已跳过重复项。"; continue; }
                _vm.Project.Variables[key] = _varValueBoxes[i].Text ?? string.Empty;
                written++;
            }
            _vm.NotifyProjectChanged();
            _status.Text = "已保存 " + written + " 个变量到工程。";
        }
    }
}
