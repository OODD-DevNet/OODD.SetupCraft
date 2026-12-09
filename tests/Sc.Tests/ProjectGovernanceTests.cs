using System;
using System.IO;
using SetupCraft.Pack;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// Issue #1/#11/#33/#35/#36/#46 的纯逻辑回归：提权策略、产物名、glob 过滤、
    /// 签名密码引用、JSON Schema、schema 迁移。全为确定性纯函数/内存操作。
    /// </summary>
    public class ProjectGovernanceTests
    {
        // ---------- #1 提权策略 ----------
        [Fact]
        public void Elevation_ValidateAndDefault()
        {
            Assert.True(ElevationPolicy.IsValid("asInvoker"));
            Assert.True(ElevationPolicy.IsValid("highestAvailable"));
            Assert.True(ElevationPolicy.IsValid("requireAdministrator"));
            Assert.False(ElevationPolicy.IsValid("bogus"));
            Assert.Equal(ElevationPolicy.RequireAdministrator, ElevationPolicy.Normalize("bogus"));
            Assert.False(ElevationPolicy.NeedsPrompt("asInvoker"));
            Assert.True(ElevationPolicy.NeedsPrompt("requireAdministrator"));
        }

        // ---------- #11 产物名模板 ----------
        [Fact]
        public void OutputName_TemplateExpandAndSanitize()
        {
            Assert.Equal("setup.exe", OutputNamePolicy.Resolve("", "App", "2.1.0", "setup.exe"));
            Assert.Equal("MyApp-2.1.0.exe", OutputNamePolicy.Resolve("{AppName}-{AppVersion}", "MyApp", "2.1.0", "setup.exe"));
            // 非法字符被清理
            string s = OutputNamePolicy.Resolve("A|B", "X", "1", "setup.exe");
            Assert.DoesNotContain("|", s);
            Assert.EndsWith(".exe", s);
        }

        // ---------- #33 glob 过滤 ----------
        [Fact]
        public void Glob_ExcludeByExtensionAndDir()
        {
            Assert.False(GlobFilter.Include("bin/Release/app.pdb", null, new[] { "*.pdb" }));
            Assert.True(GlobFilter.Include("bin/Release/app.dll", null, new[] { "*.pdb" }));
            Assert.False(GlobFilter.Include("src/obj/Debug/x.cs", null, new[] { "**/obj/**" }));
            Assert.True(GlobFilter.Include("src/app.cs", null, new[] { "**/obj/**" }));
        }

        [Fact]
        public void Glob_IncludeWhitelist_AndExcludePriority()
        {
            string[] inc = { "**/*.dll", "**/*.exe" };
            Assert.True(GlobFilter.Include("bin/a.dll", inc, null));
            Assert.False(GlobFilter.Include("bin/a.pdb", inc, null));
            // exclude 优先于 include
            Assert.False(GlobFilter.Include("bin/a.dll", inc, new[] { "**/a.dll" }));
        }

        [Fact]
        public void Glob_EmptyRulesIncludeAll()
        {
            Assert.True(GlobFilter.Include("anything.txt", null, null));
            Assert.Equal("a/b.txt", GlobFilter.Normalize("a\\b.txt"));
        }

        [Fact]
        public void CopyTree_DeepDirExclude_UsesPayloadRootRelativePath()
        {
            // 反馈：runtimes/linux-x64/** 对深层文件失效（旧版 rel 只算当前层 basename）。
            string root = Path.Combine(Path.GetTempPath(), "sc-glob-" + Guid.NewGuid().ToString("N"));
            string src = Path.Combine(root, "src");
            string dst = Path.Combine(root, "dst");
            try
            {
                Directory.CreateDirectory(Path.Combine(src, "runtimes", "linux-x64", "native"));
                Directory.CreateDirectory(Path.Combine(src, "runtimes", "win-x64", "native"));
                File.WriteAllText(Path.Combine(src, "runtimes", "linux-x64", "native", "libSkiaSharp.dll"), "L");
                File.WriteAllText(Path.Combine(src, "runtimes", "win-x64", "native", "libSkiaSharp.dll"), "W");
                File.WriteAllText(Path.Combine(src, "app.pdb"), "P");
                File.WriteAllText(Path.Combine(src, "app.dll"), "A");

                System.Reflection.MethodInfo m = typeof(StudioBuildService).GetMethod(
                    "CopyTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static,
                    null, new[] { typeof(string), typeof(string), typeof(System.Collections.Generic.IList<string>), typeof(System.Collections.Generic.IList<string>) }, null);
                Assert.NotNull(m);
                m.Invoke(null, new object[]
                {
                    src, dst, null,
                    new[] { "runtimes/linux-x64/**", "*.pdb" }
                });

                Assert.False(File.Exists(Path.Combine(dst, "runtimes", "linux-x64", "native", "libSkiaSharp.dll")));
                Assert.False(File.Exists(Path.Combine(dst, "app.pdb")));
                Assert.True(File.Exists(Path.Combine(dst, "runtimes", "win-x64", "native", "libSkiaSharp.dll")));
                Assert.True(File.Exists(Path.Combine(dst, "app.dll")));
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        // ---------- #35 签名密码引用 ----------
        [Fact]
        public void Secret_PlaintextAndReference()
        {
            Assert.Equal("plain", SecretResolver.Resolve("plain"));
            Assert.False(SecretResolver.IsReference("plain"));
            Assert.True(SecretResolver.IsReference("%SC_PWD%"));
            Assert.True(SecretResolver.IsReference("@C:\\key.txt"));

            string var = "SC_TEST_PWD_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            Environment.SetEnvironmentVariable(var, "env-secret");
            try { Assert.Equal("env-secret", SecretResolver.Resolve("%" + var + "%")); }
            finally { Environment.SetEnvironmentVariable(var, null); }

            Assert.Throws<InvalidOperationException>(delegate { SecretResolver.Resolve("%SC_UNSET_VAR_XYZ%"); });
        }

        [Fact]
        public void Secret_KeyFile()
        {
            string path = Path.Combine(Path.GetTempPath(), "sc_key_" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllText(path, "file-secret" + Environment.NewLine);
            try { Assert.Equal("file-secret", SecretResolver.Resolve("@" + path)); }
            finally { try { File.Delete(path); } catch { } }
        }

        // ---------- #46 schema 迁移 ----------
        [Fact]
        public void Migration_FutureVersionRejected()
        {
            StudioProject p = new StudioProject();
            p.SchemaVersion = 99;
            string[] diags;
            Assert.Throws<ProjectVersionTooNewException>(delegate { ProjectMigrator.Migrate(p, out diags); });
        }

        [Fact]
        public void Migration_NullCollectionsFilled()
        {
            StudioProject p = new StudioProject();
            p.Pages = null; p.Actions = null; p.PayloadExclude = null;
            string[] diags;
            ProjectMigrator.Migrate(p, out diags);
            Assert.NotNull(p.Pages);
            Assert.NotNull(p.Actions);
            Assert.NotNull(p.PayloadExclude);
            Assert.Equal(ProjectMigrator.CurrentVersion, p.SchemaVersion);
        }

        [Fact]
        public void Serializer_RoundTripsNewFields()
        {
            StudioProject p = new StudioProject();
            p.ElevationMode = "asInvoker";
            p.OutputFileName = "{AppName}-Setup";
            p.SignPassword = "%SC_PWD%";
            p.PayloadExclude.Add("*.pdb");
            p.PayloadInclude.Add("**/*.dll");
            string json = ProjectSerializer.Serialize(p);
            Assert.Contains("elevationMode", json);
            Assert.Contains("payloadExclude", json);
            StudioProject p2 = ProjectSerializer.Deserialize(json);
            Assert.Equal("asInvoker", p2.ElevationMode);
            Assert.Equal("%SC_PWD%", p2.SignPassword);
            Assert.Contains("*.pdb", p2.PayloadExclude);
            Assert.Contains("**/*.dll", p2.PayloadInclude);
        }

        // ---------- #36 JSON Schema ----------
        [Fact]
        public void JsonSchema_HasDraft07AndKeyFields()
        {
            string schema = JsonSchemaExporter.Build();
            Assert.Contains("draft-07", schema);
            Assert.Contains("\"$schema\"", schema);
            Assert.Contains("\"properties\"", schema);
            Assert.Contains("schemaVersion", schema);
            Assert.Contains("elevationMode", schema);
            Assert.Contains("payloadExclude", schema);
        }
    }
}
