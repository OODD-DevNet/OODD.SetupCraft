"""最小 PE stub 生成器（仅供测试用）。

真实产物里这一段是原生 C 写的引导壳（约几百 KB）。测试不需要那么重，
只需要一个**结构合法、能被 PE 解析器正确读出节表**的最小 PE，
用来验证「overlay 起点计算」这条逻辑。

这个文件的唯一目的是让往返测试不依赖外部二进制产物。
"""

from __future__ import annotations

import struct

FILE_ALIGNMENT = 0x200
SECTION_ALIGNMENT = 0x1000


def build_minimal_pe(section_data: bytes = b"\xc3", entry_point: int = 0x1000) -> bytes:
    """生成一个最小但结构合法的 PE32 可执行文件。

    结构：
        DOS 头 + DOS stub + PE 签名 + COFF 头 + 可选头 + 1 个节 + 节数据
    """
    # ---- DOS 头（64 字节）+ DOS stub ----
    dos_header = bytearray(64)
    dos_header[0:2] = b"MZ"
    struct.pack_into("<H", dos_header, 0x02, 0x90)   # e_cblp
    struct.pack_into("<H", dos_header, 0x04, 0x03)   # e_cp
    struct.pack_into("<H", dos_header, 0x08, 0x04)   # e_minalloc
    struct.pack_into("<H", dos_header, 0x0A, 0xFFFF) # e_maxalloc
    struct.pack_into("<H", dos_header, 0x10, 0xB8)   # e_sp
    struct.pack_into("<H", dos_header, 0x18, 0x40)   # e_lfarlc

    e_lfanew = 0x80
    struct.pack_into("<I", dos_header, 0x3C, e_lfanew)

    dos_stub = b"\x0e\x1f\xba\x0e\x00\xb4\x09\xcd\x21\xb8\x01L\xcd\x21This program cannot be run in DOS mode.\r\r\n$"
    dos_part = bytes(dos_header) + dos_stub
    assert len(dos_part) <= e_lfanew
    dos_part += b"\x00" * (e_lfanew - len(dos_part))

    # ---- COFF 头（20 字节）----
    number_of_sections = 1
    size_of_optional_header = 0xE0  # PE32 标准可选头大小
    coff = struct.pack(
        "<HHIIIHH",
        0x014C,               # Machine = i386
        number_of_sections,
        0x5F000000,           # TimeDateStamp（固定值，保证确定性）
        0,                    # PointerToSymbolTable
        0,                    # NumberOfSymbols
        size_of_optional_header,
        0x0102,               # Characteristics = EXECUTABLE_IMAGE | 32BIT_MACHINE
    )

    # ---- 可选头（PE32，224 字节）----
    size_of_headers = 0x400
    raw_size = (len(section_data) + FILE_ALIGNMENT - 1) // FILE_ALIGNMENT * FILE_ALIGNMENT
    size_of_image = SECTION_ALIGNMENT + (
        (len(section_data) + SECTION_ALIGNMENT - 1) // SECTION_ALIGNMENT * SECTION_ALIGNMENT
    )

    optional = bytearray(size_of_optional_header)
    struct.pack_into("<H", optional, 0x00, 0x010B)   # Magic = PE32
    optional[0x02] = 14                              # MajorLinkerVersion
    optional[0x03] = 0                               # MinorLinkerVersion
    struct.pack_into("<I", optional, 0x04, raw_size)  # SizeOfCode
    struct.pack_into("<I", optional, 0x10, entry_point)  # AddressOfEntryPoint
    struct.pack_into("<I", optional, 0x14, entry_point)  # BaseOfCode
    struct.pack_into("<I", optional, 0x18, 0x2000)      # BaseOfData
    struct.pack_into("<I", optional, 0x1C, 0x00400000)  # ImageBase
    struct.pack_into("<I", optional, 0x20, SECTION_ALIGNMENT)
    struct.pack_into("<I", optional, 0x24, FILE_ALIGNMENT)
    struct.pack_into("<H", optional, 0x28, 5)   # MajorOperatingSystemVersion
    struct.pack_into("<H", optional, 0x2C, 1)   # MajorSubsystemVersion
    struct.pack_into("<I", optional, 0x38, size_of_image)
    struct.pack_into("<I", optional, 0x3C, size_of_headers)
    struct.pack_into("<I", optional, 0x40, 0)    # CheckSum（运行时不需要）
    struct.pack_into("<H", optional, 0x44, 3)    # Subsystem = CONSOLE
    struct.pack_into("<I", optional, 0x5C, 16)   # NumberOfRvaAndSizes
    # 数据目录 16 项全部置 0（索引 4 = 证书表，保持空）

    # ---- 节表（40 字节 × 1）----
    section_header = struct.pack(
        "<8sIIIIIIHHI",
        b".text\x00\x00\x00",
        len(section_data),      # VirtualSize
        0x1000,                 # VirtualAddress
        raw_size,               # SizeOfRawData
        size_of_headers,        # PointerToRawData
        0, 0, 0, 0,             # relocations / linenumbers
        0x60000020,             # Characteristics = CODE | EXECUTE | READ
    )

    headers = dos_part + b"PE\x00\x00" + coff + bytes(optional) + section_header
    assert len(headers) <= size_of_headers
    headers += b"\x00" * (size_of_headers - len(headers))

    body = section_data + b"\x00" * (raw_size - len(section_data))
    return headers + body
