using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Documents;
using SetupCraft.Core.Model;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Canvas;
using SetupCraft.Studio.Templates;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 属性编辑后画布选中框必须保留（用户反馈：属性一改，选中的组件就失焦）。
    /// </summary>
    public class PropEditSelectionTests
    {
        [Fact]
        public void EditingProperty_KeepsSelectionAdorner()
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
                    PageElement target = project.Pages[0].Elements[0];
                    canvas.SelectById(target.Id);
                    FieldInfo field = typeof(StudioCanvas).GetField("_adorners",
                        BindingFlags.NonPublic | BindingFlags.Instance);
                    Assert.Single((IList<Adorner>)field.GetValue(canvas));

                    // 模拟属性变更：命令执行 + 画布重绘（与 MainWindow.ProjectChanged 同路径）
                    vm.Execute(new SetPropertyCommand(target, "prop:FontFamily", "Consolas"));
                    canvas.Render();

                    IList<Adorner> after = (IList<Adorner>)field.GetValue(canvas);
                    Assert.Single(after);
                    Assert.Equal(1, canvas.SelectionCount);
                }
                finally { host.Close(); }
            });
        }
    }
}
