using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 外部依赖链面板（v1.3.4）：维护 StudioProject.Prerequisites 列表
    /// （VC++ Redist / .NET Runtime 等需先于主安装部署的第三方运行库）。
    /// 直接改活对象 + NotifyProjectChanged（非命令型工程改动，与 HookPanel/VariablesPanel 同范式）。
    /// 编译时每个 prerequisite 转成 prepare 阶段 extractFiles（释放 PayloadPath）+ run 动作（InstallCommand）。
    /// </summary>
    public sealed class PrerequisitesPanel : UserControl
    {
        private readonly StudioViewModel _vm;
        private readonly ListBox _list;
        private readonly TextBlock _count;

        public PrerequisitesPanel(StudioViewModel vm)
        {
            _vm = vm;
            DockPanel root = new DockPanel { Background = Brushes.White };

            _count = new TextBlock { Text = "", FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted) };
            Border header = StudioUi.PanelHeader("外部依赖 / Prerequisites", StudioUi.ActionHead, "");
            ((Grid)header.Child).Children.Add(_count);
            Grid.SetColumn(_count, 1);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 6) };
            bar.Children.Add(StudioUi.SmallButton("+ 依赖", OnAdd, 62));
            bar.Children.Add(StudioUi.SmallButton("编辑", OnEdit, 44));
            bar.Children.Add(StudioUi.SmallButton("删除", OnDelete, 44));
            bar.Children.Add(StudioUi.SmallButton("上移", OnMoveUp, 44));
            bar.Children.Add(StudioUi.SmallButton("下移", OnMoveDown, 44));
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);

            Border hintBox = new Border
            {
                Background = StudioUi.B(StudioUi.ActionHead),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(8, 0, 8, 4)
            };
            hintBox.Child = StudioUi.Hint(
                "依赖按列表顺序在 prepare→install 阶段执行；失败终止主安装。"
                + " 载荷路径首段目录名须与「打包文件」源目录名一致。检测条件由前置探测写变量，构建期不检测目标机。");
            DockPanel.SetDock(hintBox, Dock.Top);
            root.Children.Add(hintBox);

            _list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.White };
            _list.MouseDoubleClick += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) { OnEdit(s, null); };
            root.Children.Add(_list);

            Content = root;
            _vm.ProjectChanged += delegate(object s, EventArgs e) { Refresh(); };
            Refresh();
        }

        private void Refresh()
        {
            _list.Items.Clear();
            List<Prerequisite> pres = _vm.Project == null ? null : _vm.Project.Prerequisites;
            if (pres != null)
            {
                for (int i = 0; i < pres.Count; i++)
                {
                    Prerequisite p = pres[i];
                    StackPanel cell = new StackPanel();
                    cell.Children.Add(new TextBlock
                    {
                        Text = (i + 1) + ". " + (string.IsNullOrEmpty(p.Name) ? p.Id : p.Name)
                            + (p.RequiresRestart ? "  (需重启)" : ""),
                        FontSize = 12,
                        Foreground = StudioUi.B(StudioUi.Ink)
                    });
                    string detail = string.IsNullOrEmpty(p.InstallCommand) ? "（无安装命令）" : p.InstallCommand;
                    if (!string.IsNullOrEmpty(p.PayloadPath)) detail = "载荷:" + p.PayloadPath + " | " + detail;
                    cell.Children.Add(new TextBlock
                    {
                        Text = detail,
                        FontSize = 10,
                        Foreground = StudioUi.B(StudioUi.Muted),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(0, 2, 0, 0)
                    });
                    if (!string.IsNullOrEmpty(p.When))
                        cell.Children.Add(new TextBlock
                        {
                            Text = "when: " + p.When,
                            FontSize = 10,
                            Foreground = StudioUi.B(StudioUi.Muted),
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            Margin = new Thickness(0, 1, 0, 0)
                        });
                    ListBoxItem item = new ListBoxItem();
                    item.Content = cell;
                    item.Tag = p;
                    item.Padding = new Thickness(10, 5, 8, 5);
                    item.BorderBrush = StudioUi.B(StudioUi.Line);
                    item.BorderThickness = new Thickness(0, 0, 0, 1);
                    _list.Items.Add(item);
                }
            }
            _count.Text = (pres == null ? 0 : pres.Count) + " 个依赖";
        }

        private Prerequisite Selected()
        {
            ListBoxItem item = _list.SelectedItem as ListBoxItem;
            return item == null ? null : item.Tag as Prerequisite;
        }

        private void OnAdd(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null) return;
            Prerequisite p = new Prerequisite();
            p.Id = "prereq-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            p.Name = "新依赖";
            p.InstallCommand = "cmd.exe /c echo install " + p.Id;
            if (_vm.Project.Prerequisites == null)
                _vm.Project.Prerequisites = new List<Prerequisite>();
            PrerequisiteDialog dlg = new PrerequisiteDialog(p) { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true)
            {
                _vm.Project.Prerequisites.Add(p);
                _vm.NotifyProjectChanged();
            }
        }

        private void OnEdit(object sender, RoutedEventArgs e)
        {
            Prerequisite p = Selected();
            if (p == null) return;
            PrerequisiteDialog dlg = new PrerequisiteDialog(p) { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true) _vm.NotifyProjectChanged();
        }

        private void OnDelete(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null || _vm.Project.Prerequisites == null) return;
            Prerequisite p = Selected();
            if (p == null) return;
            _vm.Project.Prerequisites.Remove(p);
            _vm.NotifyProjectChanged();
        }

        private void MoveSelected(int delta)
        {
            if (_vm.Project == null || _vm.Project.Prerequisites == null) return;
            Prerequisite p = Selected();
            if (p == null) return;
            List<Prerequisite> list = _vm.Project.Prerequisites;
            int i = list.IndexOf(p);
            int j = i + delta;
            if (i < 0 || j < 0 || j >= list.Count) return;
            list.RemoveAt(i);
            list.Insert(j, p);
            _vm.NotifyProjectChanged();
            if (j >= 0 && j < _list.Items.Count) _list.SelectedIndex = j;
        }

        private void OnMoveUp(object sender, RoutedEventArgs e) { MoveSelected(-1); }
        private void OnMoveDown(object sender, RoutedEventArgs e) { MoveSelected(1); }
    }
}
