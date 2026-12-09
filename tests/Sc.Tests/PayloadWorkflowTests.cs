using System;
using System.IO;
using SetupCraft.Core.Plan;
using SetupCraft.Pack;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Templates;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 一键出包工作流：选模板 → 加文件(PayloadSources) → 构建，验证文件真的进包、
    /// MANIFEST 写 "payload" 占位符（目标机可解析），且工程文件可往返保存源路径。
    /// </summary>
    public class PayloadWorkflowTests
    {
        [Fact]
        public void PayloadSources_SerializeRoundTrip()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            p.PayloadSources.Add(@"D:\apps\myapp");
            p.PayloadSources.Add(@"C:\data\readme.txt");
            string json = ProjectSerializer.Serialize(p);
            Assert.Contains("payloadSources", json);
            StudioProject p2 = ProjectSerializer.Deserialize(json);
            Assert.Equal(2, p2.PayloadSources.Count);
            Assert.Equal(@"D:\apps\myapp", p2.PayloadSources[0]);
            Assert.Equal(@"C:\data\readme.txt", p2.PayloadSources[1]);
        }

        [Fact]
        public void Build_WithPayloadSources_PacksFilesAndWritesPayloadPlaceholder()
        {
            // 造一个真实的待打包目录
            string repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string srcDir = Path.Combine(repo, "build", "_payload_src_test");
            if (Directory.Exists(srcDir)) Directory.Delete(srcDir, true);
            Directory.CreateDirectory(srcDir);
            File.WriteAllText(Path.Combine(srcDir, "app.exe"), "FAKE-EXE");
            Directory.CreateDirectory(Path.Combine(srcDir, "data"));
            File.WriteAllText(Path.Combine(srcDir, "data", "config.ini"), "key=value");

            StudioProject p = BuiltinTemplates.Create("standard");
            p.PayloadSources.Add(srcDir);
            string outDir = Path.Combine(repo, "build", "_payload_out_test");
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
            Directory.CreateDirectory(outDir);

            StudioBuildService.Result r = StudioBuildService.Build(p, outDir);
            Assert.True(r.Ok, r.Message);

            // ① MANIFEST 里 copyFiles.source 必须是 "payload" 占位符，不能是构建机绝对路径
            byte[] pkg = File.ReadAllBytes(Path.Combine(outDir, "setup.pkg"));
            ScContainerReader reader = ScContainerReader.Parse(pkg);
            string manifest = reader.ReadText(ScContainerFormat.SecManifest, true);
            Assert.Contains("\"source\":\"payload\"", manifest);
            Assert.DoesNotContain(srcDir.Replace("\\", "\\\\"), manifest);

            // ② 文件真的进了 PAYLOAD 区段
            byte[] payloadBytes = reader.ReadSection(ScContainerFormat.SecPayload, true);
            Assert.True(payloadBytes != null && payloadBytes.Length > 2,
                "PAYLOAD 区段应有内容，实际长度=" + (payloadBytes == null ? "null" : payloadBytes.Length.ToString()));
            string extract = Path.Combine(outDir, "extracted");
            Directory.CreateDirectory(extract);
            reader.ExtractPayload(extract);
            string[] files = Directory.GetFiles(extract, "*", SearchOption.AllDirectories);
            Assert.Contains(files, f => Path.GetFileName(f) == "app.exe");
            Assert.Contains(files, f => Path.GetFileName(f) == "config.ini");
            // 相对路径以源目录名为顶层（物化时复制到 stage/<dirname>）
            Assert.True(Directory.Exists(Path.Combine(extract, Path.GetFileName(srcDir))),
                "打包目录应作为顶层子目录出现");
        }
        [Fact]
        public void Build_WithMixedPayloadSources_PacksAllFilesAndFolders()
        {
            string repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string root = Path.Combine(repo, "build", "_payload_mixed_test");
            string outDir = Path.Combine(repo, "build", "_payload_mixed_out");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(outDir);
            try
            {
                string dirA = Path.Combine(root, "AppA");
                string dirB = Path.Combine(root, "AppB");
                string fileA = Path.Combine(root, "loose-a.txt");
                string fileB = Path.Combine(root, "loose-b.txt");
                Directory.CreateDirectory(dirA);
                Directory.CreateDirectory(dirB);
                File.WriteAllText(Path.Combine(dirA, "app-a.exe"), "A");
                File.WriteAllText(Path.Combine(dirB, "app-b.exe"), "B");
                File.WriteAllText(fileA, "LOOSE-A");
                File.WriteAllText(fileB, "LOOSE-B");

                StudioProject p = BuiltinTemplates.Create("standard");
                p.PayloadSources.AddRange(new string[] { dirA, dirB, fileA, fileB });
                StudioBuildService.Result r = StudioBuildService.Build(p, outDir);
                Assert.True(r.Ok, r.Message);

                ScContainerReader reader = ScContainerReader.Open(Path.Combine(outDir, "setup.pkg"));
                string extract = Path.Combine(outDir, "extracted");
                Directory.CreateDirectory(extract);
                reader.ExtractPayload(extract);
                string[] files = Directory.GetFiles(extract, "*", SearchOption.AllDirectories);
                Assert.Contains(files, f => Path.GetFileName(f) == "app-a.exe");
                Assert.Contains(files, f => Path.GetFileName(f) == "app-b.exe");
                Assert.Contains(files, f => Path.GetFileName(f) == "loose-a.txt");
                Assert.Contains(files, f => Path.GetFileName(f) == "loose-b.txt");
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
                try { Directory.Delete(outDir, true); } catch { }
            }
        }
    }
}
