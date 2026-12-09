// sc-inspect —— 读取 setup.exe 并输出结构摘要（JSON）。
//
// 这是 C# 侧的 `sc inspect`。它的输出必须与 Python 第三方参考实现
// （W10 第 ① 条）的输出**逐字节相同**——这是 R51「C 与 C# 双实现漂移」
// 风险的自动化拦截点。
//
// 用法：sc-inspect.exe <setup.exe>

using System;
using System.Globalization;
using System.IO;
using System.Text;
using SetupCraft.Sc;

namespace SetupCraft.Tools
{
    public static class InspectProgram
    {
        public static int Main(string[] args)
        {
            if (args.Length < 1)
            {
                Console.Error.WriteLine("用法：sc-inspect <setup.exe>");
                return 2;
            }

            try
            {
                var container = Container.Open(args[0]);
                Console.Out.Write(Describe(container));
                return 0;
            }
            catch (ContainerException e)
            {
                Console.Error.WriteLine("容器错误：" + e.Message);
                return 1;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("错误：" + e.Message);
                return 1;
            }
        }

        public static string Describe(Container container)
        {
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"overlayStart\": ").Append(container.OverlayStart.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"fileSize\": ").Append(container.FileSize.ToString(CultureInfo.InvariantCulture)).Append(",\n");

            sb.Append("  \"bootstrap\": {\n");
            sb.Append("    \"magic\": \"SCPK\",\n");
            sb.Append("    \"formatVersion\": ").Append(container.Boot.FormatVersion.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("    \"runtimeOffset\": ").Append(container.Boot.RuntimeOffset.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("    \"runtimeSize\": ").Append(container.Boot.RuntimeSize.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("    \"sectionCount\": ").Append(container.Entries.Count.ToString(CultureInfo.InvariantCulture)).Append("\n");
            sb.Append("  },\n");

            sb.Append("  \"sections\": [\n");
            for (int i = 0; i < container.Entries.Count; i++)
            {
                var e = container.Entries[i];
                sb.Append("    {");
                sb.Append("\"name\": \"").Append(e.Name).Append("\", ");
                sb.Append("\"offset\": ").Append(e.Offset.ToString(CultureInfo.InvariantCulture)).Append(", ");
                sb.Append("\"storedSize\": ").Append(e.StoredSize.ToString(CultureInfo.InvariantCulture)).Append(", ");
                sb.Append("\"originalSize\": ").Append(e.OriginalSize.ToString(CultureInfo.InvariantCulture)).Append(", ");
                sb.Append("\"codec\": \"").Append(CodecName(e.Codec)).Append("\", ");
                sb.Append("\"sha256\": \"").Append(Container.ToHex(e.Sha256)).Append("\", ");
                sb.Append("\"verified\": ").Append(Verify(container, e) ? "true" : "false");
                sb.Append("}");
                if (i < container.Entries.Count - 1) sb.Append(",");
                sb.Append("\n");
            }
            sb.Append("  ]\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        private static string CodecName(uint codec)
        {
            switch (codec)
            {
                case Container.CodecRaw: return "raw";
                case Container.CodecDeflate: return "deflate";
                default: return codec.ToString(CultureInfo.InvariantCulture);
            }
        }

        private static bool Verify(Container container, SectionEntry e)
        {
            try
            {
                byte[] raw = container.ReadSectionRaw(e.Name);
                byte[] data = Container.Decompress(raw, e.Codec, e.OriginalSize);
                return Container.BytesEqual(Container.ComputeSha256(data), e.Sha256);
            }
            catch
            {
                return false;
            }
        }
    }
}
