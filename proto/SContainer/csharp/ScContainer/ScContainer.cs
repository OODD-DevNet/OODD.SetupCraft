// SetupCraft 容器格式 —— 托管侧参考实现（net40）
//
// 用途：W10 门槛第 ③ 条「stub 释放的 RUNTIME 与托管侧解析结果逐字节相同」
//       以及与 Python 第三方实现（W10 第 ① 条）的交叉对拍。
//
// 约束（与 docs/07 §7.4 一致）：
//   - 目标框架 net40（.NET Framework 4.0 官方支持集下限最宽）
//   - 只用 net40 可用的 API：System.IO.Compression.DeflateStream 可用；
//     ZipArchive 需要 4.5，不可用。
//   - 不引入任何第三方依赖。
//
// 注意：DeflateStream 在 net40 上输出的是**裸 DEFLATE**（RFC 1951），
// 与 Python zlib 的 wbits=-15 对应；不要改成 zlib 包装（wbits=15）。

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace SetupCraft.Sc
{
    public class ContainerException : Exception
    {
        public ContainerException(string message) : base(message) { }
    }

    /// <summary>区段表条目（磁盘上固定 80 字节）。</summary>
    public sealed class SectionEntry
    {
        public string Name;
        public long Offset;        // 相对 overlay 起点
        public long StoredSize;    // 存储（压缩后）字节数
        public long OriginalSize;  // 解压后字节数
        public uint Codec;         // 0=Raw 1=Deflate
        public byte[] Sha256;      // 32 字节

        public const int PackedSize = 80;
        public const int NameSize = 16;

        public static SectionEntry Unpack(byte[] raw, int offset)
        {
            var e = new SectionEntry();
            var nameBytes = new byte[NameSize];
            Buffer.BlockCopy(raw, offset, nameBytes, 0, NameSize);
            int nul = Array.IndexOf(nameBytes, (byte)0);
            if (nul < 0) nul = nameBytes.Length;
            e.Name = Encoding.UTF8.GetString(nameBytes, 0, nul);

            e.Offset = ReadInt64(raw, offset + NameSize);
            e.StoredSize = ReadInt64(raw, offset + NameSize + 8);
            e.OriginalSize = ReadInt64(raw, offset + NameSize + 16);
            e.Codec = BitConverter.ToUInt32(raw, offset + NameSize + 24);
            e.Sha256 = new byte[32];
            Buffer.BlockCopy(raw, offset + NameSize + 32, e.Sha256, 0, 32);
            return e;
        }

        private static long ReadInt64(byte[] buf, int offset)
        {
            // 显式按小端组装，不依赖机器字节序
            long v = 0;
            for (int i = 7; i >= 0; i--)
            {
                v = (v << 8) | buf[offset + i];
            }
            return v;
        }
    }

    /// <summary>bootstrap 窄契约：stub 只解析这 24 字节。</summary>
    public sealed class Bootstrap
    {
        public byte[] Magic;        // "SCPK"
        public uint FormatVersion;
        public long RuntimeOffset;  // 相对 overlay 起点
        public long RuntimeSize;    // 存储字节数

        public const int Size = 24;
    }

    /// <summary>已解析的 setup.exe 容器。</summary>
    public sealed class Container
    {
        public static readonly byte[] OverlayMagic = { (byte)'S', (byte)'C', (byte)'P', (byte)'K' };
        public const int OverlayHeaderSize = 32;
        public const int OverlayAlignment = 512;

        public const uint CodecRaw = 0;
        public const uint CodecDeflate = 1;

        private readonly byte[] _raw;

        public long OverlayStart { get; private set; }
        public Bootstrap Boot { get; private set; }
        public IList<SectionEntry> Entries { get; private set; }

        /// <summary>产物总字节数。</summary>
        public int FileSize { get { return _raw.Length; } }

        private Container(byte[] raw, long overlayStart, Bootstrap boot, IList<SectionEntry> entries)
        {
            _raw = raw;
            OverlayStart = overlayStart;
            Boot = boot;
            Entries = entries;
        }

        public static Container Parse(byte[] data)
        {
            long overlayStart = FindOverlayStart(data);
            if (!MagicMatches(data, overlayStart))
            {
                overlayStart = FindOverlayByScan(data);
            }

            var boot = new Bootstrap();
            boot.Magic = new byte[4];
            Buffer.BlockCopy(data, (int)overlayStart, boot.Magic, 0, 4);
            boot.FormatVersion = ReadUInt32(data, (int)overlayStart + 4);
            boot.RuntimeOffset = ReadInt64Public(data, (int)overlayStart + 8);
            boot.RuntimeSize = ReadInt64Public(data, (int)overlayStart + 16);

            if (boot.FormatVersion != 1)
                throw new ContainerException("不支持的区段表版本：" + boot.FormatVersion);

            // 区段表头布局（32 字节）：
            //   0x00 magic[4] | 0x04 formatVersion u32 | 0x08 runtimeOffset i64
            //   0x10 runtimeSize i64 | 0x18 sectionCount u32 | 0x1C flags u32
            uint sectionCount = ReadUInt32(data, (int)overlayStart + 24);
            var entries = new List<SectionEntry>();
            int cursor = (int)overlayStart + OverlayHeaderSize;
            for (int i = 0; i < sectionCount; i++)
            {
                entries.Add(SectionEntry.Unpack(data, cursor));
                cursor += SectionEntry.PackedSize;
            }

            var c = new Container(data, overlayStart, boot, entries);
            c.ValidateStructure();
            return c;
        }

        public static Container Open(string path)
        {
            return Parse(File.ReadAllBytes(path));
        }

        private static bool MagicMatches(byte[] data, long offset)
        {
            if (offset + 4 > data.Length) return false;
            for (int i = 0; i < 4; i++)
            {
                if (data[offset + i] != OverlayMagic[i]) return false;
            }
            return true;
        }

        /// <summary>
        /// overlay 起点 = 各节 PointerToRawData + SizeOfRawData 的最大值，
        /// 再向上对齐到 512 字节。
        /// </summary>
        public static long FindOverlayStart(byte[] data)
        {
            if (data.Length < 0x40 || data[0] != 'M' || data[1] != 'Z')
                throw new ContainerException("不是有效的 PE 文件（缺少 MZ 头）");

            int eLfanew = BitConverter.ToInt32(data, 0x3C);
            if (eLfanew < 0 || eLfanew + 4 > data.Length) 
                throw new ContainerException("不是有效的 PE 文件（e_lfanew 越界）");
            if (data[eLfanew] != 'P' || data[eLfanew + 1] != 'E' ||
                data[eLfanew + 2] != 0 || data[eLfanew + 3] != 0)
                throw new ContainerException("不是有效的 PE 文件（缺少 PE 签名）");

            int coff = eLfanew + 4;
            ushort sectionCount = BitConverter.ToUInt16(data, coff + 2);
            ushort optionalHeaderSize = BitConverter.ToUInt16(data, coff + 16);
            int sectionTable = coff + 20 + optionalHeaderSize;

            long maxRawEnd = 0;
            for (int i = 0; i < sectionCount; i++)
            {
                int off = sectionTable + i * 40;
                uint rawSize = BitConverter.ToUInt32(data, off + 16);
                uint rawPtr = BitConverter.ToUInt32(data, off + 20);
                long end = rawPtr + (long)rawSize;
                if (end > maxRawEnd) maxRawEnd = end;
            }
            if (maxRawEnd == 0)
                throw new ContainerException("PE 中没有可用的节，无法定位 overlay");

            long aligned = ((maxRawEnd + OverlayAlignment - 1) / OverlayAlignment) * OverlayAlignment;
            return aligned;
        }

        /// <summary>兜底：以 512 字节为步长扫描 magic（NSIS 的做法）。</summary>
        public static long FindOverlayByScan(byte[] data)
        {
            for (long off = 0; off + OverlayHeaderSize <= data.Length; off += OverlayAlignment)
            {
                if (MagicMatches(data, off)) return off;
            }
            throw new ContainerException("按 512 步长扫描未找到 overlay magic");
        }

        private void ValidateStructure()
        {
            var seen = new HashSet<string>();
            var spans = new List<KeyValuePair<long, long>>();
            foreach (var e in Entries)
            {
                if (!seen.Add(e.Name))
                    throw new ContainerException("区段名重复：" + e.Name);
                if (e.Offset < 0 || e.StoredSize < 0 || e.OriginalSize < 0)
                    throw new ContainerException("区段 " + e.Name + " 出现负值");
                if (e.Offset + e.StoredSize > _raw.Length - OverlayStart)
                    throw new ContainerException("区段 " + e.Name + " 数据越界");
                spans.Add(new KeyValuePair<long, long>(e.Offset, e.Offset + e.StoredSize));
            }
            spans.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int i = 0; i + 1 < spans.Count; i++)
            {
                if (spans[i].Value > spans[i + 1].Key)
                    throw new ContainerException("区段数据重叠");
            }
        }

        public SectionEntry Section(string name)
        {
            foreach (var e in Entries)
            {
                if (e.Name == name) return e;
            }
            throw new ContainerException("容器中没有区段 " + name);
        }

        public bool HasSection(string name)
        {
            foreach (var e in Entries)
            {
                if (e.Name == name) return true;
            }
            return false;
        }

        /// <summary>读取区段的存储态字节（不解压）。</summary>
        public byte[] ReadSectionRaw(string name)
        {
            var e = Section(name);
            long start = OverlayStart + e.Offset;
            long end = start + e.StoredSize;
            if (end > _raw.Length)
                throw new ContainerException("区段 " + name + " 越界");
            var buf = new byte[e.StoredSize];
            Buffer.BlockCopy(_raw, (int)start, buf, 0, (int)e.StoredSize);
            return buf;
        }

        /// <summary>读取并解压区段；verify=true 时校验 SHA-256。</summary>
        public byte[] ReadSection(string name, bool verify)
        {
            var e = Section(name);
            byte[] data = Decompress(ReadSectionRaw(name), e.Codec, e.OriginalSize);
            if (verify)
            {
                byte[] actual = ComputeSha256(data);
                if (!BytesEqual(actual, e.Sha256))
                    throw new ContainerException(
                        "区段 " + name + " 哈希不匹配：期望 " + ToHex(e.Sha256) +
                        "，实际 " + ToHex(actual) + "（产物损坏）");
            }
            return data;
        }

        public string ReadSectionAsText(string name, bool verify)
        {
            return Encoding.UTF8.GetString(ReadSection(name, verify));
        }

        public static byte[] Decompress(byte[] data, uint codec, long originalSize)
        {
            byte[] result;
            if (codec == CodecRaw)
            {
                result = data;
            }
            else if (codec == CodecDeflate)
            {
                // net40 可用；输出为裸 DEFLATE（RFC 1951）
                using (var input = new MemoryStream(data, false))
                using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
                using (var output = new MemoryStream())
                {
                    var buffer = new byte[8192];
                    int read;
                    while ((read = deflate.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, read);
                    }
                    result = output.ToArray();
                }
            }
            else
            {
                throw new ContainerException("未知 codec：" + codec);
            }
            if (originalSize >= 0 && result.LongLength != originalSize)
                throw new ContainerException("解压后长度不符：期望 " + originalSize + "，实际 " + result.Length);
            return result;
        }

        public static byte[] ComputeSha256(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                return sha.ComputeHash(data);
            }
        }

        public static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        public static string ToHex(byte[] data)
        {
            var sb = new StringBuilder(data.Length * 2);
            for (int i = 0; i < data.Length; i++)
            {
                sb.Append(data[i].ToString("x2"));
            }
            return sb.ToString();
        }

        /// <summary>显式小端读取 64 位整数（不依赖机器字节序）。</summary>
        public static long ReadInt64Public(byte[] buf, int offset)
        {
            long v = 0;
            for (int i = 7; i >= 0; i--)
            {
                v = (v << 8) | buf[offset + i];
            }
            return v;
        }

        /// <summary>显式小端读取无符号 32 位整数（不依赖机器字节序）。</summary>
        public static uint ReadUInt32(byte[] buf, int offset)
        {
            uint v = 0;
            for (int i = 3; i >= 0; i--)
            {
                v = (v << 8) | buf[offset + i];
            }
            return v;
        }
    }
}
