using System;
using System.IO;
using SetupCraft.Core.Plan;
using SetupCraft.Core.Install;
using SetupCraft.Pack;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Templates;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 端到端出包测试：
    /// Studio 工程（标准向导模板）→ StudioBuildService.Build → setup.pkg 容器 → Reader 校验。
    /// 产物写到工作区 build/_e2e/setup.pkg，供 proto/SContainer 的 sc-inspect.exe 做第三方交叉对拍（W10③）。
    /// </summary>
    public class E2EPackageTests
    {
        [Fact]
        public void StudioBuild_ProducesContainer_ReadableByOurReader()
        {
            StudioProject project = BuiltinTemplates.Create("standard");
            string e2eDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "build", "_e2e");
            e2eDir = Path.GetFullPath(e2eDir);
            if (Directory.Exists(e2eDir)) Directory.Delete(e2eDir, true);
            Directory.CreateDirectory(e2eDir);

            StudioBuildService.Result r = StudioBuildService.Build(project, e2eDir);
            Assert.True(r.Ok, r.Message);
            Assert.True(File.Exists(Path.Combine(e2eDir, "setup.pkg")));
            Assert.True(File.Exists(Path.Combine(e2eDir, "_build", "build-report.txt")));

            ScContainerReader reader = ScContainerReader.Open(Path.Combine(e2eDir, "setup.pkg"));
            Assert.True(reader.VerifyAll());
            // 默认模板预置 zh-CN/en 两种支持语言，因此除 MANIFEST/PAGES/THEME/PAYLOAD/RUNTIME 外还有 I18N。
            Assert.Equal(6, reader.Entries.Count);
            Assert.Contains("appName", reader.ReadText(ScContainerFormat.SecManifest, true) ?? string.Empty);
        }

        [Fact]
        public void FullChain_SetupExe_ManifestRebuildsExecutablePlan()
        {
            // 用真实 bootstrap stub + Launcher runtime 产出可运行 setup.exe（若开发布局产物存在）
            string repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string stub = Path.Combine(repo, "src", "Sc.Bootstrap", "bin", "Debug", "net40", "SetupCraft.Bootstrap.exe");
            string runtime = Path.Combine(repo, "src", "Sc.Launcher.Wpf", "bin", "Debug", "net40");
            if (!File.Exists(stub) || !Directory.Exists(runtime)) return; // 无产物时跳过（CI 先 build 才会有）

            StudioProject project = BuiltinTemplates.Create("enterprise");
            string dir = Path.Combine(repo, "build", "_e2e_full");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);

            StudioBuildService.Result r = StudioBuildService.Build(project, dir, stub, runtime);
            Assert.True(r.Ok, r.Message);
            Assert.True(File.Exists(Path.Combine(dir, "setup.exe")), "应产出可运行 setup.exe");

            // 模拟 bootstrap：从容器读 MANIFEST 区段 → 反序列化 → 重建 Plan
            ScContainerReader reader = ScContainerReader.Open(Path.Combine(dir, "setup.exe"));
            Assert.True(reader.VerifyAll());
            string manifestJson = reader.ReadText(ScContainerFormat.SecManifest, true);
            Assert.True(manifestJson.IndexOf("\"actions\"", StringComparison.Ordinal) >= 0,
                "关键：清单含动作（不再是只有元数据）");

            ManifestDocument doc = ManifestSerializer.Deserialize(manifestJson);
            Assert.True(doc.Manifest.Actions.Count > 0);
            InstallPlan rebuilt = new PlanCompiler().Compile(doc.Manifest, new InstallContext());
            Assert.Equal(StudioBuildService.CompilePlan(project).Actions.Count, rebuilt.Actions.Count);
        }
    }
}
