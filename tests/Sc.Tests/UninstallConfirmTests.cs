using System;
using System.IO;
using SetupCraft.Core.Install;
using SetupCraft.Core.Plan;
using SetupCraft.Install;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 卸载确认（防误点）单测：
    /// ① 工程字段默认值（安全默认开）+ JSON 往返；② manifest 注入 confirmOnUninstall 参数；
    /// ③ QuietUninstallString 决策：默认不带 /S（弹确认）、显式 false 带 /S、自定义 quiet 原样。
    /// </summary>
    public class UninstallConfirmTests
    {
        [Fact]
        public void ConfirmOnUninstall_DefaultTrue_SafetyDefault()
        {
            StudioProject p = new StudioProject();
            Assert.True(p.ConfirmOnUninstall);
        }

        [Fact]
        public void ConfirmOnUninstall_RoundTrip()
        {
            StudioProject p = new StudioProject();
            p.ConfirmOnUninstall = false;
            StudioProject r = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(p));
            Assert.False(r.ConfirmOnUninstall);
        }

        [Fact]
        public void OldProject_WithoutKey_DefaultsTrue()
        {
            StudioProject p = new StudioProject();
            string json = ProjectSerializer.Serialize(p).Replace("\"confirmOnUninstall\":true,", string.Empty);
            StudioProject r = ProjectSerializer.Deserialize(json);
            Assert.True(r.ConfirmOnUninstall); // 旧工程也获得卸载确认保护
        }

        [Fact]
        public void Manifest_InjectsConfirmParam()
        {
            StudioProject p = new StudioProject();
            p.CreateUninstaller = true;
            ManifestInput m = StudioBuildService.ToManifestInput(p, null);
            ActionInput un = null;
            foreach (ActionInput a in m.Actions) if (a.Id == "auto-registerUninstall") un = a;
            Assert.NotNull(un);
            Assert.Equal("true", un.Params.ContainsKey("confirmOnUninstall") ? un.Params["confirmOnUninstall"] : null);
        }

        [Fact]
        public void Manifest_ConfirmFalse_InjectsFalse()
        {
            StudioProject p = new StudioProject();
            p.CreateUninstaller = true;
            p.ConfirmOnUninstall = false;
            ManifestInput m = StudioBuildService.ToManifestInput(p, null);
            ActionInput un = null;
            foreach (ActionInput a in m.Actions) if (a.Id == "auto-registerUninstall") un = a;
            Assert.Equal("false", un.Params.ContainsKey("confirmOnUninstall") ? un.Params["confirmOnUninstall"] : null);
        }

        [Fact]
        public void QuietString_DefaultConfirm_NoSilentSwitch()
        {
            // 默认（confirm=true）：QuietUninstallString 不带 /S → 控制面板卸载走确认框。
            string q = RegisterUninstallExecutor.BuildQuietUninstallString("\"C:\\App\\uninstall.exe\"", "", "true");
            Assert.Equal("\"C:\\App\\uninstall.exe\"", q);
            Assert.DoesNotContain("/S", q);
        }

        [Fact]
        public void QuietString_ConfirmFalse_KeepsSilentSwitch()
        {
            string q = RegisterUninstallExecutor.BuildQuietUninstallString("\"C:\\App\\uninstall.exe\"", "", "false");
            Assert.Equal("\"C:\\App\\uninstall.exe\" /S", q);
        }

        [Fact]
        public void QuietString_ExplicitQuiet_UsedAsIs()
        {
            string q = RegisterUninstallExecutor.BuildQuietUninstallString("\"C:\\App\\uninstall.exe\"", "custom /S /x", "true");
            Assert.Equal("custom /S /x", q);
        }

        [Fact]
        public void ComputeEstimatedSizeKb_MeasuresDirectory_AndHandlesMissing()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sc-estsize-" + Guid.NewGuid().ToString("N"));
            try
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.Combine(dir, "sub"));
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "a.bin"), new string('x', 2048));
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "sub", "b.bin"), new string('y', 1024));
                string kb = RegisterUninstallExecutor.ComputeEstimatedSizeKb(dir, null);
                Assert.Equal("3", kb); // 3072 bytes -> 3 KB (向上取整)

                // 空参数 / 不存在路径 → 空串（不写 EstimatedSize）
                Assert.Equal(string.Empty, RegisterUninstallExecutor.ComputeEstimatedSizeKb(string.Empty, string.Empty));
                Assert.Equal(string.Empty, RegisterUninstallExecutor.ComputeEstimatedSizeKb(null, null));
            }
            finally { try { System.IO.Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void BuildModifyCommand_PrefillsOriginalInstallDir()
        {
            // 控制面板「更改/修复」必须带 /D=<原安装目录>，让欢迎页预填原路径，
            // 用户不必重新选择；同时带 /Set:__requestModify=true 请求组件增量维护。
            string cmd = RegisterUninstallExecutor.BuildModifyCommand(
                "C:\\App\\setup.exe", "C:\\Program Files\\My App");
            Assert.Contains("/D=\"C:\\Program Files\\My App\"", cmd);
            Assert.Contains("/Set:__requestModify=true", cmd);
            Assert.StartsWith("\"C:\\App\\setup.exe\"", cmd);

            // installDir 为空 / 未展开占位符 → 不带 /D（向后兼容，避免写入无效路径）。
            string noDir = RegisterUninstallExecutor.BuildModifyCommand("C:\\App\\setup.exe", "");
            Assert.DoesNotContain("/D=", noDir);
            Assert.Contains("/Set:__requestModify=true", noDir);
            string placeholder = RegisterUninstallExecutor.BuildModifyCommand("C:\\App\\setup.exe", "{InstallDir}");
            Assert.DoesNotContain("/D=", placeholder);
        }

        [Fact]
        public void ResolveModifyPath_CopiesPackageIntoInstallDir_Durable()
        {
            // 用户删掉下载的 setup.exe 后仍能"更改"：ModifyPath 必须指向安装目录内的持久副本。
            string root = Path.Combine(Path.GetTempPath(), "sc-modifypath-" + Guid.NewGuid().ToString("N"));
            string installDir = Path.Combine(root, "Installed");
            string package = Path.Combine(root, "download", "setup.exe");
            try
            {
                Directory.CreateDirectory(installDir);
                Directory.CreateDirectory(Path.GetDirectoryName(package));
                File.WriteAllBytes(package, new byte[] { 1, 2, 3, 4 }); // 模拟原始安装包

                PlanAction a = new PlanAction();
                a.Args["installLocation"] = installDir;
                InstallContext ctx = new InstallContext();
                ctx.Set("payloadPackage", package);

                string modifyPath = RegisterUninstallExecutor.ResolveModifyPath(a, ctx, Path.Combine(installDir, "uninstall.exe"));
                Assert.Equal(Path.Combine(installDir, "setup.exe"), modifyPath);
                Assert.True(File.Exists(modifyPath), "持久 setup.exe 副本应已复制到安装目录");
                Assert.Equal(4, new FileInfo(modifyPath).Length);

                // 显式 modifyPath 优先级最高（自定义维护入口不被覆盖）
                PlanAction explicitA = new PlanAction();
                explicitA.Args["modifyPath"] = "C:\\Custom\\maintain.exe";
                Assert.Equal("C:\\Custom\\maintain.exe", RegisterUninstallExecutor.ResolveModifyPath(explicitA, ctx, null));
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }
    }
}
