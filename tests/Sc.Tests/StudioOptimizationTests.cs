using System;
using System.Collections.Generic;
using System.IO;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Studio.Canvas;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Templates;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>Studio 体验二次优化：缩放、真预览导航、校验器、出包降级提示。</summary>
    public class StudioOptimizationTests
    {
        [Fact]
        public void Canvas_Zoom_HasClamps_AndReset()
        {
            Sta.Run(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                vm.LoadProject(BuiltinTemplates.Create("standard"), null);
                StudioCanvas canvas = new StudioCanvas(new UndoStack(), vm);
                canvas.SetPage(vm.Project.Pages[0]);

                canvas.ZoomIn();
                Assert.True(canvas.Zoom > 1);
                canvas.Zoom100();
                Assert.Equal(1, canvas.Zoom);
                canvas.SetZoom(100, true);
                Assert.Equal(4, canvas.Zoom);
                canvas.SetZoom(0.01, true);
                Assert.Equal(0.25, canvas.Zoom);
            });
        }

        [Fact]
        public void PreviewCommands_NavigatePages_AndCancelRaisesEvent()
        {
            StudioViewModel vm = new StudioViewModel();
            StudioProject p = BuiltinTemplates.Create("standard");
            vm.LoadProject(p, null);
            Assert.True(p.Pages.Count >= 2);
            PageModel first = vm.CurrentPage;

            vm.Context.NextCommand.Execute(null);
            Assert.Same(p.Pages[1], vm.CurrentPage);
            vm.Context.BackCommand.Execute(null);
            Assert.Same(first, vm.CurrentPage);

            bool cancelled = false;
            vm.PreviewCancelRequested += delegate(object s, EventArgs e) { cancelled = true; };
            vm.Context.CancelCommand.Execute(null);
            Assert.True(cancelled);
        }

        [Fact]
        public void ProjectValidator_AcceptsValidProject_AndReportsConcreteErrors()
        {
            string source = Path.Combine(Path.GetTempPath(), "sc-valid-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(source);
                StudioProject p = new StudioProject();
                p.AppName = "Demo"; p.AppVersion = "1.0"; p.Publisher = "Acme";
                PageModel page = new PageModel { Id = "p1", Title = "欢迎" };
                page.Elements.Add(new PageElement { Id = "e1", Type = ElementTypes.Label, Width = 40, Height = 20 });
                p.Pages.Add(page);
                p.Actions.Add(new InstallAction
                {
                    Id = "a1", Kind = ActionKinds.CopyFiles,
                    Params = new Dictionary<string, string>
                    {
                        { "source", "payload" }, { "target", "{InstallDir}" }
                    }
                });
                p.PayloadSources.Add(source);

                List<ValidationIssue> ok = ProjectValidator.Validate(p);
                Assert.Equal(0, ProjectValidator.ErrorCount(ok));

                page.Elements[0].Type = "BogusControl";
                page.Elements.Add(new PageElement { Id = "e1", Type = ElementTypes.Label, Width = 10, Height = 10 });
                p.Hooks.Add(new HookDef { Id = "h1", Point = "badPoint", Command = "" });
                List<ValidationIssue> bad = ProjectValidator.Validate(p);
                Assert.True(ProjectValidator.ErrorCount(bad) >= 3);
                Assert.Contains(bad, i => i.Message.Contains("未知元素类型"));
                Assert.Contains(bad, i => i.Message.Contains("Id 为空或同页重复"));
                Assert.Contains(bad, i => i.Message.Contains("无效钩子时机"));
            }
            finally
            {
                try { Directory.Delete(source, true); } catch { }
            }
        }

        [Fact]
        public void Build_WithoutBootstrapOrRuntime_MarksResultAsDegraded()
        {
            string outDir = Path.Combine(Path.GetTempPath(), "sc-build-degraded-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(outDir);
                StudioProject p = BuiltinTemplates.Create("standard");
                StudioBuildService.Result r = StudioBuildService.Build(p, outDir, null, null);
                Assert.True(r.Ok, r.Message);
                Assert.False(r.Runnable);
                Assert.True(r.Warnings.Count >= 2, "必须明确告诉用户 stub/runtime 都缺失");
                Assert.EndsWith("setup.pkg", r.OutputPath);
                string report = File.ReadAllText(Path.Combine(outDir, "_build", "build-report.txt"));
                Assert.Contains("降级产物", report);
            }
            finally
            {
                try { Directory.Delete(outDir, true); } catch { }
            }
        }
    }
}
