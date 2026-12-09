using System;
using System.IO;
using SetupCraft.Core.Install;
using SetupCraft.Pack;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Templates;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>Lua 脚本工程往返 + 打包嵌入 SCRIPTS 区段 + 无脚本工程零回归。</summary>
    public class LuaProjectTests
    {
        [Fact]
        public void Scripts_RoundTripThroughProjectJson()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            p.Scripts.Add(new ScriptEntry { Name = "main", Source = "function on_load() Log('hi') end" });
            string json = ProjectSerializer.Serialize(p);
            Assert.Contains("\"scripts\"", json);
            StudioProject back = ProjectSerializer.Deserialize(json);
            Assert.Single(back.Scripts);
            Assert.Equal("main", back.Scripts[0].Name);
            Assert.Equal("function on_load() Log('hi') end", back.Scripts[0].Source);
        }

        [Fact]
        public void NoScripts_ProjectJsonStillValid()
        {
            StudioProject p = BuiltinTemplates.Create("minimal");
            Assert.Empty(p.Scripts);
            StudioProject back = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(p));
            Assert.Empty(back.Scripts);
        }

        [Fact]
        public void Build_EmbedsScriptsSection_WhenPresent()
        {
            string root = Path.Combine(Path.GetTempPath(), "sc-lua-pkg-" + Guid.NewGuid().ToString("N"));
            try
            {
                StudioProject p = BuiltinTemplates.Create("minimal");
                p.Scripts.Add(new ScriptEntry { Name = "main", Source = "function on_load() end" });
                string outDir = Path.Combine(root, "out");
                Directory.CreateDirectory(outDir);
                StudioBuildService.Build(p, outDir, null, null);

                // 未传 stub/runtime 时构建降级为 setup.pkg，但区段结构相同，SCRIPTS 照样嵌入。
                string setup = Path.Combine(outDir, "setup.exe");
                if (!File.Exists(setup)) setup = Path.Combine(outDir, "setup.pkg");
                Assert.True(File.Exists(setup), "应出 setup.exe 或 setup.pkg");
                byte[] pkg = File.ReadAllBytes(setup);
                ScContainerReader reader = ScContainerReader.Parse(pkg);
                bool hasScripts = false;
                foreach (ScSectionEntry e in reader.Entries)
                    if (e.Name == "SCRIPTS") hasScripts = true;
                Assert.True(hasScripts, "带脚本的工程应写出 SCRIPTS 区段");
                Assert.True(reader.VerifyAll());
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }
    }
}
