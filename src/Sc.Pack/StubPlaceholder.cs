using System;
using System.Text;

namespace SetupCraft.Pack
{
    /// <summary>
    /// 最小 PE32 stub 占位（512 字节，W10③ 的可替换基座）。
    /// 仅包含让第三方 Reader 定位 overlay 所必需的字段：MZ / e_lfanew / PE 签名 /
    /// 一个节（PointerToRawData=0x200, SizeOfRawData=0）。不含可执行代码。
    /// 未来 W10③ 的原生 stub 直接替换这 512 字节即可，overlay 格式完全不变。
    /// 这样产物从 V1 起就是正确形态：setup.exe = stub(PE) + overlay(SCPK 容器)。
    /// </summary>
    public static class StubPlaceholder
    {
        public const int Size = 512;

        public static byte[] Create()
        {
            byte[] pe = new byte[Size];

            // DOS 头
            pe[0] = (byte)'M';
            pe[1] = (byte)'Z';
            WriteI32(pe, 0x3C, 0x80); // e_lfanew

            // PE 签名 @0x80
            pe[0x80] = (byte)'P';
            pe[0x81] = (byte)'E';
            pe[0x82] = 0;
            pe[0x83] = 0;

            // COFF 头 @0x84（20 字节）
            WriteI16(pe, 0x84, 0x014C);  // Machine = I386
            WriteI16(pe, 0x86, 1);       // NumberOfSections
            WriteI16(pe, 0x94, 0xE0);    // SizeOfOptionalHeader = 224 (PE32)
            WriteI16(pe, 0x96, 0x0102);  // Characteristics = EXECUTABLE_IMAGE | 32BIT_MACHINE

            // Optional 头 PE32 @0x98
            WriteI16(pe, 0x98, 0x010B);  // Magic = PE32
            pe[0x9A] = 6; pe[0x9B] = 0;  // LinkerVersion

            // 节表 @0x178（40 字节）
            int sec = 0x178;
            Encoding.ASCII.GetBytes(".text\0\0\0").CopyTo(pe, sec);
            WriteI32(pe, sec + 8, 0);     // VirtualSize
            WriteI32(pe, sec + 12, 0x200);// VirtualAddress
            WriteI32(pe, sec + 16, 0);    // SizeOfRawData = 0
            WriteI32(pe, sec + 20, 0x200);// PointerToRawData = 512 → overlay 起点
            WriteI32(pe, sec + 36, 0x60000020); // Characteristics = CODE|EXECUTE|READ

            return pe;
        }

        private static void WriteI16(byte[] b, int o, int v)
        {
            b[o] = (byte)(v & 0xFF);
            b[o + 1] = (byte)((v >> 8) & 0xFF);
        }

        private static void WriteI32(byte[] b, int o, int v)
        {
            for (int i = 0; i < 4; i++) b[o + i] = (byte)(v >> (8 * i));
        }
    }
}
