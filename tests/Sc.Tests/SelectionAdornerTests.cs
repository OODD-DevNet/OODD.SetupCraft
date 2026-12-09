using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using SetupCraft.Studio.Canvas;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Templates;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 选中框不累积回归：不按 Ctrl 连续点不同元素（SelectById=单选），
    /// 画布上应始终只有一个选中框（Adorner），而不是每点一个留一个。
    /// 旧 bug：ApplySelectionAdorner 用 GetAdorners(_pageCanvas) 清理，
    /// 但 adorner 挂在子元素 visual 上 → 取不到 → 旧框累积成"假多选"。
    /// </summary>
    public class SelectionAdornerTests
    {
        [Fact]
        public void ModernTabControlStyle_ParsesAndApplies()
        {
            Sta.Run(delegate
            {
                // XamlReader.Parse 是运行时解析，编译期发现不了 XAML 错误——必须实际调用
                Style style = SetupCraft.Studio.Ui.StudioUi.ModernTabControlStyle();
                Assert.NotNull(style);
                TabControl tabs = new TabControl { Style = style };
                tabs.Items.Add(new TabItem { Header = "页面流" });
                tabs.Items.Add(new TabItem { Header = "组件" });
                Window host = new Window { Width = 300, Height = 200, Content = tabs };
                host.Show();
                try
                {
                    Assert.Equal(2, tabs.Items.Count);
                    // 样式应用后控件仍可用（未抛 XamlParseException）
                    Assert.NotNull(tabs.Template);
                    TabItem item = (TabItem)tabs.Items[0];
                    Assert.NotNull(item.Style ?? tabs.ItemContainerStyle);
                }
                finally { host.Close(); }
            });
        }

        [Fact]
        public void ConsecutiveSingleSelect_LeavesExactlyOneAdorner()
        {
            Sta.Run(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                StudioProject project = BuiltinTemplates.Create("standard");
                vm.LoadProject(project, null);

                StudioCanvas canvas = new StudioCanvas(new UndoStack(), vm);
                Window host = new Window { Width = 800, Height = 600, Content = canvas };
                host.Show();
                try
                {
                    canvas.SetPage(project.Pages[0]);
                    FieldInfo field = typeof(StudioCanvas).GetField("_adorners",
                        BindingFlags.NonPublic | BindingFlags.Instance);
                    Assert.NotNull(field);

                    // 依次单选三个不同元素（模拟不按 Ctrl 连续点击）
                    string[] ids = new string[3];
                    int n = 0;
                    foreach (SetupCraft.Core.Model.PageElement el in project.Pages[0].Elements)
                    {
                        if (n >= 3) break;
                        ids[n++] = el.Id;
                    }
                    Assert.True(n >= 3, "欢迎页应至少有 3 个元素");

                    for (int i = 0; i < n; i++)
                    {
                        canvas.SelectById(ids[i]);
                        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                            delegate() { }, System.Windows.Threading.DispatcherPriority.Loaded);
                        IList<Adorner> adorners = field.GetValue(canvas) as IList<Adorner>;
                        Assert.NotNull(adorners);
                        Assert.Single(adorners);
                        Assert.Equal(1, canvas.SelectionCount);
                    }
                }
                finally
                {
                    host.Close();
                }
            });
        }
    }
}
