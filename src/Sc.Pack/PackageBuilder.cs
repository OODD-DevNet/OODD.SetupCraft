using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SetupCraft.Pack
{
    /// <summary>
    /// 出包器：把工程各区段组装成单文件容器（W10 ② sc build 的托管核心）。
    /// MANIFEST/PAGES/THEME 为 UTF-8 JSON 文本区段（Deflate）；
    /// PAYLOAD 为目录打包（4B 名长 + UTF8 名 + 8B 内容长 + 内容，Deflate）；
    /// RUNTIME 为 stub 占位（V1 空字节，未来由原生 stub 二进制替换）。
    /// 全部经 ScContainerWriter 按确定性格式写出，同输入逐字节一致。
    /// </summary>
    public sealed class PackageBuilder
    {
        public PackageBuilder()
        {
            IncludeStub = true; // 默认输出 stub+overlay 的完整 setup.exe 形态
        }

        public sealed class Input
        {
            public string ManifestJson { get; set; }
            public string PagesJson { get; set; }
            public string ThemeJson { get; set; }
            /// <summary>可选：{"en":{"原文":"译文"}} 整句翻译表；为空时不写 I18N 区段。</summary>
            public string I18nJson { get; set; }
            /// <summary>可选：Lua 脚本源码 {"scripts":[{"name","source"}]}；为空时不写 SCRIPTS 区段。</summary>
            public string ScriptsJson { get; set; }
            public string PayloadDir { get; set; }
            /// <summary>可选：真实 bootstrap.exe 路径。为空时用 512B PE 占位 stub。</summary>
            public string StubPath { get; set; }
            /// <summary>可选：要作为 RUNTIME 区段打包的安装程序目录（含 SetupCraft.exe + 依赖）。</summary>
            public string RuntimeDir { get; set; }
        }

        /// <summary>是否输出 stub+overlay 的完整 setup.exe 形态（默认 true）。</summary>
        public bool IncludeStub { get; set; }

        public byte[] Build(Input input)
        {
            if (input == null) throw new ArgumentNullException("input");

            List<ScSectionInput> sections = new List<ScSectionInput>();
            sections.Add(new ScSectionInput(ScContainerFormat.SecManifest,
                Encoding.UTF8.GetBytes(input.ManifestJson ?? "{}"), true));
            sections.Add(new ScSectionInput(ScContainerFormat.SecPages,
                Encoding.UTF8.GetBytes(input.PagesJson ?? "{}"), true));
            sections.Add(new ScSectionInput(ScContainerFormat.SecTheme,
                Encoding.UTF8.GetBytes(input.ThemeJson ?? "{}"), true));
            if (!string.IsNullOrEmpty(input.I18nJson))
                sections.Add(new ScSectionInput(ScContainerFormat.SecI18n,
                    Encoding.UTF8.GetBytes(input.I18nJson), true));
            if (!string.IsNullOrEmpty(input.ScriptsJson))
                sections.Add(new ScSectionInput(ScContainerFormat.SecScripts,
                    Encoding.UTF8.GetBytes(input.ScriptsJson), true));
            sections.Add(new ScSectionInput(ScContainerFormat.SecPayload,
                PackDirectory(input.PayloadDir), true));
            // RUNTIME：真正的安装程序（SetupCraft.exe + 依赖）打包；空时写 1 字节标记保证 offset 严格递增
            byte[] runtime = string.IsNullOrEmpty(input.RuntimeDir)
                ? new byte[] { 0x53 } // 'S' = stub marker
                : PackDirectory(input.RuntimeDir);
            sections.Add(new ScSectionInput(ScContainerFormat.SecRuntime, runtime, true));

            byte[] overlay = new ScContainerWriter().Build(sections);
            if (!IncludeStub) return overlay;

            // 完整形态：stub(PE) + overlay(SCPK 容器)
            // stub 优先用真实 bootstrap.exe；未指定时用 512B PE 占位。
            byte[] stub = string.IsNullOrEmpty(input.StubPath)
                ? StubPlaceholder.Create()
                : File.ReadAllBytes(input.StubPath);
            int stubOverlay = FindOverlayStart(stub); // 按 PE 节表精确定位 stub 的 overlay 起点
            byte[] exe = new byte[stubOverlay + overlay.Length];
            Buffer.BlockCopy(stub, 0, exe, 0, Math.Min(stub.Length, stubOverlay));
            Buffer.BlockCopy(overlay, 0, exe, stubOverlay, overlay.Length);
            return exe;
        }

        /// <summary>
        /// 按 PE 节表计算 stub 的 overlay 起点（与 Bootstrap / proto 一致）：
        /// max(节 PointerToRawData + SizeOfRawData) 向上对齐 512。
        /// 非 PE 或异常时回退到 StubPlaceholder.Size。
        /// </summary>
        private static int FindOverlayStart(byte[] stub)
        {
            try
            {
                if (stub.Length < 0x40 || stub[0] != 'M' || stub[1] != 'Z') return StubPlaceholder.Size;
                int pe = BitConverter.ToInt32(stub, 0x3C);
                if (pe < 0 || pe + 24 > stub.Length) return StubPlaceholder.Size;
                if (stub[pe] != 'P' || stub[pe + 1] != 'E') return StubPlaceholder.Size;
                int coff = pe + 4;
                ushort sections = BitConverter.ToUInt16(stub, coff + 2);
                ushort opt = BitConverter.ToUInt16(stub, coff + 16);
                int table = coff + 20 + opt;
                long maxEnd = 0;
                for (int i = 0; i < sections; i++)
                {
                    int o = table + i * 40;
                    uint rs = BitConverter.ToUInt32(stub, o + 16);
                    uint rp = BitConverter.ToUInt32(stub, o + 20);
                    long end = rp + (long)rs;
                    if (end > maxEnd) maxEnd = end;
                }
                if (maxEnd == 0) return StubPlaceholder.Size;
                long aligned = ((maxEnd + 511) / 512) * 512;
                if (aligned > int.MaxValue) return StubPlaceholder.Size;
                return (int)aligned;
            }
            catch { return StubPlaceholder.Size; }
        }

        /// <summary>目录 → PAYLOAD 字节：每条 = 4B 名长 + UTF8 相对路径 + 8B 长度 + 内容。</summary>
        public static byte[] PackDirectory(string dir)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    List<string> files = new List<string>(Directory.GetFiles(dir, "*", SearchOption.AllDirectories));
                    files.Sort(StringComparer.Ordinal);
                    foreach (string file in files)
                    {
                        string rel = file.Substring(dir.Length).TrimStart(Path.DirectorySeparatorChar, '/');
                        byte[] relBytes = Encoding.UTF8.GetBytes(rel);
                        byte[] content = File.ReadAllBytes(file);
                        WriteU32(ms, (uint)relBytes.Length);
                        ms.Write(relBytes, 0, relBytes.Length);
                        WriteI64(ms, content.LongLength);
                        ms.Write(content, 0, content.Length);
                    }
                }
                // 空载荷写 1 字节标记，保证区段非零长度（第三方 Reader 的重叠校验需 offset 严格递增）
                if (ms.Length == 0) ms.WriteByte(0x50); // 'P' = empty payload
                return ms.ToArray();
            }
        }

        private static void WriteU32(Stream s, uint v)
        {
            for (int i = 0; i < 4; i++) s.WriteByte((byte)(v >> (8 * i)));
        }

        private static void WriteI64(Stream s, long v)
        {
            for (int i = 0; i < 8; i++) s.WriteByte((byte)(v >> (8 * i)));
        }
    }
}
