using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace SetupCraft.Bootstrap
{
    /// <summary>
    /// 自包含容器解析器（与 Sc.Pack 格式一致，但不引用 Sc.Pack.dll —— stub 运行时只有自身 + .NET 4）。
    /// 定位 PE overlay → 解析 32B 头 + 80B 区段表 → 解压/校验 → 释放目录包。
    /// </summary>
    internal sealed class BsEntry
    {
        public string Name;
        public long Offset, StoredSize, OriginalSize;
        public uint Codec;
        public byte[] Sha;
    }

    internal sealed class BsContainer
    {
        private readonly byte[] _raw;
        private readonly long _overlay;
        private readonly List<BsEntry> _entries;
        public int FileSize { get { return _raw.Length; } }
        public long OverlayStart { get { return _overlay; } }

        private BsContainer(byte[] raw, long overlay, List<BsEntry> entries)
        { _raw = raw; _overlay = overlay; _entries = entries; }

        public static BsContainer Open(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            long overlay = FindOverlay(data);
            uint version = U32(data, (int)overlay + 4);
            if (version != 1) throw new InvalidDataException("不支持的容器版本：" + version);
            uint count = U32(data, (int)overlay + 24);
            List<BsEntry> entries = new List<BsEntry>();
            int p = (int)overlay + 32;
            for (int i = 0; i < count; i++)
            {
                BsEntry e = new BsEntry();
                byte[] name = new byte[16];
                Buffer.BlockCopy(data, p, name, 0, 16);
                int nul = Array.IndexOf(name, (byte)0);
                e.Name = Encoding.UTF8.GetString(name, 0, nul < 0 ? 16 : nul);
                e.Offset = I64(data, p + 16);
                e.StoredSize = I64(data, p + 24);
                e.OriginalSize = I64(data, p + 32);
                e.Codec = U32(data, p + 40);
                e.Sha = new byte[32];
                Buffer.BlockCopy(data, p + 48, e.Sha, 0, 32);
                entries.Add(e);
                p += 80;
            }
            return new BsContainer(data, overlay, entries);
        }

        public bool Has(string name)
        { foreach (BsEntry e in _entries) if (e.Name == name) return true; return false; }

        /// <summary>区段解压后原始大小（磁盘空间预检用真实载荷大小，而非压缩后的包大小）。无此区段返回 -1。</summary>
        public long GetOriginalSize(string name)
        {
            foreach (BsEntry e in _entries) if (e.Name == name) return e.OriginalSize;
            return -1;
        }

        public byte[] Read(string name) { return Read(name, null); }

        /// <summary>带解压进度回调的区段读取（0..100），供 bootstrap 显示真实进度。</summary>
        public byte[] Read(string name, Action<int> progress)
        {
            BsEntry found = null;
            foreach (BsEntry e in _entries) if (e.Name == name) { found = e; break; }
            if (found == null) throw new InvalidDataException("缺少区段：" + name);
            long start = _overlay + found.Offset;
            if (start + found.StoredSize > _raw.Length) throw new InvalidDataException("区段越界：" + name);
            byte[] stored = new byte[found.StoredSize];
            Buffer.BlockCopy(_raw, (int)start, stored, 0, (int)found.StoredSize);
            byte[] data = Decompress(stored, found.Codec, found.OriginalSize, progress);
            byte[] hash;
            using (SHA256 sha = SHA256.Create()) hash = sha.ComputeHash(data);
            for (int i = 0; i < 32; i++)
                if (hash[i] != found.Sha[i]) throw new InvalidDataException("区段 SHA-256 不匹配：" + name);
            return data;
        }

        public string ReadText(string name) { return Encoding.UTF8.GetString(Read(name)); }

        public static byte[] Decompress(byte[] stored, uint codec, long original)
        { return Decompress(stored, codec, original, null); }

        /// <summary>解压并按已产出字节数报告 0..100 进度（长度未知时按 inflater 输入推进）。</summary>
        public static byte[] Decompress(byte[] stored, uint codec, long original, Action<int> progress)
        {
            byte[] result;
            if (codec == 0) result = stored;
            else if (codec == 1)
            {
                using (MemoryStream ms = new MemoryStream(stored, false))
                using (DeflateStream ds = new DeflateStream(ms, CompressionMode.Decompress))
                using (MemoryStream outMs = new MemoryStream())
                {
                    byte[] buf = new byte[16384];
                    int n;
                    int lastReport = -1;
                    while ((n = ds.Read(buf, 0, buf.Length)) > 0)
                    {
                        outMs.Write(buf, 0, n);
                        if (progress != null && original > 0)
                        {
                            int pct = (int)(outMs.Length * 100 / original);
                            if (pct > lastReport && pct < 100) { lastReport = pct; progress(pct); }
                        }
                    }
                    result = outMs.ToArray();
                }
            }
            else throw new InvalidDataException("未知 codec：" + codec);
            if (result.LongLength != original) throw new InvalidDataException("解压长度不符");
            if (progress != null) progress(100);
            return result;
        }

        /// <summary>把目录包字节解到目标目录（格式与 PackageBuilder.PackDirectory 一致）。</summary>
        public static int ExtractDirectoryPackage(byte[] pkg, string targetDir)
        { return ExtractDirectoryPackage(pkg, targetDir, null); }

        /// <summary>释放目录包，逐文件报告 (已完成数, 总数)。</summary>
        public static int ExtractDirectoryPackage(byte[] pkg, string targetDir, Action<int, int> progress)
        {
            if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);
            // 空载荷标记（1 字节 0x50）
            if (pkg.Length == 1 && pkg[0] == 0x50) { if (progress != null) progress(0, 0); return 0; }
            int total = CountEntries(pkg);
            int pos = 0, count = 0;
            while (pos + 12 <= pkg.Length)
            {
                // 格式：4B 名长 + UTF8 名字 + 8B 内容长 + 内容（与 PackageBuilder.PackDirectory 一致）
                int nameLen = (int)U32(pkg, pos); pos += 4;
                if (nameLen < 0 || pos + nameLen + 8 > pkg.Length) break;
                string rel = Encoding.UTF8.GetString(pkg, pos, nameLen); pos += nameLen;
                long dataLen = I64(pkg, pos); pos += 8;
                if (dataLen < 0 || pos + dataLen > pkg.Length) break;
                string full = Path.Combine(targetDir, rel);
                string dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                byte[] content = new byte[dataLen];
                Buffer.BlockCopy(pkg, pos, content, 0, (int)dataLen);
                File.WriteAllBytes(full, content);
                pos += (int)dataLen;
                count++;
                if (progress != null) progress(count, total);
            }
            return count;
        }

        private static int CountEntries(byte[] pkg)
        {
            int pos = 0, count = 0;
            while (pos + 12 <= pkg.Length)
            {
                int nameLen = (int)U32(pkg, pos); pos += 4;
                if (nameLen < 0 || pos + nameLen + 8 > pkg.Length) break;
                pos += nameLen;
                long dataLen = I64(pkg, pos); pos += 8;
                if (dataLen < 0 || pos + dataLen > pkg.Length) break;
                pos += (int)dataLen;
                count++;
            }
            return count;
        }

        private static long FindOverlay(byte[] d)
        {
            if (d.Length < 0x40 || d[0] != 'M' || d[1] != 'Z') throw new InvalidDataException("不是 PE 文件");
            int pe = BitConverter.ToInt32(d, 0x3C);
            if (pe < 0 || pe + 24 > d.Length) throw new InvalidDataException("e_lfanew 越界");
            if (d[pe] != 'P' || d[pe + 1] != 'E') throw new InvalidDataException("缺少 PE 签名");
            int coff = pe + 4;
            ushort sections = BitConverter.ToUInt16(d, coff + 2);
            ushort opt = BitConverter.ToUInt16(d, coff + 16);
            int table = coff + 20 + opt;
            long maxEnd = 0;
            for (int i = 0; i < sections; i++)
            {
                int o = table + i * 40;
                uint rs = BitConverter.ToUInt32(d, o + 16);
                uint rp = BitConverter.ToUInt32(d, o + 20);
                long end = rp + (long)rs;
                if (end > maxEnd) maxEnd = end;
            }
            if (maxEnd == 0) throw new InvalidDataException("PE 无节数据");
            long aligned = ((maxEnd + 511) / 512) * 512;
            if (aligned + 32 > d.Length) throw new InvalidDataException("无 overlay");
            if (!(d[aligned] == 'S' && d[aligned + 1] == 'C' && d[aligned + 2] == 'P' && d[aligned + 3] == 'K'))
                throw new InvalidDataException("overlay magic 不是 SCPK");
            return aligned;
        }

        private static uint U32(byte[] b, int o)
        {
            uint v = 0; for (int i = 3; i >= 0; i--) v = (v << 8) | b[o + i]; return v;
        }

        private static long I64(byte[] b, int o)
        {
            long v = 0; for (int i = 7; i >= 0; i--) v = (v << 8) | b[o + i]; return v;
        }
    }
}
