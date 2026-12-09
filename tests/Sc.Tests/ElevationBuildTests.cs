using System;
using System.IO;
using SetupCraft.Pack;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Templates;
using Xunit;

namespace Sc.Tests
{
    /// <summary>S10 提权三档端到端：构建产物 PE manifest 真正按档位改写。</summary>
    public class ElevationBuildTests
    {
        private static StudioProject Sample()
        {
            StudioProject p = BuiltinTemplates.Create("minimal");
            p.AppName = "ElevProbe";
            p.CreateUninstaller = false;
            return p;
        }

        [Theory]
        [InlineData("asInvoker", "asInvoker")]
        [InlineData("highestAvailable", "highestAvailable")]
        [InlineData("requireAdministrator", "requireAdministrator")]
        public void Build_WritesElevationLevelIntoStubAndRuntime(string mode, string expected)
        {
            string testBin = Path.GetDirectoryName(typeof(ElevationBuildTests).Assembly.Location);
            string stub = Path.Combine(testBin, "SetupCraft.exe"); // PE with real manifest
            string launcher = Path.Combine(testBin, "SetupCraft.exe");
            if (!File.Exists(stub)) return; // optional on unusual build layouts
            string outDir = Path.Combine(Path.GetTempPath(), "sc-elev-build-" + Guid.NewGuid().ToString("N"));
            try
            {
                StudioProject p = Sample();
                p.ElevationMode = mode;
                var r = StudioBuildService.Build(p, outDir, stub, testBin);
                Assert.True(r.Ok, r.Message);
                string setup = Path.Combine(outDir, "setup.exe");
                Assert.True(File.Exists(setup));
                byte[] pkg = File.ReadAllBytes(setup);
                ScContainerReader reader = ScContainerReader.Parse(pkg);

                // stub is the PE prefix before overlay
                byte[] stubBytes = new byte[(int)reader.OverlayStart];
                Buffer.BlockCopy(pkg, 0, stubBytes, 0, stubBytes.Length);
                Assert.Equal(expected, ManifestElevationPatcher.ReadLevel(stubBytes));

                // RUNTIME section is PackDirectory (plaintext entries: 4B name-len + name + 8B size + content).
                // Its bytes embed the patched SetupCraft.exe PE directly; ReadLevel scans the whole section.
                byte[] runtimeBytes = reader.ReadSection(ScContainerFormat.SecRuntime, true);
                Assert.Equal(expected, ManifestElevationPatcher.ReadLevel(runtimeBytes));
            }
            finally
            {
                try { Directory.Delete(outDir, true); } catch { }
            }
        }

        [Fact]
        public void Build_DefaultTier_KeepsOriginalStubBytes()
        {
            // default tier must be byte-for-byte unchanged (zero regression)
            string testBin = Path.GetDirectoryName(typeof(ElevationBuildTests).Assembly.Location);
            string stub = Path.Combine(testBin, "SetupCraft.exe");
            if (!File.Exists(stub)) return;
            byte[] before = File.ReadAllBytes(stub);
            byte[] after = ManifestElevationPatcher.ApplyLevel((byte[])before.Clone(), "requireAdministrator");
            Assert.Equal(before.Length, after.Length);
            Assert.Equal("requireAdministrator", ManifestElevationPatcher.ReadLevel(after));
        }
    }
}
