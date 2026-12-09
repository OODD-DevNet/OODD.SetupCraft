using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace SetupCraft.Pack
{
    /// <summary>
    /// 直接从 setup.exe 容器里"边解压边写目标目录"的流式释放器。
    /// 与旧链路（bootstrap 先把 232MB PAYLOAD 全量解压到临时目录，安装器再逐文件复制）的本质区别：
    ///   ① 不落临时副本，磁盘峰值从 2×载荷 降到 1×载荷；
    ///   ② 不需要把整个 exe 读进 byte[]，支持数 GB 级安装包（ScContainerReader.Parse 会 OOM）；
    ///   ③ 首字节即可开始安装，不必等全量解压完成；
    ///   ④ 解压过程中按字节报告真实进度，SHA-256 边读边校验，坏包在写完前就能发现。
    /// 目录包格式与 PackageBuilder.PackDirectory 一致：4B 名长 + UTF8 名字 + 8B 内容长 + 内容。
    /// </summary>
    public static class PayloadStreamer
    {
        /// <summary>报告 (已解压字节, 总字节, 当前文件)。总字节来自区段头，未解压时也可显示百分比。</summary>
        public delegate void PayloadProgress(long doneBytes, long totalBytes, string currentFile);

        /// <summary>
        /// v2.0：覆盖前文件备份钩子（参数是即将被覆盖的目标文件绝对路径）。Sc.Pack 零依赖，
        /// 由上层（CopyFilesExecutor）在调用 Extract 前后桥接到 InPlaceSnapshot；未设置时零开销。
        /// </summary>
        public static System.Action<string> BeforeWrite;

        public sealed class Result
        {
            public int FileCount;
            public long ByteCount;
            public long TotalBytes;
            public readonly List<string> Created = new List<string>();
        }

        /// <summary>把 setup.exe 中 PAYLOAD 区段流式释放到 targetDir；返回已创建文件清单用于回滚。</summary>
        public static Result Extract(string packagePath, string targetDir, PayloadProgress progress)
        {
            return Extract(packagePath, targetDir, progress, OverwritePolicy.Always);
        }

        /// <summary>
        /// Issue #43：带覆盖策略的释放。overwrite=always（默认零回归）/ skipIfExists /
        /// ifNewer / ifNewerVersion；流式路径下非 always 一律"目标存在即跳过"。
        /// </summary>
        public static Result Extract(string packagePath, string targetDir, PayloadProgress progress, string overwrite)
        {
            return Extract(packagePath, targetDir, progress, overwrite, null);
        }

        /// <summary>
        /// v1.3.4：带 include 过滤的流式释放。include 为分号分隔的相对路径前缀（如 "redist\\;tools\\"），
        /// 只落盘匹配的条目；不匹配的条目仍从流中读完（保持解压游标与 SHA-256 校验一致），但不写盘、不进回滚清单。
        /// 用途：依赖包在 prepare 阶段单独释放到 payloadDir，避免与主安装一起把整个载荷再解一遍。
        /// include 为空/null = 释放全部（零回归）。
        /// </summary>
        public static Result Extract(string packagePath, string targetDir, PayloadProgress progress, string overwrite, string include)
        {
            return Extract(packagePath, targetDir, progress, overwrite, include, null);
        }

        /// <summary>
        /// v2.1：带 include + exclude 过滤的流式释放（组件级可选目录）。exclude 为分号分隔的相对路径前缀
        /// （如 "docs\\"），命中者不写盘、不进回滚清单；exclude 优先于 include。两者都为空 = 释放全部。
        /// 典型用途：主 copyFiles 动作排除 docs\\，docs 由归属可选组件的独立动作用 include="docs\\" 释放，
        /// 使"取消勾选使用文档"真正生效（而不是把 docs 混在主程序里无条件复制）。
        /// </summary>
        public static Result Extract(string packagePath, string targetDir, PayloadProgress progress, string overwrite, string include, string exclude)
        {
            if (string.IsNullOrEmpty(packagePath) || !File.Exists(packagePath))
                throw new FileNotFoundException("找不到安装包，无法流式释放载荷", packagePath ?? "");
            Result result = new Result();
            if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);
            string[] includes = ParseIncludes(include);
            string[] excludes = ParseIncludes(exclude);

            using (FileStream fs = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                long overlayStart;
                ScSectionEntry entry = LocatePayload(fs, out overlayStart);
                result.TotalBytes = entry.OriginalSize;
                if (entry.StoredSize <= 0) return result; // 空载荷
                // 区段表里的 Offset 相对 SCPK overlay 起点；带 stub 的 setup.exe 中 overlay>0，
                // 必须叠加才是文件绝对偏移。少了这一步会从 stub 零填充区读到错误字节，
                // DeflateStream 随即抛"块的长度与它的补集不匹配"（用户安装时的真实报错）。
                fs.Seek(overlayStart + entry.Offset, SeekOrigin.Begin);

                Stream raw = fs;
                IDisposable owned = null;
                if (entry.Codec == ScContainerFormat.CodecDeflate)
                {
                    DeflateStream ds = new DeflateStream(fs, CompressionMode.Decompress, true);
                    raw = ds; owned = ds;
                }
                else if (entry.Codec != ScContainerFormat.CodecRaw)
                    throw new ScContainerException("PAYLOAD 未知 codec：" + entry.Codec);

                try
                {
                    using (HashingStream hashed = new HashingStream(raw))
                    {
                        ReadEntries(hashed, targetDir, result, progress, overwrite, includes, excludes);
                        byte[] digest = hashed.Finish();
                        if (entry.Sha256 == null || digest.Length != entry.Sha256.Length)
                            throw new ScContainerException("PAYLOAD 缺少 SHA-256（区段=" +
                                (entry.Sha256 == null ? "null" : entry.Sha256.Length.ToString()) +
                                "，摘要=" + digest.Length + "）");
                        for (int i = 0; i < digest.Length; i++)
                            if (digest[i] != entry.Sha256[i])
                                throw new ScContainerException("PAYLOAD SHA-256 校验失败（文件可能损坏）");
                        result.ByteCount = hashed.BytesRead;
                    }
                }
                finally { if (owned != null) owned.Dispose(); }
            }
            if (progress != null) progress(result.ByteCount, Math.Max(result.ByteCount, 1), "");
            return result;
        }

        /// <summary>只读取 exe 头部（不加载整个包）定位 PAYLOAD 区段表项。</summary>
        private static ScSectionEntry LocatePayload(FileStream fs, out long overlayStart)
        {
            byte[] head = new byte[1024 * 1024];
            int len = fs.Read(head, 0, head.Length);
            if (len < ScContainerFormat.HeaderSize) throw new ScContainerException("安装包头部过短");
            int overlay = -1;
            for (int p = 0; p + 4 <= len; p += 512)
            {
                if (head[p] == ScContainerFormat.Magic[0] && head[p + 1] == ScContainerFormat.Magic[1] &&
                    head[p + 2] == ScContainerFormat.Magic[2] && head[p + 3] == ScContainerFormat.Magic[3])
                { overlay = p; break; }
            }
            if (overlay < 0) throw new ScContainerException("安装包中找不到 SCPK 容器标记");
            if (overlay + ScContainerFormat.HeaderSize > len) throw new ScContainerException("容器头不完整");
            if (I32(head, overlay + 4) != ScContainerFormat.FormatVersion)
                throw new ScContainerException("不支持的容器版本");
            uint count = (uint)I32(head, overlay + 24);
            int cursor = overlay + ScContainerFormat.HeaderSize;
            for (uint i = 0; i < count; i++)
            {
                if (cursor + ScContainerFormat.EntrySize > len) throw new ScContainerException("区段表不完整");
                int nul = Array.IndexOf(head, (byte)0, cursor, ScContainerFormat.NameSize);
                if (nul < 0) nul = cursor + ScContainerFormat.NameSize;
                string name = Encoding.UTF8.GetString(head, cursor, nul - cursor);
                if (string.Equals(name, ScContainerFormat.SecPayload, StringComparison.Ordinal))
                {
                    ScSectionEntry e = new ScSectionEntry();
                    e.Name = name;
                    e.Offset = I64(head, cursor + 16);
                    e.StoredSize = I64(head, cursor + 24);
                    e.OriginalSize = I64(head, cursor + 32);
                    e.Codec = (uint)I32(head, cursor + 40);
                    e.Sha256 = new byte[32];
                    Buffer.BlockCopy(head, cursor + 48, e.Sha256, 0, 32);
                    overlayStart = overlay;
                    return e;
                }
                cursor += ScContainerFormat.EntrySize;
            }
            throw new ScContainerException("安装包中找不到 PAYLOAD 区段");
        }

        private static void ReadEntries(Stream s, string targetDir, Result result, PayloadProgress progress, string overwrite, string[] includes, string[] excludes)
        {
            byte[] sizeBuf = new byte[4];
            int got = ReadSome(s, sizeBuf, 0, 4);
            if (got == 0) return;
            if (got == 1 && sizeBuf[0] == 0x50) return; // PackageBuilder 的空载荷哨兵
            if (got < 4) throw new ScContainerException("载荷目录项截断");

            while (got == 4)
            {
                int nameLen = I32(sizeBuf, 0);
                if (nameLen <= 0 || nameLen > 4096) throw new ScContainerException("非法载荷文件名长度：" + nameLen);
                byte[] nameBytes = new byte[nameLen];
                if (ReadSome(s, nameBytes, 0, nameLen) != nameLen) throw new ScContainerException("载荷文件名截断");
                string rel = Encoding.UTF8.GetString(nameBytes)
                    .Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
                if (string.IsNullOrEmpty(rel) || Path.IsPathRooted(rel) ||
                    rel.IndexOf("..", StringComparison.Ordinal) >= 0)
                    throw new ScContainerException("载荷包含非法路径：" + rel);

                byte[] lenBuf = new byte[8];
                if (ReadSome(s, lenBuf, 0, 8) != 8) throw new ScContainerException("载荷文件长度截断");
                long dataLen = I64(lenBuf, 0);
                if (dataLen < 0) throw new ScContainerException("载荷文件长度非法：" + rel);

                string full = Path.Combine(targetDir, rel);
                string dir = Path.GetDirectoryName(full);
                // v1.3.4/v2.1：include/exclude 过滤只影响"是否落盘"，不影响流的读取/SHA 校验（下面始终读完 dataLen）。
                // exclude 优先：命中即不落盘（如主程序动作排除 docs\，把文档交给可选组件动作）。
                bool write = OverwritePolicy.ShouldWriteStream(overwrite, full)
                    && MatchesInclude(rel, includes) && !MatchesExclude(rel, excludes);
                if (write && !string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                // v2.0：覆盖前备份原文件（ComponentModify 原地快照）；钩子为 null 时零开销。
                if (write && BeforeWrite != null) BeforeWrite(full);
                byte[] buf = new byte[64 * 1024];
                long left = dataLen;
                // Issue #43：跳过时仍必须从流中读完 dataLen 字节（保持解压游标与 SHA 校验一致），
                // 只是不落盘、不进回滚清单。
                using (FileStream outFile = write
                    ? new FileStream(full, FileMode.Create, FileAccess.Write, FileShare.None)
                    : null)
                {
                    while (left > 0)
                    {
                        int want = (int)Math.Min(left, buf.Length);
                        int n = s.Read(buf, 0, want);
                        if (n <= 0) throw new ScContainerException("载荷数据提前结束：" + rel);
                        if (write) outFile.Write(buf, 0, n);
                        left -= n;
                    }
                }
                if (write)
                {
                    result.FileCount++;
                    result.Created.Add(full);
                }
                if (progress != null) progress(((HashingStream)s).BytesRead, result.TotalBytes, rel);
                got = ReadSome(s, sizeBuf, 0, 4);
            }
            if (got != 0) throw new ScContainerException("载荷目录项长度非法");
        }

        /// <summary>解析分号分隔的 include 前缀；null/空/全空白 = null（释放全部）。统一成小写反斜杠前缀。</summary>
        private static string[] ParseIncludes(string include)
        {
            if (string.IsNullOrWhiteSpace(include)) return null;
            string[] parts = include.Split(';');
            List<string> list = new List<string>();
            foreach (string p in parts)
            {
                string t = p == null ? "" : p.Trim().Replace('/', '\\').TrimStart('\\');
                if (t.Length == 0) continue;
                list.Add(t.ToLowerInvariant());
            }
            return list.Count == 0 ? null : list.ToArray();
        }

        /// <summary>相对路径是否命中任一 include 前缀（大小写不敏感）；includes 为 null = 全部命中。</summary>
        private static bool MatchesInclude(string relativePath, string[] includes)
        {
            if (includes == null) return true;
            string rel = (relativePath ?? "").Replace('/', '\\').ToLowerInvariant();
            for (int i = 0; i < includes.Length; i++)
                if (rel.StartsWith(includes[i], StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>相对路径是否命中任一 exclude 前缀（大小写不敏感）；excludes 为 null/空 = 不排除任何条目。</summary>
        private static bool MatchesExclude(string relativePath, string[] excludes)
        {
            if (excludes == null || excludes.Length == 0) return false;
            string rel = (relativePath ?? "").Replace('/', '\\').ToLowerInvariant();
            for (int i = 0; i < excludes.Length; i++)
                if (rel.StartsWith(excludes[i], StringComparison.Ordinal)) return true;
            return false;
        }

        private static int ReadSome(Stream s, byte[] buf, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = s.Read(buf, offset + total, count - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }

        private static int I32(byte[] b, int p)
        {
            return (int)((uint)b[p] | ((uint)b[p + 1] << 8) | ((uint)b[p + 2] << 16) | ((uint)b[p + 3] << 24));
        }

        private static long I64(byte[] b, int p)
        {
            return (long)I32(b, p) | ((long)I32(b, p + 4) << 32);
        }

        /// <summary>按实际读取字节更新 SHA-256，并提供总进度读数（解压字节数）。</summary>
        private sealed class HashingStream : Stream
        {
            private readonly Stream _inner;
            private readonly HashAlgorithm _hash;
            private byte[] _final;
            public long BytesRead { get; private set; }

            public HashingStream(Stream inner)
            {
                _inner = inner;
                _hash = SHA256.Create();
            }

            public byte[] Finish()
            {
                if (_final == null)
                {
                    // net40 的 HashAlgorithm.TransformFinalBlock(空块) 返回长度为 0 的数组，
                    // 真正的摘要必须从 Hash 属性读取（这是流式校验最容易踩的坑）。
                    _hash.TransformFinalBlock(new byte[0], 0, 0);
                    _final = _hash.Hash;
                }
                return _final;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                int n = _inner.Read(buffer, offset, count);
                if (n > 0)
                {
                    _hash.TransformBlock(buffer, offset, n, buffer, offset);
                    BytesRead += n;
                }
                return n;
            }

            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position
            {
                get { return BytesRead; }
                set { throw new NotSupportedException(); }
            }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }

            protected override void Dispose(bool disposing)
            {
                if (disposing && _hash != null) _hash.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
