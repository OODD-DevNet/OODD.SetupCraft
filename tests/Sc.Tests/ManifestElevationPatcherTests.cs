using System;
using System.Text;
using SetupCraft.Pack;
using Xunit;

namespace Sc.Tests
{
    /// <summary>S10 提权三档：PE manifest level 等长替换的纯函数契约。</summary>
    public class ManifestElevationPatcherTests
    {
        private static byte[] FakePe(string manifest)
        {
            // mimic a PE-ish byte blob with the manifest embedded as ASCII
            byte[] prefix = Encoding.ASCII.GetBytes("MZ\x90\x00fake-pe-header");
            byte[] body = Encoding.ASCII.GetBytes(manifest);
            byte[] all = new byte[prefix.Length + body.Length];
            Buffer.BlockCopy(prefix, 0, all, 0, prefix.Length);
            Buffer.BlockCopy(body, 0, all, prefix.Length, body.Length);
            return all;
        }

        private const string Manifest =
            "<assembly><trustInfo><security><requestedPrivileges>" +
            "<requestedExecutionLevel level=\"requireAdministrator\" uiAccess=\"false\" />" +
            "</requestedPrivileges></security></trustInfo></assembly>";

        [Theory]
        [InlineData("asInvoker", "asInvoker")]
        [InlineData("highestAvailable", "highestAvailable")]
        [InlineData("requireAdministrator", "requireAdministrator")]
        [InlineData("ASINVOKER", "asInvoker")]
        [InlineData("", "requireAdministrator")]
        [InlineData("garbage", "requireAdministrator")]
        public void NormalizeLevel_MapsThreeTiers(string mode, string expected)
        {
            Assert.Equal(expected, ManifestElevationPatcher.NormalizeLevel(mode));
        }

        [Theory]
        [InlineData("asInvoker")]
        [InlineData("highestAvailable")]
        [InlineData("requireAdministrator")]
        public void ReplacementFragment_IsExactLength(string mode)
        {
            string frag = ManifestElevationPatcher.ReplacementFragment(mode);
            Assert.Equal(ManifestElevationPatcher.SourceFragment.Length, frag.Length);
            Assert.StartsWith("level=\"" + ManifestElevationPatcher.NormalizeLevel(mode) + "\"", frag);
        }

        [Theory]
        [InlineData("asInvoker", "asInvoker")]
        [InlineData("highestAvailable", "highestAvailable")]
        [InlineData("requireAdministrator", "requireAdministrator")]
        public void ApplyLevel_RewritesAsciiManifest_EqualLength_ReadBack(string mode, string expected)
        {
            byte[] pe = FakePe(Manifest);
            int before = pe.Length;
            byte[] result = ManifestElevationPatcher.ApplyLevel(pe, mode);
            Assert.Equal(before, result.Length);
            Assert.Equal(expected, ManifestElevationPatcher.ReadLevel(result));
            // uiAccess attribute remains intact (fragment replacement didn't eat neighbors)
            Assert.Contains("uiAccess=\"false\"", Encoding.ASCII.GetString(result));
        }

        [Fact]
        public void ApplyLevel_DefaultTier_ReturnsSameInstance()
        {
            byte[] pe = FakePe(Manifest);
            byte[] result = ManifestElevationPatcher.ApplyLevel(pe, "requireAdministrator");
            Assert.Same(pe, result); // zero-copy / zero-change for default tier
        }

        [Fact]
        public void ApplyLevel_Utf16Manifest_RewritesInPlace()
        {
            byte[] prefix = Encoding.ASCII.GetBytes("MZfake-pe");
            byte[] uni = Encoding.Unicode.GetBytes(Manifest);
            byte[] pe = new byte[prefix.Length + uni.Length];
            Buffer.BlockCopy(prefix, 0, pe, 0, prefix.Length);
            Buffer.BlockCopy(uni, 0, pe, prefix.Length, uni.Length);
            byte[] result = ManifestElevationPatcher.ApplyLevel(pe, "asInvoker");
            // decode only the UTF-16 region (prefix is ASCII; decoding all would misalign)
            string s = Encoding.Unicode.GetString(result, prefix.Length, result.Length - prefix.Length);
            Assert.Contains("level=\"asInvoker\"", s);
        }

        [Fact]
        public void ApplyLevel_NoManifest_ReturnsSameInstance_NoCrash()
        {
            byte[] pe = Encoding.ASCII.GetBytes("MZ no manifest here at all");
            byte[] result = ManifestElevationPatcher.ApplyLevel(pe, "asInvoker");
            Assert.Same(pe, result);
            Assert.Equal(string.Empty, ManifestElevationPatcher.ReadLevel(pe));
        }

        [Fact]
        public void ApplyLevel_Idempotent()
        {
            byte[] pe = FakePe(Manifest);
            byte[] once = ManifestElevationPatcher.ApplyLevel(pe, "asInvoker");
            byte[] twice = ManifestElevationPatcher.ApplyLevel(once, "asInvoker");
            // second pass: source fragment no longer present -> returns same instance
            Assert.Same(once, twice);
            Assert.Equal("asInvoker", ManifestElevationPatcher.ReadLevel(twice));
        }

        [Fact]
        public void RealStubExe_PatchKeepsSizeAndChangesLevel()
        {
            // if the packaged stub exists, verify the real PE path works end-to-end
            string stub = System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(typeof(ManifestElevationPatcherTests).Assembly.Location),
                "SetupCraft.Bootstrap.exe");
            if (!System.IO.File.Exists(stub)) return; // optional: stub not copied to test bin
            byte[] orig = System.IO.File.ReadAllBytes(stub);
            byte[] patched = ManifestElevationPatcher.ApplyLevel((byte[])orig.Clone(), "asInvoker");
            Assert.Equal(orig.Length, patched.Length);
            Assert.Equal("asInvoker", ManifestElevationPatcher.ReadLevel(patched));
        }
    }
}
