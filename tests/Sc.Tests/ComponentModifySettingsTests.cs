using System;
using System.Collections.Generic;
using SetupCraft.Core.Plan;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// v2.0 Studio 工程设置可视化开关的链路单测：
    /// ① 字段默认值（零回归：默认都关）；② JSON 往返；③ 注入 manifest 变量；
    /// ④ 控制面板更改入口 → ARP 动作 modifyable 参数；⑤ 缺省不注入零回归。
    /// </summary>
    public class ComponentModifySettingsTests
    {
        [Fact]
        public void Settings_DefaultOff_ZeroRegression()
        {
            StudioProject p = new StudioProject();
            Assert.False(p.EnableComponentModify);
            Assert.False(p.ShowModifyInControlPanel);
        }

        [Fact]
        public void Settings_RoundTrip_PreservesBothFlags()
        {
            StudioProject p = new StudioProject();
            p.EnableComponentModify = true;
            p.ShowModifyInControlPanel = true;
            string json = ProjectSerializer.Serialize(p);
            StudioProject r = ProjectSerializer.Deserialize(json);
            Assert.True(r.EnableComponentModify);
            Assert.True(r.ShowModifyInControlPanel);
        }

        [Fact]
        public void Settings_RoundTrip_PreservesControlPanelUrls()
        {
            StudioProject p = new StudioProject();
            p.SupportUrl = "https://example.com/support";
            p.HelpUrl = "https://example.com/help";
            p.UpdateUrl = "https://example.com/update";
            StudioProject r = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(p));
            Assert.Equal("https://example.com/support", r.SupportUrl);
            Assert.Equal("https://example.com/help", r.HelpUrl);
            Assert.Equal("https://example.com/update", r.UpdateUrl);
        }

        [Fact]
        public void Manifest_ControlPanelUrls_InjectedIntoUninstallAction()
        {
            StudioProject p = new StudioProject();
            p.CreateUninstaller = true;
            p.SupportUrl = "https://e.com/s";
            p.HelpUrl = "https://e.com/h";
            p.UpdateUrl = "https://e.com/u";
            ManifestInput m = StudioBuildService.ToManifestInput(p, null);
            ActionInput un = FindAutoUninstall(m);
            Assert.NotNull(un);
            Assert.Equal("https://e.com/s", un.Params.ContainsKey("urlInfoAbout") ? un.Params["urlInfoAbout"] : null);
            Assert.Equal("https://e.com/h", un.Params.ContainsKey("helpLink") ? un.Params["helpLink"] : null);
            Assert.Equal("https://e.com/u", un.Params.ContainsKey("urlUpdateInfo") ? un.Params["urlUpdateInfo"] : null);
        }

        [Fact]
        public void Manifest_EmptyUrls_NotInjected_ZeroRegression()
        {
            StudioProject p = new StudioProject();
            p.CreateUninstaller = true;
            ManifestInput m = StudioBuildService.ToManifestInput(p, null);
            ActionInput un = FindAutoUninstall(m);
            Assert.NotNull(un);
            Assert.False(un.Params.ContainsKey("urlInfoAbout"));
            Assert.False(un.Params.ContainsKey("helpLink"));
            Assert.False(un.Params.ContainsKey("urlUpdateInfo"));
        }

        [Fact]
        public void OldProject_WithoutFlags_DefaultsOff()
        {
            // 旧工程 JSON 无这两个键 → 反序列化默认关（零回归）。
            StudioProject p = new StudioProject();
            string json = ProjectSerializer.Serialize(p);
            string stripped = json.Replace("\"enableComponentModify\":false,", string.Empty)
                                  .Replace("\"showModifyInControlPanel\":false,", string.Empty);
            StudioProject r = ProjectSerializer.Deserialize(stripped);
            Assert.False(r.EnableComponentModify);
            Assert.False(r.ShowModifyInControlPanel);
        }

        [Fact]
        public void Manifest_EnableModify_InjectedAsVariable()
        {
            StudioProject p = new StudioProject();
            p.EnableComponentModify = true;
            ManifestInput m = StudioBuildService.ToManifestInput(p, null);
            Assert.Equal("true", m.Variables["__enableComponentModify"]);
        }

        [Fact]
        public void Manifest_ModifyDisabled_VariableFalse_ZeroRegression()
        {
            StudioProject p = new StudioProject();
            ManifestInput m = StudioBuildService.ToManifestInput(p, null);
            Assert.Equal("false", m.Variables["__enableComponentModify"]);
        }

        private static bool HasAutoUninstallAction(ManifestInput m)
        {
            foreach (ActionInput a in m.Actions)
                if (a.Id == "auto-registerUninstall") return true;
            return false;
        }

        private static ActionInput FindAutoUninstall(ManifestInput m)
        {
            foreach (ActionInput a in m.Actions)
                if (a.Id == "auto-registerUninstall") return a;
            return null;
        }

        [Fact]
        public void ArpModifyEntry_OnlyWhenBothFlagsOn()
        {
            StudioProject p = new StudioProject();
            p.CreateUninstaller = true;
            p.EnableComponentModify = true;
            p.ShowModifyInControlPanel = true;
            ManifestInput m = StudioBuildService.ToManifestInput(p, null);
            Assert.True(HasAutoUninstallAction(m));
            ActionInput un = FindAutoUninstall(m);
            Assert.Equal("true", un.Params.ContainsKey("modifyable") ? un.Params["modifyable"] : null);
        }

        [Fact]
        public void ArpModifyEntry_NotInjected_WhenOnlyOneFlagOn()
        {
            StudioProject p = new StudioProject();
            p.CreateUninstaller = true;
            p.ShowModifyInControlPanel = true; // EnableComponentModify 仍关
            ManifestInput m = StudioBuildService.ToManifestInput(p, null);
            ActionInput un = FindAutoUninstall(m);
            Assert.NotNull(un);
            Assert.False(un.Params.ContainsKey("modifyable"));
        }

        [Fact]
        public void ArpModifyEntry_NotInjected_ByDefault()
        {
            StudioProject p = new StudioProject();
            p.CreateUninstaller = true;
            ManifestInput m = StudioBuildService.ToManifestInput(p, null);
            ActionInput un = FindAutoUninstall(m);
            Assert.NotNull(un);
            Assert.False(un.Params.ContainsKey("modifyable"));
        }
    }
}
