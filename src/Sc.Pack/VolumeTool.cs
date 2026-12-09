using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SetupCraft.Pack
{
    /// <summary>
    /// 分卷输出与合并（Issue #16）。把任意文件切成固定大小的 .001/.002… 卷，
    /// 并生成 .sfv 清单（原文件名/大小/SHA-256/卷数）；Join 按清单合并并校验摘要。
    /// 与 codec 无关（分卷作用于最终 setup.exe 字节），net40 零第三方依赖。
    /// </summary>
    public static class VolumeTool
    {
        public const string ManifestExt = ".sfv";

        public sealed class SplitResult
        {
            public int VolumeCount;
            public long TotalBytes;
            public string Sha256;
            public readonly List<string> Volumes = new List<string>();
        }

        /// <summary>把文件按 volumeBytes 切卷（默认 50MB）。返回清单信息。</summary>
        public static SplitResult Split(string filePath, string outputDir, long volumeBytes)
        {
            if (!File.Exists(filePath)) throw new FileNotFoundException("分卷源文件不存在", filePath);
            if (volumeBytes <= 0) volumeBytes = 50L * 1024 * 1024;
            if (!Directory.Exists(outputDir)) Directory.CreateDirectory(outputDir);
            SplitResult r = new SplitResult();
            string baseName = Path.GetFileName(filePath);
            byte[] hash;
            using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (SHA256 sha = SHA256.Create())
            {
                r.TotalBytes = fs.Length;
                byte[] buf = new byte[64 * 1024];
                int volIndex = 1;
                FileStream vol = null;
                long volWritten = 0;
                try
                {
                    int n;
                    while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                    {
                        sha.TransformBlock(buf, 0, n, buf, 0);
                        int off = 0;
                        while (off < n)
                        {
                            if (vol == null)
                            {
                                string volPath = Path.Combine(outputDir,
                                    baseName + "." + volIndex.ToString("D3"));
                                vol = new FileStream(volPath, FileMode.Create, FileAccess.Write, FileShare.None);
                                r.Volumes.Add(volPath);
                                volWritten = 0;
                            }
                            long room = volumeBytes - volWritten;
                            int take = (int)Math.Min(room, n - off);
                            if (take <= 0) { vol.Close(); vol = null; volIndex++; continue; }
                            vol.Write(buf, off, take);
                            volWritten += take;
                            off += take;
                            if (volWritten >= volumeBytes) { vol.Close(); vol = null; volIndex++; }
                        }
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    hash = sha.Hash;
                }
                finally { if (vol != null) vol.Close(); }
            }
            r.VolumeCount = r.Volumes.Count;
            r.Sha256 = Hex(hash);
            // .sfv 清单（确定性：固定顺序，无时间戳）
            StringBuilder sfv = new StringBuilder();
            sfv.Append("SCVOL|1").Append('\n');
            sfv.Append("FILE|").Append(baseName).Append('\n');
            sfv.Append("SIZE|").Append(r.TotalBytes.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            sfv.Append("SHA256|").Append(r.Sha256).Append('\n');
            sfv.Append("COUNT|").Append(r.VolumeCount.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            foreach (string v in r.Volumes) sfv.Append("VOL|").Append(Path.GetFileName(v)).Append('\n');
            File.WriteAllText(Path.Combine(outputDir, baseName + ManifestExt), sfv.ToString(), new UTF8Encoding(false));
            return r;
        }

        /// <summary>按 .sfv 清单合并卷到 outFilePath，并校验 SHA-256。返回是否校验通过。</summary>
        public static bool Join(string sfvPath, string outFilePath)
        {
            if (!File.Exists(sfvPath)) throw new FileNotFoundException("分卷清单不存在", sfvPath);
            string[] lines = File.ReadAllLines(sfvPath);
            string shaExpected = null;
            List<string> volNames = new List<string>();
            string dir = Path.GetDirectoryName(sfvPath);
            foreach (string line in lines)
            {
                if (line.StartsWith("SHA256|", StringComparison.Ordinal)) shaExpected = line.Substring(7);
                else if (line.StartsWith("VOL|", StringComparison.Ordinal)) volNames.Add(line.Substring(4));
            }
            if (shaExpected == null || volNames.Count == 0) throw new InvalidDataException("分卷清单格式非法");
            using (FileStream outFs = new FileStream(outFilePath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] buf = new byte[64 * 1024];
                foreach (string v in volNames)
                {
                    string volPath = Path.Combine(dir, v);
                    if (!File.Exists(volPath)) throw new FileNotFoundException("缺少分卷：" + v, volPath);
                    using (FileStream vfs = new FileStream(volPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        int n;
                        while ((n = vfs.Read(buf, 0, buf.Length)) > 0)
                        {
                            outFs.Write(buf, 0, n);
                            sha.TransformBlock(buf, 0, n, buf, 0);
                        }
                    }
                }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                return string.Equals(Hex(sha.Hash), shaExpected, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static string Hex(byte[] bytes)
        {
            StringBuilder sb = new StringBuilder();
            foreach (byte b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }
}
