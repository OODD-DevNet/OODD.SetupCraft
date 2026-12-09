using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace SetupCraft.Pack
{
    /// <summary>
    /// SetupCraft 单文件区段容器（docs/07 / W10）：
    /// overlay = SCPK 32B 头 + N×80B 区段表 + 区段数据区。
    /// 头：0x00 magic[4] | 0x04 formatVersion u32 | 0x08 runtimeOffset i64
    ///     0x10 runtimeSize i64 | 0x18 sectionCount u32 | 0x1C flags u32
    /// 区段条目：name[16] | offset i64 | storedSize i64 | originalSize i64 | codec u32 | sha256[32] = 80B
    /// 五个逻辑区段：MANIFEST / PAGES / THEME / PAYLOAD / RUNTIME（codec=Deflate 或 Raw）。
    /// stub 只读前 24 字节（magic+version+runtimeOffset+runtimeSize）——窄契约。
    /// net40、零第三方依赖、确定性写入。
    /// </summary>
    public static class ScContainerFormat
    {
        public static readonly byte[] Magic = { (byte)'S', (byte)'C', (byte)'P', (byte)'K' };
        public const uint FormatVersion = 1;
        public const int HeaderSize = 32;
        public const int BootstrapSize = 24;
        public const int EntrySize = 80;
        public const int NameSize = 16;
        public const uint CodecRaw = 0;
        public const uint CodecDeflate = 1;
        /// <summary>
        /// Issue #16：预留 codec 值（V2 启用；net40 无内置 LZMA/xz，当前 Reader/Writer 显式拒绝，
        /// 不会误当 Raw/Deflate 解析）。codec 字段早已是 u32，新增常量零格式变更。
        /// </summary>
        public const uint CodecLzma = 2;
        public const uint CodecXz = 3;

        public const string SecManifest = "MANIFEST";
        public const string SecPages = "PAGES";
        public const string SecTheme = "THEME";
        public const string SecPayload = "PAYLOAD";
        public const string SecRuntime = "RUNTIME";
        /// <summary>可选区段：工程整句翻译表（不在 AllSections 里，旧工程/旧 Reader 零影响）。</summary>
        public const string SecI18n = "I18N";
        /// <summary>可选区段：Lua 脚本源码 JSON（不在 AllSections 里，无脚本工程形态不变）。</summary>
        public const string SecScripts = "SCRIPTS";

        public static readonly string[] AllSections =
        {
            SecManifest, SecPages, SecTheme, SecPayload, SecRuntime
        };
    }

    public sealed class ScContainerException : Exception
    {
        public ScContainerException(string msg) : base(msg) { }
    }

    /// <summary>一个待写入的区段（内存态）。</summary>
    public sealed class ScSectionInput
    {
        public string Name { get; set; }
        public byte[] Data { get; set; }
        public bool Compress { get; set; }
        public ScSectionInput(string name, byte[] data, bool compress)
        {
            Name = name; Data = data; Compress = compress;
        }
    }

    /// <summary>区段表条目（解析结果，80B）。</summary>
    public sealed class ScSectionEntry
    {
        public string Name { get; set; }
        public long Offset { get; set; }
        public long StoredSize { get; set; }
        public long OriginalSize { get; set; }
        public uint Codec { get; set; }
        public byte[] Sha256 { get; set; }
    }

    /// <summary>
    /// 容器写入器：按确定性格式生成 overlay 字节。
    /// 确定性：区段按名称 Ordinal 排序；数据区紧凑排列；头部无时间戳/随机数。
    /// 同一组区段输入必得逐字节相同的输出（支撑 W10 ③ 交叉对拍）。
    /// </summary>
    public sealed class ScContainerWriter
    {
        public byte[] Build(IList<ScSectionInput> sections)
        {
            if (sections == null) throw new ArgumentNullException("sections");
            List<ScSectionInput> sorted = new List<ScSectionInput>(sections);
            sorted.Sort(delegate(ScSectionInput a, ScSectionInput b)
            {
                return string.CompareOrdinal(a.Name, b.Name);
            });

            int count = sorted.Count;
            long tableEnd = ScContainerFormat.HeaderSize + (long)count * ScContainerFormat.EntrySize;
            // 数据区从 tableEnd 开始，每个区段相对 overlay 起点
            List<byte[]> stored = new List<byte[]>();
            List<ScSectionEntry> entries = new List<ScSectionEntry>();
            long cursor = tableEnd;

            foreach (ScSectionInput s in sorted)
            {
                if (Encoding.UTF8.GetByteCount(s.Name) > ScContainerFormat.NameSize)
                    throw new ScContainerException("区段名超过 16 字节：" + s.Name);
                byte[] original = s.Data ?? new byte[0];
                byte[] data = s.Compress ? Deflate(original) : original;
                stored.Add(data);

                ScSectionEntry e = new ScSectionEntry();
                e.Name = s.Name;
                e.Offset = cursor;
                e.StoredSize = data.Length;
                e.OriginalSize = original.Length;
                e.Codec = s.Compress ? ScContainerFormat.CodecDeflate : ScContainerFormat.CodecRaw;
                e.Sha256 = Sha(original);
                entries.Add(e);
                cursor += data.Length;
            }

            long total = cursor;
            if (total > int.MaxValue) throw new ScContainerException("容器超过 2GB（net40 单数组上限）");
            byte[] result = new byte[(int)total];

            // 头 32B（显式小端）
            Copy(ScContainerFormat.Magic, result, 0);
            WriteU32(result, 4, ScContainerFormat.FormatVersion);
            ScSectionEntry runtime = Find(entries, ScContainerFormat.SecRuntime);
            WriteI64(result, 8, runtime == null ? 0 : runtime.Offset);
            WriteI64(result, 16, runtime == null ? 0 : runtime.StoredSize);
            WriteU32(result, 24, (uint)count);
            WriteU32(result, 28, 0); // flags

            // 区段表
            int p = ScContainerFormat.HeaderSize;
            foreach (ScSectionEntry e in entries)
            {
                byte[] name = new byte[ScContainerFormat.NameSize];
                byte[] nb = Encoding.UTF8.GetBytes(e.Name);
                Copy(nb, name, 0);
                Copy(name, result, p);
                WriteI64(result, p + 16, e.Offset);
                WriteI64(result, p + 24, e.StoredSize);
                WriteI64(result, p + 32, e.OriginalSize);
                WriteU32(result, p + 40, e.Codec);
                // +44..+47 保留 4 字节对齐填充（proto 格式：sha256 从 +48 开始）
                Copy(e.Sha256, result, p + 48);
                p += ScContainerFormat.EntrySize;
            }

            // 数据区
            for (int i = 0; i < entries.Count; i++)
                Copy(stored[i], result, (int)entries[i].Offset);

            return result;
        }

        private static ScSectionEntry Find(List<ScSectionEntry> list, string name)
        {
            foreach (ScSectionEntry e in list) if (e.Name == name) return e;
            return null;
        }

        public static byte[] Deflate(byte[] data)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                // net40 DeflateStream 无 compressionLevel 重载，输出确定
                using (DeflateStream ds = new DeflateStream(ms, CompressionMode.Compress, true))
                    ds.Write(data, 0, data.Length);
                return ms.ToArray();
            }
        }

        public static byte[] Sha(byte[] data)
        {
            using (SHA256 sha = SHA256.Create()) return sha.ComputeHash(data);
        }

        internal static void Copy(byte[] src, byte[] dst, int offset)
        {
            Buffer.BlockCopy(src, 0, dst, offset, src.Length);
        }

        internal static void WriteU32(byte[] buf, int offset, uint v)
        {
            for (int i = 0; i < 4; i++) buf[offset + i] = (byte)(v >> (8 * i));
        }

        internal static void WriteI64(byte[] buf, int offset, long v)
        {
            for (int i = 0; i < 8; i++) buf[offset + i] = (byte)(v >> (8 * i));
        }
    }
}
