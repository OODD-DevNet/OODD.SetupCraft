using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Core.Model;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 组件/Feature 编辑面板（对标 Inno Components / WiX Feature）。
    /// 每个 Feature 可设默认选中/必选，并把安装动作归入该组件；运行时按选择裁剪 Plan。
    /// 纯 UI 编辑，数据落在 StudioProject.Features 与 InstallAction.Feature（MANIFEST 侧）。
    /// </summary>
    public sealed class FeaturePanel : UserControl
    {
        private readonly StudioViewModel _vm;
        private readonly ListBox _list;
        private readonly TextBlock _count;

        public FeaturePanel(StudioViewModel vm)
        {
            _vm = vm;
            DockPanel root = new DockPanel { Background = Brushes.White };

            _count = new TextBlock { Text = "", FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted) };
            Border header = StudioUi.PanelHeader("组件 / Feature", StudioUi.PageHead, "");
            ((Grid)header.Child).Children.Add(_count);
            Grid.SetColumn(_count, 1);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 6) };
            bar.Children.Add(StudioUi.SmallButton("+ 组件", OnAdd, 60));
            bar.Children.Add(StudioUi.SmallButton("编辑", OnEdit, 44));
            bar.Children.Add(StudioUi.SmallButton("删除", OnDelete, 44));
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);

            _list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.White };
            root.Children.Add(_list);

            Content = root;
            _vm.ProjectChanged += delegate(object s, EventArgs e) { Refresh(); };
            Refresh();
        }

        private void Refresh()
        {
            _list.Items.Clear();
            if (_vm.Project == null) return;
            foreach (FeatureModel f in _vm.Project.Features)
            {
                FeatureModel captured = f;
                Grid cell = new Grid();
                cell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                // 复选框：必选项恒定勾选且禁用；其余可勾选切换"默认安装"，比文字标签更直观。
                CheckBox chk = new CheckBox
                {
                    IsChecked = f.Required || f.SelectedByDefault,
                    IsEnabled = !f.Required,
                    ToolTip = f.Required ? "必选组件（始终安装）" : "勾选=默认安装，取消=由用户选择",
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                };
                chk.Checked += delegate(object s, RoutedEventArgs e) { captured.SelectedByDefault = true; };
                chk.Unchecked += delegate(object s, RoutedEventArgs e) { captured.SelectedByDefault = false; };
                Grid.SetColumn(chk, 0);
                cell.Children.Add(chk);

                StackPanel texts = new StackPanel();
                texts.Children.Add(new TextBlock
                {
                    Text = f.Name + (f.Required ? "  （必选）" : "") + (f.Hidden ? "  （已隐藏）" : ""),
                    FontSize = 12,
                    // 隐藏组件弱化显示而非移除：保留编辑入口，否则用户无法再取消隐藏。
                    Foreground = StudioUi.B(f.Hidden ? StudioUi.Muted : StudioUi.Ink)
                });
                texts.Children.Add(new TextBlock
                {
                    Text = f.Description,
                    FontSize = 10,
                    Foreground = StudioUi.B(StudioUi.Muted),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                Grid.SetColumn(texts, 1);
                cell.Children.Add(texts);

                ListBoxItem item = new ListBoxItem();
                item.Content = cell;
                item.Tag = f;
                item.Padding = new Thickness(10, 5, 8, 5);
                item.BorderBrush = StudioUi.B(StudioUi.Line);
                item.BorderThickness = new Thickness(0, 0, 0, 1);
                item.Resources.Add(SystemColors.HighlightBrushKey, StudioUi.B(StudioUi.PageHead));
                _list.Items.Add(item);
            }
            _count.Text = _vm.Project.Features.Count + " 个";
        }

        private FeatureModel Selected()
        {
            ListBoxItem item = _list.SelectedItem as ListBoxItem;
            return item == null ? null : item.Tag as FeatureModel;
        }

        private void OnAdd(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null) return;
            FeatureModel f = new FeatureModel();
            f.Id = "feat-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            f.Name = "新组件 " + (_vm.Project.Features.Count + 1);
            f.Description = "组件说明";
            f.SelectedByDefault = true;
            _vm.Project.Features.Add(f); // Features 增删无需撤销栈也可先落地（命令栈逐步扩展）
            Refresh();
            EditFeature(f);
        }

        private void OnEdit(object sender, RoutedEventArgs e)
        {
            FeatureModel f = Selected();
            if (f != null) EditFeature(f);
        }

        private void EditFeature(FeatureModel f)
        {
            FeatureDialog dlg = new FeatureDialog(f, _vm.Project.Actions) { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true) Refresh();
        }

        private void OnDelete(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null) return;
            FeatureModel f = Selected();
            if (f == null) return;
            _vm.Project.Features.Remove(f);
            foreach (InstallAction a in _vm.Project.Actions)
                if (a.Feature == f.Id) a.Feature = string.Empty; // 解绑动作，避免悬空引用
            Refresh();
        }
    }
}
