using System;
using System.Collections.Generic;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Core.Serialization;
using SetupCraft.Pack;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// v2.1 卸载导引页链路单测：Studio 开关/自定义页 → manifest 变量 → 卸载清单 → 默认页生成器。
    /// 全部是纯函数级断言，不依赖真机窗口（WPF 向导界面的真机验证由 build/verify-uninstall-wizard.ps1 覆盖）。
    /// </summary>
    public class UninstallWizardTests
    {
        [Fact]
        public void Settings_DefaultWizardOn_EmptyCustomPages()
        {
            StudioProject p = new StudioProject();
            Assert.True(p.EnableUninstallWizard); // 默认写死的卸载导引页
            Assert.NotNull(p.UninstallPages);
            Assert.Empty(p.UninstallPages);
            Assert.True(p.ConfirmOnUninstall); // 旧开关零回归
        }

        [Fact]
        public void Settings_RoundTrip_PreservesWizardFlagAndPages()
        {
            StudioProject p = new StudioProject();
            p.EnableUninstallWizard = true;
            PageModel page = new PageModel();
            page.Id = "uninstall-custom";
            page.Title = "自定义卸载页";
            PageElement label = new PageElement();
            label.Id = "lead";
            label.Type = ElementTypes.Label;
            label.Text = "再见";
            page.Elements.Add(label);
            p.UninstallPages.Add(page);

            StudioProject r = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(p));
            Assert.True(r.EnableUninstallWizard);
            Assert.Single(r.UninstallPages);
            Assert.Equal("uninstall-custom", r.UninstallPages[0].Id);
            Assert.Equal("自定义卸载页", r.UninstallPages[0].Title);
            Assert.Single(r.UninstallPages[0].Elements);
            Assert.Equal("再见", r.UninstallPages[0].Elements[0].Text);
        }

        [Fact]
        public void Settings_OldProjectWithoutField_DefaultsWizardOn()
        {
            string old = "{\"schemaVersion\":1,\"project\":{\"appName\":\"旧工程\"}}";
            StudioProject r = ProjectSerializer.Deserialize(old);
            Assert.True(r.EnableUninstallWizard);
            Assert.NotNull(r.UninstallPages);
            Assert.Empty(r.UninstallPages);
        }

        [Fact]
        public void Manifest_WizardConfig_InjectedIntoVariables()
        {
            StudioProject p = new StudioProject();
            p.EnableUninstallWizard = true;
            PageModel page = new PageModel();
            page.Id = "uninstall-custom";
            page.Title = "自定义";
            p.UninstallPages.Add(page);

            ManifestInput m = StudioBuildService.ToManifestInput(p, null);
            Assert.Equal("true", m.Variables.ContainsKey("__enableUninstallWizard") ? m.Variables["__enableUninstallWizard"] : null);
            string pages = m.Variables.ContainsKey("__uninstallPagesJson") ? m.Variables["__uninstallPagesJson"] : null;
            Assert.False(string.IsNullOrEmpty(pages));
            Assert.Contains("uninstall-custom", pages);
        }

        [Fact]
        public void Manifest_WizardOff_StillInjectsFalse_NoPages()
        {
            StudioProject p = new StudioProject();
            p.EnableUninstallWizard = false;
            ManifestInput m = StudioBuildService.ToManifestInput(p, null);
            Assert.Equal("false", m.Variables.ContainsKey("__enableUninstallWizard") ? m.Variables["__enableUninstallWizard"] : null);
            Assert.False(m.Variables.ContainsKey("__uninstallPagesJson"));
        }

        [Fact]
        public void UninstallManifest_ReadsWizardConfigFromContext_AndRoundTrips()
        {
            InstallContext ctx = new InstallContext();
            ctx.Set("__enableUninstallWizard", "true");
            ctx.Set("__uninstallKeepDataText", "请保留配置");
            ctx.Set("__uninstallPagesJson", "{\"pages\":[]}");

            UninstallManifest m = UninstallManifest.FromPlan(new InstallPlan(), ctx);
            Assert.True(m.EnableWizard);
            Assert.Equal("请保留配置", m.KeepDataText);
            Assert.Equal("{\"pages\":[]}", m.PagesJson);

            UninstallManifest r = UninstallManifest.FromJson(m.ToJson());
            Assert.True(r.EnableWizard);
            Assert.Equal("请保留配置", r.KeepDataText);
            Assert.Equal("{\"pages\":[]}", r.PagesJson);
        }

        [Fact]
        public void UninstallManifest_OldJson_DefaultsWizardOff_ZeroRegression()
        {
            string old = "{\"appName\":\"旧工程\",\"steps\":[]}";
            UninstallManifest m = UninstallManifest.FromJson(old);
            Assert.False(m.EnableWizard);
            Assert.Equal(string.Empty, m.KeepDataText);
            Assert.Equal(string.Empty, m.PagesJson);
        }

        [Fact]
        public void DefaultUninstallPages_ConfirmOptionsStart_WithKeepDataCheckbox()
        {
            List<PageModel> pages = DefaultUninstallPages.Create("测试应用", "2.0", null);
            Assert.Equal(3, pages.Count);
            Assert.Equal("uninstall-confirm", pages[0].Id);
            Assert.Equal("uninstall-options", pages[1].Id);
            Assert.Equal("uninstall-start", pages[2].Id);
            Assert.Contains("测试应用 2.0", pages[0].Elements[2].Text); // lead
            Assert.Contains(DefaultUninstallPages.DefaultKeepDataText, pages[1].Elements[3].Text); // detail

            bool hasKeepData = false;
            foreach (PageElement e in pages[1].Elements)
                if (e.Id == "keepData" && e.Type == ElementTypes.CheckBox && e.WriteVar == "keepData") hasKeepData = true;
            Assert.True(hasKeepData, "选项页必须有 keepData 回写勾选框");

            Assert.Contains("uninstall-confirm", DefaultUninstallPages.CreateJson("测试应用", "2.0", null));
        }

        [Fact]
        public void PeIconWriter_ParseIcon_BuildsGroupResource()
        {
            // 最小 ICO：1 帧 4 字节数据，偏移 22（6B 头 + 16B 目录项）。
            byte[] ico = new byte[26];
            ico[2] = 1; ico[4] = 1;             // type=icon, count=1
            ico[6] = 16; ico[7] = 16;           // width/height
            ico[10] = 1; ico[12] = 32;          // planes=1, bitCount=32 (LE u16 @10/@12? 见下按实际布局写)
            ico[14] = 4;                        // bytesInRes=4 (u32 @14..17)
            ico[18] = 22;                       // imageOffset=22 (u32 @18..21)
            ico[22] = 1; ico[23] = 2; ico[24] = 3; ico[25] = 4;

            PeIconWriter.IconData parsed = PeIconWriter.ParseIcon(ico);
            Assert.NotNull(parsed);
            Assert.Single(parsed.Images);
            Assert.Equal((uint)4, parsed.Images[0].BytesInRes);
            Assert.Equal(20, parsed.GroupBytes.Length); // 6 + 1*14
            Assert.Equal((ushort)1, BitConverter.ToUInt16(parsed.GroupBytes, 4)); // count
            Assert.Equal(4u, BitConverter.ToUInt32(parsed.GroupBytes, 6 + 8));   // bytesInRes
            Assert.Equal((ushort)1, BitConverter.ToUInt16(parsed.GroupBytes, 6 + 12)); // nID
        }

        [Fact]
        public void PeIconWriter_ParseIcon_RejectsGarbage()
        {
            Assert.Null(PeIconWriter.ParseIcon(null));
            Assert.Null(PeIconWriter.ParseIcon(new byte[2]));
            Assert.Null(PeIconWriter.ParseIcon(new byte[] { 0, 0, 9, 0, 1, 0 })); // 非 ICO type
        }
    }
}
