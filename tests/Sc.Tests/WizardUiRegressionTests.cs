using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Core.Context;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Install;
using SetupCraft.Studio.Project;
using SetupCraft.UI.Wpf.Builder;
using SetupCraft.UI.Wpf.Controls;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 2026-11-20 用户截图三处回归：许可页 CheckBox 重叠、确认页按钮重叠、安装父目录追加默认目录名。
    /// </summary>
    public class WizardUiRegressionTests
    {
        [Fact]
        public void CheckBoxTemplate_BoxAndText_AreInSeparateColumns()
        {
            Sta.Run(delegate
            {
                CheckBox cb = new CheckBox();
                cb.Style = ScStyles.CheckBox;
                cb.Content = "I have read and agree to the license agreement";
                cb.Width = 440;
                cb.Height = 32;
                cb.ApplyTemplate();
                cb.Measure(new Size(440, 32));
                cb.Arrange(new Rect(0, 0, 440, 32));
                cb.UpdateLayout();

                Border box = cb.Template.FindName("Box", cb) as Border;
                ContentPresenter text = cb.Template.FindName("Text", cb) as ContentPresenter;
                Assert.NotNull(box);
                Assert.NotNull(text);
                Point boxOrigin = box.TransformToAncestor(cb).Transform(new Point(0, 0));
                Point textOrigin = text.TransformToAncestor(cb).Transform(new Point(0, 0));
                Assert.True(textOrigin.X >= boxOrigin.X + box.ActualWidth - 0.5,
                    "勾选框与文字必须横向排列，不得压在 license 单词中间");
            });
        }

        [Fact]
        public void ProjectValidator_ReportsOverlappingButtons()
        {
            StudioProject p = new StudioProject();
            PageModel page = new PageModel();
            page.Id = "confirm";
            page.Elements.Add(new PageElement
            {
                Id = "back", Type = ElementTypes.Button, Variant = "back",
                X = 400, Y = 344, Width = 96, Height = 40
            });
            page.Elements.Add(new PageElement
            {
                Id = "install", Type = ElementTypes.Button, Variant = "next",
                X = 452, Y = 344, Width = 128, Height = 40
            });
            p.Pages.Add(page);

            System.Collections.Generic.List<ValidationIssue> issues = ProjectValidator.Validate(p);
            Assert.Contains(issues, delegate(ValidationIssue i)
            {
                return i.Severity == "Error" && i.Message.Contains("按钮区域重叠");
            });
        }

        [Fact]
        public void InstallPathPolicy_SelectedParent_AppendsDefaultDirectory()
        {
            Assert.Equal(@"D:\Installed\SetupCraft Studio",
                InstallPathPolicy.ResolveInstallDir(@"D:\Installed", "SetupCraft Studio", "DemoApp"));
            Assert.Equal(@"D:\Installed\SetupCraft Studio",
                InstallPathPolicy.ResolveInstallDir(@"D:\Installed\", "SetupCraft Studio", "DemoApp"));
            // 已选到最终目录时幂等，不出现 SetupCraft Studio\SetupCraft Studio
            Assert.Equal(@"D:\Installed\SetupCraft Studio",
                InstallPathPolicy.ResolveInstallDir(@"D:\Installed\SetupCraft Studio", "SetupCraft Studio", "DemoApp"));
            // hint 为空时回落应用名，两者皆空则尊重用户显式输入的完整路径
            Assert.Equal(@"D:\Installed\DemoApp",
                InstallPathPolicy.ResolveInstallDir(@"D:\Installed", "", "DemoApp"));
            Assert.Equal(@"D:\Installed",
                InstallPathPolicy.ResolveInstallDir(@"D:\Installed", "", ""));
        }

        [Fact]
        public void ScBuilder_BrowsePath_UsesContextHint()
        {
            ScPageContext ctx = new ScPageContext();
            ctx.SetVariable("__installDirHint", "SetupCraft Studio");
            ctx.AppName = "DemoApp";
            Assert.Equal(@"D:\Installed\SetupCraft Studio",
                ScBuilder.ResolvePickedInstallPath(@"D:\Installed", ctx));
        }

        [Fact]
        public void AppendDirName_Off_KeepsPickedParentAsIs()
        {
            // append=false（用户关闭自动追加）：选到的目录原样返回，不追加任何子目录名。
            Assert.Equal(@"D:\Installed",
                InstallPathPolicy.ResolveInstallDir(@"D:\Installed", "SetupCraft Studio", "DemoApp", false));
            Assert.Equal(@"D:\Installed\",
                InstallPathPolicy.ResolveInstallDir(@"D:\Installed\", "SetupCraft Studio", "DemoApp", false));

            ScPageContext ctx = new ScPageContext();
            ctx.SetVariable("__installDirHint", "SetupCraft Studio");
            ctx.SetVariable("__appendDirNameOnBrowse", false);
            ctx.AppName = "DemoApp";
            Assert.Equal(@"D:\Installed",
                ScBuilder.ResolvePickedInstallPath(@"D:\Installed", ctx));

            // 缺省（旧 launcher / 未注入变量）仍按追加处理，零回归。
            ScPageContext legacy = new ScPageContext();
            legacy.SetVariable("__installDirHint", "SetupCraft Studio");
            Assert.Equal(@"D:\Installed\SetupCraft Studio",
                ScBuilder.ResolvePickedInstallPath(@"D:\Installed", legacy));
        }

        [Fact]
        public void AppendDirName_RoundTripsThroughProjectAndManifest()
        {
            StudioProject p = new StudioProject();
            Assert.True(p.AppendDirNameOnBrowse, "工程默认开启自动追加");
            p.AppendDirNameOnBrowse = false;
            p.InstallDirHint = "MyApp 2026";
            string json = ProjectSerializer.Serialize(p);
            StudioProject loaded = ProjectSerializer.Deserialize(json);
            Assert.False(loaded.AppendDirNameOnBrowse);
            Assert.Equal("MyApp 2026", loaded.InstallDirHint);

            // 旧工程 JSON 缺字段 → 缺省 true（用一个不含该键的最小 project 文档）
            string oldJson = "{\"schemaVersion\":1,\"project\":{\"appName\":\"X\",\"installDirHint\":\"程序文件\"}}";
            Assert.True(ProjectSerializer.Deserialize(oldJson).AppendDirNameOnBrowse);

            // MANIFEST 往返
            ManifestDocument doc = new ManifestDocument();
            doc.AppendDirNameOnBrowse = false;
            string mJson = ManifestSerializer.Serialize(doc);
            Assert.False(ManifestSerializer.Deserialize(mJson).AppendDirNameOnBrowse);
            string oldManifest = "{\"project\":{\"appName\":\"X\",\"installDirHint\":\"程序文件\"}}";
            ManifestDocument oldDoc = ManifestSerializer.Deserialize(oldManifest);
            Assert.True(oldDoc.AppendDirNameOnBrowse, "旧包缺省 true");
        }

        [Fact]
        public void ReleaseTemplate_HasPathPicker_AndNoOverlappingButtons()
        {
            string root = FindRepoRoot();
            string path = Path.Combine(root, "build", "_studio_package", "setupcraft.json");
            Assert.True(File.Exists(path), "发布模板缺失：" + path);
            StudioProject p = ProjectSerializer.Deserialize(File.ReadAllText(path));

            bool hasPathBox = false, hasBrowse = false;
            foreach (PageElement e in p.Pages[0].Elements)
            {
                if (e.Type == ElementTypes.TextBox && string.Equals(e.WriteVar, "InstallPath", StringComparison.OrdinalIgnoreCase))
                    hasPathBox = true;
                if (e.Type == ElementTypes.Button && e.Variant == "browse") hasBrowse = true;
            }
            Assert.True(hasPathBox, "欢迎页必须有可编辑安装目录输入框");
            Assert.True(hasBrowse, "欢迎页必须有可见的浏览按钮");

            System.Collections.Generic.List<ValidationIssue> issues = ProjectValidator.Validate(p);
            Assert.DoesNotContain(issues, delegate(ValidationIssue i)
            {
                return i.Message.Contains("按钮区域重叠");
            });
        }

        [Fact]
        public void ReleaseTemplate_UninstallString_PointsToPayloadRoot()
        {
            // Regression: template once wrote {InstallDir}\net40\uninstall.exe while the
            // payload extracts uninstall.exe to {InstallDir}. Control Panel then showed
            // "error while trying to uninstall, may have already been uninstalled".
            string root = FindRepoRoot();
            string path = Path.Combine(root, "build", "_studio_package", "setupcraft.json");
            Assert.True(File.Exists(path), "发布模板缺失：" + path);
            StudioProject p = ProjectSerializer.Deserialize(File.ReadAllText(path));

            string uninstaller = null, displayIcon = null;
            string publisher = null, displayVersion = null, installLocation = null, estimatedSize = null;
            string modifyable = null;
            foreach (InstallAction a in p.Actions)
            {
                if (a.Kind != ActionKinds.RegisterUninstall) continue;
                if (a.Params != null)
                {
                    if (a.Params.ContainsKey("uninstaller")) uninstaller = a.Params["uninstaller"];
                    if (a.Params.ContainsKey("displayIcon")) displayIcon = a.Params["displayIcon"];
                    if (a.Params.ContainsKey("publisher")) publisher = a.Params["publisher"];
                    if (a.Params.ContainsKey("displayVersion")) displayVersion = a.Params["displayVersion"];
                    if (a.Params.ContainsKey("installLocation")) installLocation = a.Params["installLocation"];
                    if (a.Params.ContainsKey("estimatedSize")) estimatedSize = a.Params["estimatedSize"];
                    if (a.Params.ContainsKey("modifyable")) modifyable = a.Params["modifyable"];
                }
            }
            Assert.False(string.IsNullOrEmpty(uninstaller), "模板应有 registerUninstall 动作并指定 uninstaller");
            // Control Panel columns Publisher / Version / Size must have a source.
            Assert.False(string.IsNullOrEmpty(publisher), "模板 registerUninstall 必须写 publisher（控制面板「发布者」列）");
            Assert.False(string.IsNullOrEmpty(displayVersion), "模板 registerUninstall 必须写 displayVersion（控制面板「版本」列）");
            Assert.False(string.IsNullOrEmpty(installLocation), "模板 registerUninstall 必须写 installLocation（EstimatedSize 自动计算依赖它）");
            Assert.NotNull(estimatedSize); // 模板 registerUninstall 必须声明 estimatedSize 键（空串=运行时自动计算）
            Assert.True(string.Equals(modifyable, "true", StringComparison.OrdinalIgnoreCase),
                "模板 registerUninstall 必须开 modifyable=true：executor 据此写 NoModify=0 + NoRepair=0，控制面板显示更改/修复");

            string normalized = (uninstaller ?? string.Empty).Replace('/', '\\');
            Assert.DoesNotContain("\\net40\\", normalized, StringComparison.OrdinalIgnoreCase);
            Assert.EndsWith("\\uninstall.exe", normalized, StringComparison.OrdinalIgnoreCase);
            // Control Panel list icon comes from ARP DisplayIcon; missing => generic document icon.
            Assert.False(string.IsNullOrEmpty(displayIcon),
                "模板 registerUninstall 必须写 displayIcon，否则控制面板显示通用图标");
            string iconNormalized = (displayIcon ?? string.Empty).Replace('/', '\\');
            Assert.DoesNotContain("\\net40\\", iconNormalized, StringComparison.OrdinalIgnoreCase);
            Assert.EndsWith("\\uninstall.exe", iconNormalized, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void WizardWindow_BrandIcon_IsEmbeddedAndLoadable()
        {
            // WizardWindow 用 GetManifestResourceStream 找 AppIcon.ico 设窗口 Icon（任务栏/Alt-Tab）。
            System.Reflection.Assembly asm = typeof(SetupCraft.Launcher.Wpf.WizardWindow).Assembly;
            string resName = null;
            foreach (string name in asm.GetManifestResourceNames())
                if (name.EndsWith("AppIcon.ico", StringComparison.OrdinalIgnoreCase)) { resName = name; break; }
            Assert.False(string.IsNullOrEmpty(resName), "启动器程序集应嵌入品牌图标 AppIcon.ico");
            byte[] ico;
            using (Stream stream = asm.GetManifestResourceStream(resName))
            {
                Assert.NotNull(stream);
                using (MemoryStream ms = new MemoryStream())
                {
                    stream.CopyTo(ms);
                    ico = ms.ToArray();
                }
            }
            Assert.True(ico.Length >= 6);
            // ICO 头：reserved=0, type=1
            Assert.Equal(0, BitConverter.ToUInt16(ico, 0));
            Assert.Equal(1, BitConverter.ToUInt16(ico, 2));
            int count = BitConverter.ToUInt16(ico, 4);
            Assert.True(count >= 3, "品牌图标应含多个尺寸以适配任务栏/Alt-Tab");
            bool hasLarge = false;
            for (int i = 0; i < count; i++)
            {
                int w = ico[6 + 16 * i];           // 0 means 256
                if (w == 0) w = 256;
                if (w >= 48) hasLarge = true;
            }
            Assert.True(hasLarge, "品牌图标必须含 >=48px 尺寸，否则任务栏图标偏小/模糊");
        }

        [Fact]
        public void CopyFiles_IntoExistingTarget_KeepsUnrelatedFiles()
        {
            string root = Path.Combine(Path.GetTempPath(), "sc-existing-target-" + Guid.NewGuid().ToString("N"));
            string src = Path.Combine(root, "src");
            string target = Path.Combine(root, "Installed", "SetupCraft Studio");
            try
            {
                Directory.CreateDirectory(src);
                File.WriteAllText(Path.Combine(src, "app.txt"), "new");
                Directory.CreateDirectory(target);
                File.WriteAllText(Path.Combine(target, "keep.txt"), "old");

                PlanAction a = new PlanAction();
                a.Id = "copy";
                a.IdempotencyKey = "copy-existing";
                a.Args["source"] = src;
                a.Args["target"] = target;
                ActionResult r = new CopyFilesExecutor().Execute(a, new InstallContext());
                Assert.True(r.Success, r.Message);
                Assert.True(File.Exists(Path.Combine(target, "app.txt")));
                Assert.True(File.Exists(Path.Combine(target, "keep.txt")), "已存在目录直接拷贝，不得清掉用户文件");
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }

        private static string FindRepoRoot()
        {
            DirectoryInfo dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "SetupCraft.slnx"))) return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("未找到 SetupCraft.slnx");
        }
    }
}
