using SetupCraft.Core.Model;
using SetupCraft.Studio.Canvas;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Templates;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 许可页按钮"看不见"根因：模板没放设计按钮，运行时靠宿主兜底条补（不是 PageElement，选不中）。
    /// 这里锁定两件事：新模板许可页自带可编辑按钮；老工程可一键补齐。
    /// </summary>
    public class NavButtonVisibilityTests
    {
        [Fact]
        public void StandardTemplate_LicensePage_HasEditableNavButtons()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            PageModel license = null;
            foreach (PageModel page in p.Pages)
                if (page.Id == "license") { license = page; break; }
            Assert.NotNull(license);

            int nav = 0;
            foreach (PageElement e in license.Elements)
            {
                string v = e.Variant ?? string.Empty;
                if (v == "next" || v == "back")
                {
                    nav++;
                    Assert.Equal(ElementTypes.Button, e.Type);
                }
            }
            Assert.Equal(2, nav); // 上一步 + 下一步，均可在属性面板调样式/位置
        }

        [Fact]
        public void LicensePage_HasSingleAcceptCheckbox_NoOverlappingLabel()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            PageModel license = null;
            foreach (PageModel page in p.Pages)
                if (page.Id == "license") { license = page; break; }
            Assert.NotNull(license);

            int checks = 0, labels = 0;
            foreach (PageElement e in license.Elements)
            {
                if (e.Type == ElementTypes.CheckBox && e.Id == "accept")
                {
                    checks++;
                    Assert.Contains("我已阅读并同意许可协议", e.Text ?? string.Empty);
                    Assert.Equal("LicenseAccepted", e.WriteVar);
                }
                if (e.Type == ElementTypes.Label && (e.Text ?? string.Empty).Contains("我已阅读"))
                    labels++;
            }
            Assert.Equal(1, checks);
            Assert.Equal(0, labels); // 旧版独立 Label 与 Check 自带文字叠字
        }

        [Fact]
        public void EnsureNavigationButtons_AddsEditableButtons_AndIsIdempotent()
        {
            Sta.Run(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                StudioProject project = new StudioProject();
                PageModel page = new PageModel();
                page.Id = "custom";
                page.DesignWidth = 640;
                page.DesignHeight = 440;
                page.Elements.Add(new PageElement
                {
                    Id = "title", Type = ElementTypes.Label,
                    X = 40, Y = 40, Width = 400, Height = 40, Text = "标题"
                });
                project.Pages.Add(page);
                vm.LoadProject(project, null);

                StudioCanvas canvas = new StudioCanvas(new UndoStack(), vm);
                canvas.SetPage(page);

                Assert.Equal(2, canvas.EnsureNavigationButtons());
                Assert.Equal(3, page.Elements.Count);
                Assert.Equal(0, canvas.EnsureNavigationButtons()); // 已有导航按钮时不重复加
                Assert.Equal(3, page.Elements.Count);
            });
        }
    }
}
