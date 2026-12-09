using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 左栏下半：动作面板（MANIFEST / 安装动作）。只声明"装什么"，无任何视觉属性。
    /// 对齐主流工具：动作参数可在 Studio 内可视化编辑（双击/编辑按钮），不再只能手改 JSON。
    /// 与页面树是两棵独立的树 —— 中间没有交叉箭头（docs/05 §4.4）。
    /// </summary>
    public sealed class ActionPanel : UserControl
    {
        private readonly StudioViewModel _vm;
        private readonly ListBox _list;
        private readonly TextBlock _count;

        public ActionPanel(StudioViewModel vm)
        {
            _vm = vm;
            DockPanel root = new DockPanel { Background = Brushes.White };

            _count = new TextBlock { Text = "", FontSize = 10, Foreground = StudioUi.B(StudioUi.Muted) };
            Border header = StudioUi.PanelHeader("安装动作 · 安装", StudioUi.ActionHead, "");
            ((Grid)header.Child).Children.Add(_count);
            Grid.SetColumn(_count, 1);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            // 显眼的"+ 添加动作"主色按钮：点击弹出动作类型菜单，选中即添加并进入参数编辑
            Button add = StudioUi.SmallButton("+ 添加动作", OnAddMenu, 108);
            add.Background = StudioUi.B(StudioUi.Brand);
            add.Foreground = Brushes.White;
            add.HorizontalAlignment = HorizontalAlignment.Stretch;
            add.Margin = new Thickness(8, 8, 8, 6);
            add.ToolTip = "添加一个安装动作（复制文件 / 快捷方式 / 注册表 / 命令行…）";
            ContextMenu kinds = new ContextMenu();
            foreach (string k in ActionKinds.All())
            {
                string captured = k;
                MenuItem mi = new MenuItem { Header = ActionLabel(k) };
                mi.Click += delegate(object s, RoutedEventArgs e) { AddActionOfKind(captured); };
                kinds.Items.Add(mi);
            }
            add.ContextMenu = kinds;
            DockPanel.SetDock(add, Dock.Top);
            root.Children.Add(add);

            _list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.White, Padding = new Thickness(0, 0, 0, 8) };
            _list.MouseDoubleClick += OnDoubleClick;
            root.Children.Add(_list);

            Content = root;
            _vm.ProjectChanged += delegate(object s, EventArgs e) { Refresh(); };
            Refresh();
        }

        private void Refresh()
        {
            _list.Items.Clear();
            if (_vm.Project == null) return;
            int i = 1;
            foreach (InstallAction a in _vm.Project.Actions)
            {
                InstallAction captured = a;
                string phase = PhasePolicy.Normalize(a.Phase);
                string summary = ActionParamSchema.Summary(a);
                if (phase != PhasePolicy.Install) summary = "[" + phase + "] " + summary;
                ListBoxItem item = StudioUi.HoverActionRow(
                    i.ToString("D2"), ActionLabel(a.Kind), summary,
                    delegate(object s, RoutedEventArgs e) { EditAction(captured); },
                    delegate(object s, RoutedEventArgs e) { _vm.Execute(new DeleteActionCommand(_vm.Project, captured)); });
                item.Tag = a;
                item.Resources[SystemColors.HighlightBrushKey] = StudioUi.B(StudioUi.ActionHead);
                _list.Items.Add(item);
                i++;
            }
            _count.Text = _vm.Project.Actions.Count + " 个";
        }

        private void OnAddMenu(object sender, RoutedEventArgs e)
        {
            Button b = sender as Button;
            if (b != null && b.ContextMenu != null)
            {
                b.ContextMenu.PlacementTarget = b;
                b.ContextMenu.IsOpen = true;
            }
        }

        private void AddActionOfKind(string kind)
        {
            if (_vm.Project == null) return;
            InstallAction a = new InstallAction();
            a.Id = "a-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            a.Kind = kind;
            ActionParamSchema.ApplyDefaults(a);
            _vm.Execute(new AddActionCommand(_vm.Project, a));

            // 新增后直接弹出参数编辑，一步到位（主流工具的"添加动作后配置"体验）
            EditAction(a);
        }

        private static string ActionLabel(string kind)
        {
            if (string.Equals(kind, ActionKinds.CopyFiles, StringComparison.OrdinalIgnoreCase)) return "复制文件";
            if (string.Equals(kind, ActionKinds.WriteRegistry, StringComparison.OrdinalIgnoreCase)) return "写入注册表";
            if (string.Equals(kind, ActionKinds.CreateShortcut, StringComparison.OrdinalIgnoreCase)) return "创建快捷方式";
            if (string.Equals(kind, ActionKinds.SetEnvVar, StringComparison.OrdinalIgnoreCase)) return "设置环境变量";
            if (string.Equals(kind, ActionKinds.RegisterService, StringComparison.OrdinalIgnoreCase)) return "注册服务";
            if (string.Equals(kind, ActionKinds.FileAssociation, StringComparison.OrdinalIgnoreCase)) return "文件关联";
            if (string.Equals(kind, ActionKinds.RegisterUninstall, StringComparison.OrdinalIgnoreCase)) return "注册卸载";
            if (string.Equals(kind, ActionKinds.EnsureDir, StringComparison.OrdinalIgnoreCase)) return "创建目录";
            if (string.Equals(kind, ActionKinds.ExtractFiles, StringComparison.OrdinalIgnoreCase)) return "释放载荷文件";
            if (string.Equals(kind, ActionKinds.DeleteFiles, StringComparison.OrdinalIgnoreCase)) return "删除文件";
            if (string.Equals(kind, ActionKinds.WriteConfig, StringComparison.OrdinalIgnoreCase)) return "写入配置文件";
            if (string.Equals(kind, ActionKinds.Run, StringComparison.OrdinalIgnoreCase)) return "运行命令";
            if (string.Equals(kind, ActionKinds.DeleteRegistryValue, StringComparison.OrdinalIgnoreCase)) return "删除注册表值";
            if (string.Equals(kind, ActionKinds.DeleteShortcut, StringComparison.OrdinalIgnoreCase)) return "删除快捷方式";
            if (string.Equals(kind, ActionKinds.RestoreEnvVar, StringComparison.OrdinalIgnoreCase)) return "恢复环境变量";
            if (string.Equals(kind, ActionKinds.UnregisterService, StringComparison.OrdinalIgnoreCase)) return "注销服务";
            if (string.Equals(kind, ActionKinds.UnregisterUninstall, StringComparison.OrdinalIgnoreCase)) return "注销卸载注册";
            return kind;
        }

        private void OnEdit(object sender, RoutedEventArgs e)
        {
            ListBoxItem item = _list.SelectedItem as ListBoxItem;
            InstallAction a = item == null ? null : item.Tag as InstallAction;
            if (a != null) EditAction(a);
        }

        private void OnDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            ListBoxItem item = (_list.SelectedItem as ListBoxItem);
            if (item == null)
            {
                // 点击命中可能尚未更新选中项：按坐标手动找
                System.Windows.Point pt = e.GetPosition(_list);
                System.Windows.Media.HitTestResult hit = VisualTreeHelper.HitTest(_list, pt);
                DependencyObject obj = hit == null ? null : hit.VisualHit;
                while (obj != null && !(obj is ListBoxItem)) obj = VisualTreeHelper.GetParent(obj);
                item = obj as ListBoxItem;
            }
            InstallAction a = item == null ? null : item.Tag as InstallAction;
            if (a != null) EditAction(a);
        }

        /// <summary>编辑动作参数：对话框操作副本，确定后经命令提交（可撤销、不捕获旧实例）。</summary>
        private void EditAction(InstallAction action)
        {
            if (action == null) return;
            InstallAction copy = new InstallAction();
            copy.Id = action.Id;
            copy.Kind = action.Kind;
            copy.When = action.When;
            copy.RequiresElevation = action.RequiresElevation;
            copy.Phase = action.Phase;
            foreach (KeyValuePair<string, string> kv in action.Params) copy.Params[kv.Key] = kv.Value;

            ActionParamsDialog dlg = new ActionParamsDialog(copy, VariableCatalog.Names(_vm.Project)) { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true)
            {
                _vm.Execute(new UpdateActionParamsCommand(_vm.Project, action, copy.Params, copy.When, copy.RequiresElevation, copy.Phase));
                Refresh();
            }
        }

        private void OnDelete(object sender, RoutedEventArgs e)
        {
            if (_vm.Project == null || _list.SelectedIndex < 0) return;
            ListBoxItem item = _list.SelectedItem as ListBoxItem;
            InstallAction a = item == null ? null : item.Tag as InstallAction;
            if (a != null) _vm.Execute(new DeleteActionCommand(_vm.Project, a));
        }
    }
}
