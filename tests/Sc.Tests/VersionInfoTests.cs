using System;
using System.Text;
using SetupCraft.Pack;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>InstallForge 反馈：UAC 读 VERSIONINFO.FileDescription，出包必须写产品信息。</summary>
    public class VersionInfoTests
    {
        private static ushort U16(byte[] b, int p)
        {
            return (ushort)(b[p] | (b[p + 1] << 8));
        }

        private static uint U32(byte[] b, int p)
        {
            return (uint)(b[p] | (b[p + 1] << 8) | (b[p + 2] << 16) | (b[p + 3] << 24));
        }

        private static bool HasUtf16(byte[] data, string text)
        {
            byte[] needle = Encoding.Unicode.GetBytes(text);
            for (int i = 0; i + needle.Length <= data.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < needle.Length; j++)
                    if (data[i + j] != needle[j]) { ok = false; break; }
                if (ok) return true;
            }
            return false;
        }

        [Fact]
        public void BuildVersionResource_WritesProductInfoAndVersion()
        {
            byte[] r = PeVersionWriter.BuildVersionResource("OODD", "SetupCraft Studio 安装包",
                "SetupCraft Studio", "1.0.0");
            Assert.True(r.Length > 200);
            Assert.Equal(0, r.Length % 4);
            Assert.Equal((ushort)r.Length, U16(r, 0)); // wLength 由 Block 回填
            // VS_VERSION_INFO: 6B 头 + "VS_VERSION_INFO\0"(32B) + 2B 对齐 = value @40
            Assert.Equal(0xFEEF04BDu, U32(r, 40));
            Assert.Equal(0x00010000u, U32(r, 48)); // FileVersionMS = 1.0
            Assert.Equal(0x00000000u, U32(r, 52)); // FileVersionLS = 0.0
            Assert.True(HasUtf16(r, "CompanyName"));
            Assert.True(HasUtf16(r, "OODD"));
            Assert.True(HasUtf16(r, "FileDescription"));
            Assert.True(HasUtf16(r, "SetupCraft Studio 安装包"));
            Assert.True(HasUtf16(r, "ProductName"));
            Assert.True(HasUtf16(r, "ProductVersion"));
            Assert.True(HasUtf16(r, "1.0.0"));
        }

        [Fact]
        public void BuildVersionResource_FourPartVersion_AndBadVersionSafe()
        {
            byte[] r = PeVersionWriter.BuildVersionResource("C", "D", "P", "2.3.4.5");
            Assert.Equal(0x00020003u, U32(r, 48));
            Assert.Equal(0x00040005u, U32(r, 52));

            byte[] bad = PeVersionWriter.BuildVersionResource("", "", "", "not-a-version");
            Assert.Equal(0u, U32(bad, 48));
            Assert.Equal(0u, U32(bad, 52));
        }
    }
}
