using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using SetupCraft.Core.Model;
using SetupCraft.Studio.Canvas;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Panels;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Templates;
using SetupCraft.Studio.Ui;
using Xunit;

namespace SetupCraft.Tests
{
    public class StudioFieldEditorTests
    {
        [Fact]
        public void VariableCatalog_IncludesBuiltinsAndProjectVariables()
        {
            StudioProject p = BuiltinTemplates.Create("minimal");
            p.Variables["SupportSite"] = "https://example.com";
            string[] names = VariableCatalog.Names(p);
            Assert.Contains("InstallDir", names);
            Assert.Contains("SupportSite", names);
            Assert.Contains("LicenseText", names);
        }

        [Fact]
        public void InsertAtCaret_WrapsVariableTokenAndReplacesSelection()
        {
            Sta.Run(delegate
            {
                TextBox a = new TextBox { Text = "abc" };
                a.SelectionStart = 1;
                StudioFieldEditors.InsertAtCaret(a, "InstallDir", true);
                Assert.Equal("a{InstallDir}bc", a.Text);

                TextBox b = new TextBox { Text = "old" };
                b.SelectionStart = 0;
                b.SelectionLength = 3;
                StudioFieldEditors.InsertAtCaret(b, "AppName", false);
                Assert.Equal("AppName", b.Text);
            });
        }

        [Fact]
        public void PropertySchema_ColorFields_UseColorEditor()
        {
            string[] colorKeys = PropertySchema.OfGroup("颜色").Select(d => d.Key).ToArray();
            Assert.True(colorKeys.Length >= 4);
            Assert.All(PropertySchema.OfGroup("颜色"), d => Assert.Equal(FieldKind.Color, d.EditorKind));
        }

        [Fact]
        public void PropertyPanel_ColorAndVariableFields_HavePickerButtons()
        {
            Sta.Run(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                StudioProject project = BuiltinTemplates.Create("minimal");
                project.Variables["SupportSite"] = "https://example.com";
                vm.LoadProject(project, null);
                StudioCanvas canvas = new StudioCanvas(new UndoStack(), vm);
                canvas.SetPage(project.Pages[0]);
                PropertyPanel panel = new PropertyPanel(vm, canvas);
                canvas.AddElementAt(ElementTypes.Button, new Point(40, 40));

                int colorPickers = CountButtons(panel.PropsPanel, "点击选择颜色；右键清空并沿用主题色");
                int variablePickers = CountButtons(panel.PropsPanel, "从工程变量中选择，插入到光标处");
                Assert.True(colorPickers >= 3, "颜色属性应带颜色选择按钮，实际 " + colorPickers);
                // 属性契约按控件类型过滤：Button 只有绑定变量，不能再显示不支持的 WriteVar。
                Assert.True(variablePickers >= 1, "Binding 应带变量选择按钮，实际 " + variablePickers);
            });
        }

        [Fact]
        public void ProjectSettingsPanel_PathFields_HaveBrowseButtons()
        {
            Sta.Run(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                vm.LoadProject(BuiltinTemplates.Create("minimal"), null);
                ProjectSettingsPanel panel = new ProjectSettingsPanel(vm);
                FieldInfo navField = typeof(ProjectSettingsPanel).GetField("_nav", BindingFlags.Instance | BindingFlags.NonPublic);
                ListBox nav = (ListBox)navField.GetValue(panel);
                nav.SelectedIndex = 1;
                Assert.True(CountButtons(panel, "选择安装后运行的程序") >= 1);
                Assert.True(CountButtons(panel, "选择工作目录") >= 1);
                nav.SelectedIndex = 4;
                Assert.True(CountButtons(panel, "选择 Authenticode pfx 证书") >= 1);
            });
        }

        private static int CountButtons(DependencyObject root, string toolTip)
        {
            int count = 0;
            Button button = root as Button;
            if (button != null && string.Equals(button.ToolTip as string, toolTip, StringComparison.Ordinal)) count++;
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                DependencyObject childObject = child as DependencyObject;
                if (childObject != null) count += CountButtons(childObject, toolTip);
            }
            return count;
        }
    }
}
