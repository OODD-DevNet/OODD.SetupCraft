using System;
using System.IO;
using SetupCraft.Pack;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>Issue #16：分卷/合并往返与 SHA-256 校验、codec 常量预留。</summary>
    public class VolumeToolTests
    {
        [Fact]
        public void SplitJoin_RoundTrip_PreservesBytes()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc_vol_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string src = Path.Combine(dir, "payload.bin");
                byte[] data = new byte[250 * 1024];
                new Random(42).NextBytes(data);
                File.WriteAllBytes(src, data);

                VolumeTool.SplitResult r = VolumeTool.Split(src, dir, 64 * 1024);
                Assert.Equal(4, r.VolumeCount); // 250KB / 64KB → 4 卷
                Assert.Equal(data.Length, r.TotalBytes);
                Assert.Equal(64, r.Sha256.Length);

                string sfv = Path.Combine(dir, "payload.bin" + VolumeTool.ManifestExt);
                Assert.True(File.Exists(sfv));
                string merged = Path.Combine(dir, "merged.bin");
                Assert.True(VolumeTool.Join(sfv, merged));
                byte[] mergedData = File.ReadAllBytes(merged);
                Assert.Equal(data.Length, mergedData.Length);
                for (int i = 0; i < data.Length; i++)
                    Assert.Equal(data[i], mergedData[i]);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void Join_DetectsCorruption()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc_vol_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string src = Path.Combine(dir, "p.bin");
                File.WriteAllBytes(src, new byte[] { 1, 2, 3, 4, 5 });
                VolumeTool.Split(src, dir, 2);
                string sfv = Path.Combine(dir, "p.bin" + VolumeTool.ManifestExt);
                // 篡改第一卷首字节
                string vol1 = Path.Combine(dir, "p.bin.001");
                byte[] b = File.ReadAllBytes(vol1);
                b[0] ^= 0xFF;
                File.WriteAllBytes(vol1, b);
                string merged = Path.Combine(dir, "merged.bin");
                Assert.False(VolumeTool.Join(sfv, merged));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void CodecConstants_AreReservedDistinct()
        {
            Assert.True(ScContainerFormat.CodecLzma > ScContainerFormat.CodecDeflate);
            Assert.True(ScContainerFormat.CodecXz > ScContainerFormat.CodecLzma);
            Assert.NotEqual(ScContainerFormat.CodecRaw, ScContainerFormat.CodecLzma);
        }
    }
}
