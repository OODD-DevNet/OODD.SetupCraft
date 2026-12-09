using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Ui;

namespace SetupCraft.Studio.Panels
{
    /// <summary>
    /// 安装动作参数编辑对话框（补"Params 只能手改 JSON"缺口）。
    /// 按 ActionParamSchema 为动作类型生成两列表单；确定时把字段值写回动作的 Params。
    /// 只操作传入的 InstallAction 副本（由调用方在命令里克隆/提交），本对话框不碰撤销栈。
    /// </summary>
    public sealed class ActionParamsDialog : Window
    {
        private readonly InstallAction _action;
        private readonly Dictionary<string, UIElement> _fields = new Dictionary<string, UIElement>();
        private readonly string[] _variables;

        public ActionParamsDialog(InstallAction action, IEnumerable<string> variables = null)
        {
            _action = action;
            _variables = variables == null ? ProjectValidator.KnownVariableNames() : new List<string>(variables).ToArray();
            Title = "编辑动作参数 — " + action.Kind;
            Width = 460;
            Height = 420;
            MinWidth = 380;
            MinHeight = 300;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = StudioUi.B(StudioUi.Shell);

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border header = StudioUi.PanelHeader("动作参数 · " + action.Kind, StudioUi.ActionHead, action.Id);
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            StackPanel body = new StackPanel { Margin = new Thickness(16, 12, 16, 8) };
            body.Children.Add(StudioUi.Hint("支持变量占位符，如 {InstallDir} / {AppName} / {AppVersion}。留空即用默认值。"));

            body.Children.Add(StudioUi.SectionTitle("阶段与执行条件"));
            ComboBox phase = new ComboBox { ItemsSource = PhasePolicy.All, Text = PhasePolicy.Normalize(action.Phase) };
            phase.Tag = "prepare=准备(停服务等) → install=主安装(默认) → finalize=收尾(启动服务等)；编译期按此顺序执行";
            ToolTipService.SetToolTip(phase, phase.Tag);
            _fields["__phase"] = phase;
            body.Children.Add(StudioUi.FieldRow("执行阶段", phase));
            TextBox when = StudioUi.Input(action.When ?? string.Empty);
            when.Tag = "为空=总是执行；支持 PlanCondition 表达式，如 InstallDir != ''";
            ToolTipService.SetToolTip(when, when.Tag);
            _fields["__when"] = when;
            body.Children.Add(StudioUi.FieldRow("条件 (when)", StudioFieldEditors.Variable(when, _variables, true)));
            CheckBox elev = new CheckBox
            {
                Content = "此动作需要管理员权限（影响 Plan.NeedsElevation）",
                IsChecked = action.RequiresElevation,
                Margin = new Thickness(0, 4, 0, 8),
                Foreground = StudioUi.B(StudioUi.Ink)
            };
            _fields["__elev"] = elev;
            body.Children.Add(elev);

            ActionParamField[] fields = ActionParamSchema.FieldsFor(action.Kind);
            if (fields.Length == 0)
            {
                body.Children.Add(StudioUi.Hint("该动作类型没有可配置参数。"));
            }
            else
            {
                body.Children.Add(StudioUi.SectionTitle("参数"));
                foreach (ActionParamField f in fields)
                {
                    string current;
                    if (!action.Params.TryGetValue(f.Key, out current)) current = f.DefaultValue;
                    UIElement editor;
                    if (f.Choices != null && f.Choices.Length > 0)
                    {
                        ComboBox cb = new ComboBox { ItemsSource = f.Choices, Text = current };
                        cb.Tag = f.Hint;
                        ToolTipService.SetToolTip(cb, f.Hint);
                        editor = cb;
                    }
                    else
                    {
                        TextBox tb = StudioUi.Input(current);
                        if (f.Multiline)
                        {
                            tb.AcceptsReturn = true;
                            tb.TextWrapping = TextWrapping.Wrap;
                            tb.Height = 96;
                            tb.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                        }
                        tb.Tag = f.Hint;
                        ToolTipService.SetToolTip(tb, f.Hint);
                        editor = EnhanceEditor(action.Kind, f, tb);
                    }
                    _fields[f.Key] = editor;
                    body.Children.Add(StudioUi.FieldRow(f.Label, editor));
                }
            }
            sv.Content = body;
            Grid.SetRow(sv, 1);
            root.Children.Add(sv);

            StackPanel bar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(12, 10, 12, 12)
            };
            Button ok = StudioUi.PrimaryButton("确定", OnOk);
            Button cancel = StudioUi.SmallButton("取消", delegate(object s, RoutedEventArgs e) { DialogResult = false; Close(); }, 60);
            bar.Children.Add(cancel);
            bar.Children.Add(ok);
            Grid.SetRow(bar, 2);
            root.Children.Add(bar);

            Content = root;
        }

        private UIElement EnhanceEditor(string actionKind, ActionParamField field, TextBox tb)
        {
            string key = field.Key == null ? string.Empty : field.Key.ToLowerInvariant();
            string hint = field.Hint ?? string.Empty;
            if (key == "source" || key == "target" || key == "path" || key == "workingdir" || key == "installlocation")
            {
                bool file = key == "path" || key == "workingdir" ||
                            (key == "target" && (actionKind == "writeConfig" || actionKind == "deleteFiles" || actionKind == "createShortcut"));
                return file
                    ? StudioFieldEditors.BrowseFile(tb, "选择 " + field.Label, "所有文件 (*.*)|*.*")
                    : StudioFieldEditors.BrowseFolder(tb, "选择 " + field.Label);
            }
            if (key == "icon" || key == "imagepath" || key == "uninstaller" || key == "quietuninstaller" || key == "displayicon" || key == "command")
                return StudioFieldEditors.BrowseFile(tb, "选择 " + field.Label, "所有文件 (*.*)|*.*");
            if (key == "capturevar")
                return StudioFieldEditors.Variable(tb, _variables, false);
            if (hint.IndexOf("变量", StringComparison.Ordinal) >= 0 || hint.IndexOf("占位符", StringComparison.Ordinal) >= 0)
                return StudioFieldEditors.Variable(tb, _variables, true);
            return tb;
        }

        private static string TextOf(UIElement c)
        {
            TextBox tb = Find<TextBox>(c);
            if (tb != null) return tb.Text ?? string.Empty;
            ComboBox cb = Find<ComboBox>(c);
            return cb == null ? string.Empty : (cb.Text ?? string.Empty);
        }

        private static T Find<T>(UIElement root) where T : UIElement
        {
            T direct = root as T;
            if (direct != null) return direct;
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                UIElement child = VisualTreeHelper.GetChild(root, i) as UIElement;
                if (child == null) continue;
                T found = Find<T>(child);
                if (found != null) return found;
            }
            return null;
        }

        private void OnOk(object sender, RoutedEventArgs e)
        {
            foreach (KeyValuePair<string, UIElement> kv in _fields)
            {
                if (kv.Key == "__phase") { _action.Phase = PhasePolicy.Normalize(TextOf(kv.Value)); continue; }
                if (kv.Key == "__when") { _action.When = TextOf(kv.Value); continue; }
                if (kv.Key == "__elev")
                {
                    CheckBox cb = kv.Value as CheckBox;
                    _action.RequiresElevation = cb != null && cb.IsChecked == true;
                    continue;
                }
                _action.Params[kv.Key] = TextOf(kv.Value);
            }
            DialogResult = true;
            Close();
        }
    }
}
