using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using SetupCraft.Core.Model;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 组件编辑对话框：名称/说明/默认选中/必选 + 勾选归属本组件的安装动作。
    /// 归属关系写入 InstallAction.Feature（唯一事实源），供 PlanCompiler 裁剪。
    /// </summary>
    public sealed class FeatureDialog : Window
    {
        private readonly FeatureModel _feature;
        private readonly List<InstallAction> _actions;
        private readonly TextBox _name, _desc;
        private readonly CheckBox _defaultSel, _required, _hidden, _showDuringInstall;
        private readonly StackPanel _actionList;

        public FeatureDialog(FeatureModel feature, List<InstallAction> actions)
        {
            _feature = feature;
            _actions = actions;
            Title = "编辑组件 — " + (feature.Name ?? "");
            Width = 460;
            // 高度随内容自适应：内容不多时按钮就紧贴内容，不再孤零零杵在大片空白右下角
            SizeToContent = SizeToContent.Height;
            MaxHeight = 620;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            Background = StudioUi.B(StudioUi.Surface);

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border header = StudioUi.PanelHeader("组件设置", StudioUi.PageHead, feature.Id);
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            StackPanel body = new StackPanel { Margin = new Thickness(16, 12, 16, 8) };
            _name = StudioUi.Input(feature.Name);
            _desc = StudioUi.Input(feature.Description);
            _defaultSel = new CheckBox { Content = "默认选择", IsChecked = feature.SelectedByDefault, Margin = new Thickness(0, 4, 0, 4) };
            _required = new CheckBox { Content = "必选（用户不可取消）", IsChecked = feature.Required, Margin = new Thickness(0, 4, 0, 4) };
            _hidden = new CheckBox { Content = "隐藏（仅设计器列表不显示，不影响安装）", IsChecked = feature.Hidden, Margin = new Thickness(0, 4, 0, 4) };
            _showDuringInstall = new CheckBox { Content = "安装时显示（在选择组件页出现；不勾则静默安装、用户看不到）", IsChecked = feature.ShowDuringInstall, Margin = new Thickness(0, 4, 0, 4) };
            body.Children.Add(StudioUi.FieldRow("名称", _name));
            body.Children.Add(StudioUi.FieldRow("说明", _desc));
            body.Children.Add(_defaultSel);
            body.Children.Add(_required);
            body.Children.Add(_hidden);
            body.Children.Add(_showDuringInstall);
            body.Children.Add(StudioUi.SectionTitle("归属本组件的安装动作"));
            body.Children.Add(StudioUi.Hint("勾选的动作在用户选中本组件时安装；未归属的动作总是安装。"));
            _actionList = new StackPanel();
            foreach (InstallAction a in actions)
            {
                CheckBox cb = new CheckBox
                {
                    Content = a.Id + "  ·  " + a.Kind,
                    IsChecked = string.Equals(a.Feature, feature.Id, StringComparison.Ordinal),
                    Tag = a,
                    Margin = new Thickness(16, 2, 0, 2),
                    FontSize = 11
                };
                _actionList.Children.Add(cb);
            }
            body.Children.Add(_actionList);
            sv.Content = body;
            Grid.SetRow(sv, 1);
            root.Children.Add(sv);

            // 底部操作条：顶部分隔线 + 一致的按钮高度；标准顺序"取消(描边) → 确定(主色实心)"
            Border footer = new Border
            {
                Background = StudioUi.B(StudioUi.Surface),
                BorderBrush = StudioUi.B(StudioUi.Line),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(16, 10, 16, 12)
            };
            StackPanel bar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Button cancel = StudioUi.GhostButton("取消", delegate(object s, RoutedEventArgs e) { DialogResult = false; Close(); }, 76);
            cancel.Margin = new Thickness(0, 0, 8, 0);
            Button ok = StudioUi.PrimaryButton("确定", OnOk);
            ok.MinWidth = 88;
            bar.Children.Add(cancel);
            bar.Children.Add(ok);
            footer.Child = bar;
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            Content = root;
        }

        private void OnOk(object sender, RoutedEventArgs e)
        {
            _feature.Name = string.IsNullOrWhiteSpace(_name.Text) ? "未命名组件" : _name.Text.Trim();
            _feature.Description = _desc.Text ?? string.Empty;
            _feature.SelectedByDefault = _defaultSel.IsChecked == true;
            _feature.Required = _required.IsChecked == true;
            _feature.Hidden = _hidden.IsChecked == true;
            _feature.ShowDuringInstall = _showDuringInstall.IsChecked == true;

            // 唯一事实源：InstallAction.Feature。先解除本组件旧绑定，再按勾选重建。
            // E6：不再维护 FeatureModel.ActionIds 冗余缓存——编译只看 InstallAction.Feature，
            // 双源只会制造"改了缓存却不生效"的空壳错觉（旧工程 JSON 里的 actionIds 仍兼容读取，但不再写新值）。
            foreach (InstallAction a in _actions)
            {
                CheckBox cb = FindCheckBox(a);
                bool checkedNow = cb != null && cb.IsChecked == true;
                if (string.Equals(a.Feature, _feature.Id, StringComparison.Ordinal) && !checkedNow)
                    a.Feature = string.Empty;
                else if (checkedNow)
                    a.Feature = _feature.Id;
            }
            DialogResult = true;
            Close();
        }

        private CheckBox FindCheckBox(InstallAction a)
        {
            foreach (object o in _actionList.Children)
            {
                CheckBox cb = o as CheckBox;
                if (cb != null && ReferenceEquals(cb.Tag, a)) return cb;
            }
            return null;
        }
    }
}
