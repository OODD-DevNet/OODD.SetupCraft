using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace SetupCraft.Pack
{
    /// <summary>
    /// 容器读取器（docs/07，格式与 proto/SContainer/csharp 一致）。
    /// 支持两种定位：纯 overlay（V1 Writer 产物，magic 在 offset 0）、
    /// PE + overlay（未来 stub 追加场景，按 PE 节表算 overlay 起点或 512 步长扫描）。
    /// 读取时校验：版本、区段名唯一、无越界/重叠、SHA-256（verify=true）。
    /// </summary>
    public sealed class ScContainerReader
    {
        private readonly byte[] _raw;
        private readonly long _overlayStart;
        private readonly List<ScSectionEntry> _entries;

        public long OverlayStart { get { return _overlayStart; } }
        public IList<ScSectionEntry> Entries { get { return _entries; } }
        public int FileSize { get { return _raw.Length; } }

        private ScContainerReader(byte[] raw, long overlayStart, List<ScSectionEntry> entries)
        {
            _raw = raw; _overlayStart = overlayStart; _entries = entries;
        }

        public static ScContainerReader Open(string path)
        {
            return Parse(File.ReadAllBytes(path));
        }

        public static ScContainerReader Parse(byte[] data)
        {
            if (data == null || data.Length < ScContainerFormat.HeaderSize)
                throw new ScContainerException("容器数据过短");

            long overlay = 0;
            if (!MagicAt(data, 0))
            {
                overlay = FindOverlayInPe(data);
                if (overlay < 0) overlay = FindByScan(data);
            }

            uint version = ReadU32(data, (int)overlay + 4);
            if (version != ScContainerFormat.FormatVersion)
                throw new ScContainerException("不支持的容器版本：" + version);
            uint count = ReadU32(data, (int)overlay + 24);

            List<ScSectionEntry> entries = new List<ScSectionEntry>();
            int cursor = (int)overlay + ScContainerFormat.HeaderSize;
            for (int i = 0; i < count; i++)
            {
                ScSectionEntry e = new ScSectionEntry();
                byte[] nameBytes = new byte[ScContainerFormat.NameSize];
                Buffer.BlockCopy(data, cursor, nameBytes, 0, ScContainerFormat.NameSize);
                int nul = Array.IndexOf(nameBytes, (byte)0);
                if (nul < 0) nul = nameBytes.Length;
                e.Name = Encoding.UTF8.GetString(nameBytes, 0, nul);
                e.Offset = ReadI64(data, cursor + 16);
                e.StoredSize = ReadI64(data, cursor + 24);
                e.OriginalSize = ReadI64(data, cursor + 32);
                e.Codec = ReadU32(data, cursor + 40);
                e.Sha256 = new byte[32];
                Buffer.BlockCopy(data, cursor + 48, e.Sha256, 0, 32);
                entries.Add(e);
                cursor += ScContainerFormat.EntrySize;
            }

            ScContainerReader reader = new ScContainerReader(data, overlay, entries);
            reader.Validate();
            return reader;
        }

        private void Validate()
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            List<KeyValuePair<long, long>> spans = new List<KeyValuePair<long, long>>();
            long dataLimit = _raw.Length - _overlayStart;
            foreach (ScSectionEntry e in _entries)
            {
                if (!seen.Add(e.Name)) throw new ScContainerException("区段名重复：" + e.Name);
                if (e.Offset < 0 || e.StoredSize < 0 || e.OriginalSize < 0)
                    throw new ScContainerException("区段 " + e.Name + " 含负值");
                if (e.Offset + e.StoredSize > dataLimit)
                    throw new ScContainerException("区段 " + e.Name + " 数据越界");
                if (e.Codec != ScContainerFormat.CodecRaw && e.Codec != ScContainerFormat.CodecDeflate)
                    throw new ScContainerException("区段 " + e.Name + " 未知 codec：" + e.Codec);
                spans.Add(new KeyValuePair<long, long>(e.Offset, e.Offset + e.StoredSize));
            }
            spans.Sort(delegate(KeyValuePair<long, long> a, KeyValuePair<long, long> b) { return a.Key.CompareTo(b.Key); });
            for (int i = 0; i + 1 < spans.Count; i++)
                if (spans[i].Value > spans[i + 1].Key)
                    throw new ScContainerException("区段数据重叠");
        }

        public bool HasSection(string name)
        {
            foreach (ScSectionEntry e in _entries) if (e.Name == name) return true;
            return false;
        }

        public ScSectionEntry Section(string name)
        {
            foreach (ScSectionEntry e in _entries) if (e.Name == name) return e;
            throw new ScContainerException("容器中没有区段：" + name);
        }

        /// <summary>读取并解压区段；verify=true 时校验 SHA-256（产物损坏即抛）。</summary>
        public byte[] ReadSection(string name, bool verify)
        {
            ScSectionEntry e = Section(name);
            long start = _overlayStart + e.Offset;
            if (start + e.StoredSize > _raw.Length) throw new ScContainerException("区段越界：" + name);
            byte[] stored = new byte[e.StoredSize];
            Buffer.BlockCopy(_raw, (int)start, stored, 0, (int)e.StoredSize);

            byte[] result = Decompress(stored, e.Codec, e.OriginalSize);
            if (verify)
            {
                byte[] actual = ScContainerWriter.Sha(result);
                if (!BytesEqual(actual, e.Sha256))
                    throw new ScContainerException("区段 " + name + " SHA-256 不匹配（产物损坏）");
            }
            return result;
        }

        public string ReadText(string name, bool verify)
        {
            return Encoding.UTF8.GetString(ReadSection(name, verify));
        }

        /// <summary>校验全部区段的 SHA-256；任一损坏返回 false。</summary>
        public bool VerifyAll()
        {
            try { foreach (ScSectionEntry e in _entries) ReadSection(e.Name, true); return true; }
            catch (ScContainerException) { return false; }
        }

        /// <summary>把 PAYLOAD 区段解压到目标目录（文件清单由 MANIFEST 的 files 字段外部提供时调用）。</summary>
        public void ExtractPayload(string targetDir)
        {
            if (!HasSection(ScContainerFormat.SecPayload)) return;
            byte[] payload = ReadSection(ScContainerFormat.SecPayload, true);
            // PAYLOAD 是简单格式：每条 = 4B 名字长度 + UTF8 名字 + 8B 内容长度 + 内容（net40 确定性）
            int pos = 0;
            while (pos + 12 <= payload.Length)
            {
                // 格式：4B 名长 + UTF8 名字 + 8B 内容长 + 内容（与 PackageBuilder.PackDirectory 一致）
                int nameLen = (int)ReadU32(payload, pos); pos += 4;
                if (nameLen < 0 || pos + nameLen + 8 > payload.Length) break;
                string rel = Encoding.UTF8.GetString(payload, pos, nameLen); pos += nameLen;
                long dataLen = ReadI64(payload, pos); pos += 8;
                if (dataLen < 0 || pos + dataLen > payload.Length) break;
                string full = Path.Combine(targetDir, rel);
                string dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                byte[] content = new byte[dataLen];
                Buffer.BlockCopy(payload, pos, content, 0, (int)dataLen);
                File.WriteAllBytes(full, content);
                pos += (int)dataLen;
            }
        }

        public static byte[] Decompress(byte[] data, uint codec, long originalSize)
        {
            byte[] result;
            if (codec == ScContainerFormat.CodecRaw) result = data;
            else if (codec == ScContainerFormat.CodecDeflate)
            {
                using (MemoryStream input = new MemoryStream(data, false))
                using (DeflateStream ds = new DeflateStream(input, CompressionMode.Decompress))
                using (MemoryStream output = new MemoryStream())
                {
                    byte[] buf = new byte[8192];
                    int n;
                    while ((n = ds.Read(buf, 0, buf.Length)) > 0) output.Write(buf, 0, n);
                    result = output.ToArray();
                }
            }
            else throw new ScContainerException("未知 codec：" + codec);
            if (originalSize >= 0 && result.LongLength != originalSize)
                throw new ScContainerException("解压长度不符：期望 " + originalSize + "，实际 " + result.LongLength);
            return result;
        }

        public static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static bool MagicAt(byte[] d, long off)
        {
            if (off < 0 || off + 4 > d.Length) return false;
            for (int i = 0; i < 4; i++) if (d[off + i] != ScContainerFormat.Magic[i]) return false;
            return true;
        }

        private static long FindOverlayInPe(byte[] d)
        {
            if (d.Length < 0x40 || d[0] != 'M' || d[1] != 'Z') return -1;
            int pe = BitConverter.ToInt32(d, 0x3C);
            if (pe < 0 || pe + 24 > d.Length) return -1;
            if (d[pe] != 'P' || d[pe + 1] != 'E') return -1;
            int coff = pe + 4;
            ushort sections = BitConverter.ToUInt16(d, coff + 2);
            ushort optSize = BitConverter.ToUInt16(d, coff + 16);
            int table = coff + 20 + optSize;
            long maxEnd = 0;
            for (int i = 0; i < sections; i++)
            {
                int off = table + i * 40;
                if (off + 24 > d.Length) return -1;
                uint rawSize = BitConverter.ToUInt32(d, off + 16);
                uint rawPtr = BitConverter.ToUInt32(d, off + 20);
                long end = rawPtr + (long)rawSize;
                if (end > maxEnd) maxEnd = end;
            }
            if (maxEnd == 0) return -1;
            long aligned = ((maxEnd + 511) / 512) * 512;
            if (MagicAt(d, aligned)) return aligned;
            return -1;
        }

        private static long FindByScan(byte[] d)
        {
            for (long off = 0; off + ScContainerFormat.HeaderSize <= d.Length; off += 512)
                if (MagicAt(d, off)) return off;
            return -1;
        }

        private static uint ReadU32(byte[] b, int o)
        {
            uint v = 0;
            for (int i = 3; i >= 0; i--) v = (v << 8) | b[o + i];
            return v;
        }

        private static long ReadI64(byte[] b, int o)
        {
            long v = 0;
            for (int i = 7; i >= 0; i--) v = (v << 8) | b[o + i];
            return v;
        }
    }
}
