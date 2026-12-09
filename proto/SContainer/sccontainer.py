"""SetupCraft 单文件区段容器 —— 独立第三方参考实现。

本模块是 W10 门槛第 ① 条的载体：**仅依据 `docs/07-单文件安装包与区段容器设计.md`
的字节规范实现**，不引用 SetupCraft 源码的任何一部分。

它的价值在于：如果一个「只看文档」的第三方实现能正确解析本容器，
说明容器规范是自足的（§9 W10 第 ① 条）。

字节布局（overlay 起点 = PE 最后一个节的 raw 末尾，按 512 对齐）::

    overlay
    ├── 0x00  header (32B)
    │        magic "SCPK" | formatVersion | runtimeOffset | runtimeSize
    │        sectionCount | flags
    ├── 0x20  entries[sectionCount] (每条 80B 定长)
    │        name[16] | offset i64 | storedSize i64 | originalSize i64
    │        codec u32 | reserved u32 | sha256[32]
    └── 区段数据区（各区段首尾相接，偏移相对 overlay 起点）

所有偏移一律 int64——经典 NSIS 的 2 GB 上限正是 int32 溢出所致。

术语：
    offset       相对 overlay 起点的偏移（不是文件绝对偏移）
    storedSize   存储（压缩后）字节数
    originalSize 解压后字节数
    sha256       **解压后**内容的 SHA-256
"""

from __future__ import annotations

import hashlib
import json
import struct
import zlib
from dataclasses import dataclass, field
from typing import Dict, Iterable, List, Mapping, Optional, Sequence, Tuple

# --------------------------------------------------------------------------
# 常量
# --------------------------------------------------------------------------

OVERLAY_MAGIC = b"SCPK"
OVERLAY_HEADER_SIZE = 32
SECTION_ENTRY_SIZE = 80
BOOTSTRAP_SIZE = 24          # stub 只认的前 24 字节（窄契约）
OVERLAY_ALIGNMENT = 512      # overlay 起点对齐粒度

CODEC_RAW = 0
CODEC_DEFLATE = 1
CODEC_NAMES = {CODEC_RAW: "raw", CODEC_DEFLATE: "deflate"}

#: 必须以定长 64 字节名称区记录的区段名
SECTION_RUNTIME = "RUNTIME"
SECTION_MANIFEST = "MANIFEST"
SECTION_PAGES = "PAGES"
SECTION_PAYLOAD = "PAYLOAD"
SECTION_RESOURCES = "RESOURCES"

#: V1 固定的五个区段（顺序即区段表中的顺序）
SECTION_ORDER: Tuple[str, ...] = (
    SECTION_RUNTIME,
    SECTION_MANIFEST,
    SECTION_PAGES,
    SECTION_PAYLOAD,
    SECTION_RESOURCES,
)

#: 载荷/资源区段内部使用的容器格式标识
PAYLOAD_SCHEMA = "sc.payload/1"
RESOURCES_SCHEMA = "sc.resources/1"

#: JSON 索引区段的头部：8 字节 dataAreaOffset
BLOB_CONTAINER_HEADER_SIZE = 8


class ContainerError(Exception):
    """容器格式错误（结构损坏、越界、哈希不符等）。"""


# --------------------------------------------------------------------------
# 编解码原语
# --------------------------------------------------------------------------

def canonical_json(obj: object) -> bytes:
    """确定性 JSON 序列化：键排序、无多余空白、UTF-8 原样输出。

    确定性是可复现构建（FR-C05 / NFR-08）的前提：同样的输入必须产出
    逐字节相同的结果。
    """
    return json.dumps(
        obj, ensure_ascii=False, sort_keys=True, separators=(",", ":")
    ).encode("utf-8")


def deflate_compress(data: bytes, level: int = 9) -> bytes:
    """deflate 压缩。

    **必须用裸 DEFLATE（wbits=-15），不能用 zlib 包装（wbits=15）**——
    .NET Framework 的 `DeflateStream` 输出的是 RFC 1951 裸流，两端必须一致，
    否则托管侧解不开。
    """
    compressor = zlib.compressobj(level, zlib.DEFLATED, -15)
    return compressor.compress(data) + compressor.flush()


def deflate_decompress(data: bytes, original_size: Optional[int] = None) -> bytes:
    """裸 DEFLATE 解压。

    压缩数据损坏时 zlib 会抛 ``zlib.error``；这里统一包装成
    ``ContainerError``，让调用方（以及 CLI）只面对一种异常类型。
    """
    try:
        decompressor = zlib.decompressobj(-15)
        out = decompressor.decompress(data)
        out += decompressor.flush()
    except zlib.error as e:
        raise ContainerError(f"deflate 解压失败（区段数据损坏）：{e}") from e
    if original_size is not None and len(out) != original_size:
        raise ContainerError(
            f"解压后长度不符：期望 {original_size}，实际 {len(out)}"
        )
    return out


def compress(data: bytes, codec: int, level: int = 9) -> bytes:
    if codec == CODEC_RAW:
        return data
    if codec == CODEC_DEFLATE:
        return deflate_compress(data, level)
    raise ContainerError(f"未知 codec：{codec}")


def decompress(data: bytes, codec: int, original_size: Optional[int] = None) -> bytes:
    if codec == CODEC_RAW:
        out = data
    elif codec == CODEC_DEFLATE:
        out = deflate_decompress(data, original_size)
    else:
        raise ContainerError(f"未知 codec：{codec}")
    if original_size is not None and len(out) != original_size:
        raise ContainerError(
            f"解压后长度不符：期望 {original_size}，实际 {len(out)}"
        )
    return out


def sha256(data: bytes) -> bytes:
    """原始 32 字节 SHA-256 摘要（与区段表里的 32 字节字段一一对应）。"""
    return hashlib.sha256(data).digest()


def sha256_hex(data: bytes) -> str:
    """十六进制形式的 SHA-256（用于 JSON / 人类可读输出）。"""
    return hashlib.sha256(data).hexdigest()


# --------------------------------------------------------------------------
# PE 解析：定位 overlay 起点
# --------------------------------------------------------------------------

def find_overlay_start(data: bytes) -> int:
    """算出 overlay 起点。

    规则：overlay 起点 = 所有节中 `PointerToRawData + SizeOfRawData` 的最大值，
    再向上对齐到 512 字节。Windows 加载器完全不关心这段字节（不映射、不重定位），
    所以往那里放数据是安全的。
    """
    if len(data) < 0x40 or data[:2] != b"MZ":
        raise ContainerError("不是有效的 PE 文件（缺少 MZ 头）")
    e_lfanew = struct.unpack_from("<I", data, 0x3C)[0]
    if data[e_lfanew : e_lfanew + 4] != b"PE\x00\x00":
        raise ContainerError("不是有效的 PE 文件（缺少 PE 签名）")

    coff = e_lfanew + 4
    (
        _machine,
        section_count,
        _timestamp,
        _sym_ptr,
        _sym_count,
        optional_header_size,
        _characteristics,
    ) = struct.unpack_from("<HHIIIHH", data, coff)

    section_table = coff + 20 + optional_header_size
    max_raw_end = 0
    for i in range(section_count):
        off = section_table + i * 40
        _vsize, _vaddr, raw_size, raw_ptr = struct.unpack_from("<IIII", data, off + 8)
        max_raw_end = max(max_raw_end, raw_ptr + raw_size)

    if max_raw_end == 0:
        raise ContainerError("PE 中没有可用的节，无法定位 overlay")
    return align_up(max_raw_end, OVERLAY_ALIGNMENT)


def find_overlay_by_scan(data: bytes) -> int:
    """兜底路径：以 512 字节为步长扫描 magic（NSIS 的做法）。

    PE 解析是 O(1) 且精确；扫描法更抗 PE 变形。两条都留。
    """
    for offset in range(0, len(data) - OVERLAY_HEADER_SIZE, OVERLAY_ALIGNMENT):
        if data[offset : offset + 4] == OVERLAY_MAGIC:
            return offset
    raise ContainerError("按 512 步长扫描未找到 overlay magic")


def read_pe_security_directory(data: bytes) -> Optional[Tuple[int, int]]:
    """读 PE 数据目录的「证书表」项（索引 4）。

    返回 ``(文件偏移, 长度)``；无证书时返回 ``None``。

    **为什么必须知道它**：Authenticode 的签名在**文件末尾**追加证书表。
    我们的 overlay 位于「节末尾」与「证书表」之间——它**被纳入签名哈希**
    （Authenticode 规范第 14–15 步：文件大小超过已哈希字节数时，多出的数据
    也要参与哈希）。这正是「**先组装、后签名**」成立的原因，也是
    「签名后再追加区段」会让签名立即失效的原因。
    """
    if len(data) < 0x40 or data[:2] != b"MZ":
        return None
    e_lfanew = struct.unpack_from("<I", data, 0x3C)[0]
    if data[e_lfanew : e_lfanew + 4] != b"PE\x00\x00":
        return None
    coff = e_lfanew + 4
    optional_header_size = struct.unpack_from("<H", data, coff + 16)[0]
    opt = coff + 20
    magic = struct.unpack_from("<H", data, opt)[0]
    if magic == 0x10B:      # PE32
        dd_offset = opt + 96
    elif magic == 0x20B:    # PE32+
        dd_offset = opt + 112
    else:
        return None
    # 16 个数据目录，每项 8 字节（VA + Size）；索引 4 = 证书表。
    # 注意：证书表的「VA」字段实际存的是**文件偏移**，不是 RVA。
    cert_offset, cert_size = struct.unpack_from("<II", data, dd_offset + 4 * 8)
    if cert_offset == 0 or cert_size == 0:
        return None
    return cert_offset, cert_size


def align_up(value: int, alignment: int) -> int:
    return (value + alignment - 1) // alignment * alignment


# --------------------------------------------------------------------------
# 区段表
# --------------------------------------------------------------------------

@dataclass
class SectionEntry:
    """区段表条目（磁盘上固定 80 字节）。"""

    name: str
    offset: int
    stored_size: int
    original_size: int
    codec: int
    digest: bytes  # 32 字节 sha256

    def pack(self) -> bytes:
        raw_name = self.name.encode("utf-8")
        if len(raw_name) > 16:
            raise ContainerError(f"区段名过长（>16 字节）：{self.name}")
        return struct.pack(
            "<16sqqqII32s",
            raw_name.ljust(16, b"\x00"),
            self.offset,
            self.stored_size,
            self.original_size,
            self.codec,
            0,
            self.digest,
        )

    @classmethod
    def unpack(cls, raw: bytes) -> "SectionEntry":
        (
            raw_name,
            offset,
            stored_size,
            original_size,
            codec,
            _reserved,
            digest,
        ) = struct.unpack("<16sqqqII32s", raw)
        name = raw_name.split(b"\x00", 1)[0].decode("utf-8")
        return cls(name, offset, stored_size, original_size, codec, digest)


def pack_section_directory(
    entries: Sequence[SectionEntry], runtime_offset: int, runtime_size: int
) -> bytes:
    """打包 32 字节头 + N 条 80 字节条目。

    前 24 字节即 bootstrap 窄契约：
        magic[4] | formatVersion u32 | runtimeOffset i64 | runtimeSize i64
    """
    header = struct.pack(
        "<4sIqqII",
        OVERLAY_MAGIC,
        1,
        runtime_offset,
        runtime_size,
        len(entries),
        0,
    )
    return header + b"".join(e.pack() for e in entries)


def unpack_section_directory(data: bytes) -> Tuple[dict, List[SectionEntry]]:
    """解析区段表，返回 (bootstrap 头, 条目列表)。"""
    if len(data) < OVERLAY_HEADER_SIZE:
        raise ContainerError("数据不足以容纳区段表头")
    (
        magic,
        format_version,
        runtime_offset,
        runtime_size,
        section_count,
        flags,
    ) = struct.unpack("<4sIqqII", data[:OVERLAY_HEADER_SIZE])

    if magic != OVERLAY_MAGIC:
        raise ContainerError(f"overlay magic 不匹配：{magic!r}")
    if format_version != 1:
        raise ContainerError(f"不支持的区段表版本：{format_version}")

    entries: List[SectionEntry] = []
    cursor = OVERLAY_HEADER_SIZE
    for i in range(section_count):
        chunk = data[cursor : cursor + SECTION_ENTRY_SIZE]
        if len(chunk) < SECTION_ENTRY_SIZE:
            raise ContainerError(f"区段条目 #{i} 被截断")
        entries.append(SectionEntry.unpack(chunk))
        cursor += SECTION_ENTRY_SIZE

    bootstrap = {
        "magic": magic,
        "formatVersion": format_version,
        "runtimeOffset": runtime_offset,
        "runtimeSize": runtime_size,
        "sectionCount": section_count,
        "flags": flags,
    }
    return bootstrap, entries


# --------------------------------------------------------------------------
# 容器
# --------------------------------------------------------------------------

@dataclass
class Container:
    """已解析的 setup.exe 容器。"""

    overlay_start: int
    bootstrap: dict
    entries: List[SectionEntry]
    _raw: bytes = field(repr=False, default=b"")

    # ---- 读取 ----

    def section(self, name: str) -> SectionEntry:
        for e in self.entries:
            if e.name == name:
                return e
        raise ContainerError(f"容器中没有区段 {name}")

    def has_section(self, name: str) -> bool:
        return any(e.name == name for e in self.entries)

    def read_section_raw(self, name: str) -> bytes:
        """读取区段的**存储态**字节（不解压）。"""
        e = self.section(name)
        start = self.overlay_start + e.offset
        end = start + e.stored_size
        if end > len(self._raw):
            raise ContainerError(f"区段 {name} 越界：{start}+{e.stored_size} > {len(self._raw)}")
        return self._raw[start:end]

    def read_section(self, name: str, verify: bool = True) -> bytes:
        """读取并解压区段；``verify=True`` 时校验 SHA-256。"""
        e = self.section(name)
        data = decompress(self.read_section_raw(name), e.codec, e.original_size)
        if verify:
            actual = sha256(data)
            if actual != e.digest:
                raise ContainerError(
                    f"区段 {name} 哈希不匹配：期望 {e.digest.hex()}，"
                    f"实际 {actual.hex()}（产物损坏）"
                )
        return data

    def read_json_section(self, name: str, verify: bool = True) -> object:
        return json.loads(self.read_section(name, verify=verify).decode("utf-8"))

    def section_names(self) -> List[str]:
        return [e.name for e in self.entries]

    # ---- 解析 ----

    @classmethod
    def parse(cls, data: bytes) -> "Container":
        """从完整 setup.exe 字节解析容器。"""
        overlay_start = find_overlay_start(data)
        if data[overlay_start : overlay_start + 4] != OVERLAY_MAGIC:
            # PE 解析算出的位置不对，退回扫描
            overlay_start = find_overlay_by_scan(data)
        bootstrap, entries = unpack_section_directory(data[overlay_start:])
        container = cls(overlay_start, bootstrap, entries, data)
        container._validate_structure()
        return container

    @classmethod
    def open(cls, path: str) -> "Container":
        with open(path, "rb") as f:
            return cls.parse(f.read())

    def _validate_structure(self) -> None:
        """结构校验：偏移越界、区段重叠、名称重复。

        这一层挡住「畸形区段表导致解析越界」的攻击面（风险 R57）。
        """
        seen = set()
        spans: List[Tuple[str, int, int]] = []
        for e in self.entries:
            if e.name in seen:
                raise ContainerError(f"区段名重复：{e.name}")
            seen.add(e.name)
            if e.offset < 0 or e.stored_size < 0 or e.original_size < 0:
                raise ContainerError(f"区段 {e.name} 出现负值")
            if e.offset + e.stored_size > len(self._raw) - self.overlay_start:
                raise ContainerError(f"区段 {e.name} 数据越界")
            spans.append((e.name, e.offset, e.offset + e.stored_size))

        spans.sort(key=lambda s: s[1])
        for (n1, _s1, e1), (n2, s2, _e2) in zip(spans, spans[1:]):
            if e1 > s2:
                raise ContainerError(f"区段 {n1} 与 {n2} 重叠")


# --------------------------------------------------------------------------
# 构建
# --------------------------------------------------------------------------

def build_overlay(
    sections: Mapping[str, bytes],
    codecs: Optional[Mapping[str, int]] = None,
    section_order: Optional[Sequence[str]] = None,
) -> bytes:
    """把若干区段组装成 overlay 字节。

    ``sections`` 的值为**原始（解压后）**内容；哈希也基于解压后内容计算。
    """
    codecs = codecs or {}
    order = list(section_order) if section_order else list(sections.keys())

    entries: List[SectionEntry] = []
    blobs: List[bytes] = []
    cursor = OVERLAY_HEADER_SIZE + SECTION_ENTRY_SIZE * len(order)

    for name in order:
        if name not in sections:
            raise ContainerError(f"缺少区段 {name}")
        payload = sections[name]
        codec = codecs.get(name, CODEC_DEFLATE)
        stored = compress(payload, codec)
        entries.append(
            SectionEntry(
                name=name,
                offset=cursor,
                stored_size=len(stored),
                original_size=len(payload),
                codec=codec,
                digest=sha256(payload),
            )
        )
        blobs.append(stored)
        cursor += len(stored)

    runtime = next((e for e in entries if e.name == SECTION_RUNTIME), None)
    if runtime is None:
        raise ContainerError("缺少 RUNTIME 区段（stub 需要它定位托管运行时）")

    directory = pack_section_directory(entries, runtime.offset, runtime.stored_size)
    return directory + b"".join(blobs)


def build_container(stub: bytes, sections: Mapping[str, bytes], **kwargs) -> bytes:
    """组装完整产物：``stub`` + overlay。"""
    overlay = build_overlay(sections, **kwargs)
    padding = b"\x00" * (align_up(len(stub), OVERLAY_ALIGNMENT) - len(stub))
    return stub + padding + overlay


# --------------------------------------------------------------------------
# 载荷 / 资源区段内部的「JSON 索引 + 二进制数据区」
# --------------------------------------------------------------------------

@dataclass
class BlobEntry:
    """一个被收录的文件（载荷条目或资源条目）。"""

    path: str
    data: bytes
    codec: int = CODEC_DEFLATE
    flags: int = 0
    file_time_utc: int = 0

    def to_json(self, data_offset: int, stored: bytes) -> dict:
        return {
            "path": self.path,
            "flags": self.flags,
            "codec": self.codec,
            "dataOffset": data_offset,
            "storedSize": len(stored),
            "originalSize": len(self.data),
            "fileTimeUtc": self.file_time_utc,
            "sha256": hashlib.sha256(self.data).hexdigest(),
        }


def build_blob_container(
    entries: Sequence[BlobEntry], schema: str
) -> bytes:
    """构建「JSON 索引 + 二进制数据区」区段。

    布局::

        0x00  dataAreaOffset i64
        0x08  UTF-8 JSON 索引（确定性序列化）
        ...    二进制数据区（各条目首尾相接）

    索引本身是 JSON，所以**所有可读元数据都是 JSON**，只有真正的文件内容
    是裸字节。
    """
    index_entries: List[dict] = []
    blobs: List[bytes] = []
    cursor = 0
    for e in entries:
        stored = compress(e.data, e.codec)
        index_entries.append(e.to_json(cursor, stored))
        blobs.append(stored)
        cursor += len(stored)

    index = canonical_json({"schema": schema, "entries": index_entries})
    data_area_offset = BLOB_CONTAINER_HEADER_SIZE + len(index)
    return (
        struct.pack("<q", data_area_offset)
        + index
        + b"".join(blobs)
    )


def read_blob_container(data: bytes, verify: bool = True) -> List[dict]:
    """解析「JSON 索引 + 数据区」，返回条目列表。"""
    if len(data) < BLOB_CONTAINER_HEADER_SIZE:
        raise ContainerError("数据不足以容纳 blob 容器头")
    (data_area_offset,) = struct.unpack("<q", data[:BLOB_CONTAINER_HEADER_SIZE])
    index = json.loads(data[BLOB_CONTAINER_HEADER_SIZE:data_area_offset].decode("utf-8"))
    if "entries" not in index:
        raise ContainerError("blob 容器索引缺少 entries")

    out: List[dict] = []
    for entry in index["entries"]:
        entry = dict(entry)
        start = data_area_offset + entry["dataOffset"]
        end = start + entry["storedSize"]
        if end > len(data):
            raise ContainerError(f"blob 条目越界：{entry.get('path')}")
        raw = data[start:end]
        content = decompress(raw, entry["codec"], entry["originalSize"])
        if verify:
            actual = hashlib.sha256(content).hexdigest()
            if actual != entry["sha256"]:
                raise ContainerError(
                    f"blob 条目 {entry.get('path')} 哈希不匹配（产物损坏）"
                )
        entry["_content"] = content
        out.append(entry)
    return out


# --------------------------------------------------------------------------
# 便捷读取
# --------------------------------------------------------------------------

def read_manifest(container: Container, verify: bool = True) -> dict:
    """读取 MANIFEST 区段（工程清单，JSON）。"""
    return container.read_json_section(SECTION_MANIFEST, verify=verify)


def read_pages(container: Container, verify: bool = True) -> dict:
    """读取 PAGES 区段（页面模型，JSON）。"""
    return container.read_json_section(SECTION_PAGES, verify=verify)


def read_payload(container: Container, verify: bool = True) -> List[dict]:
    """读取 PAYLOAD 区段（程序文件区）。"""
    return read_blob_container(
        container.read_section(SECTION_PAYLOAD, verify=verify), verify=verify
    )


def read_resources(container: Container, verify: bool = True) -> List[dict]:
    """读取 RESOURCES 区段。"""
    return read_blob_container(
        container.read_section(SECTION_RESOURCES, verify=verify), verify=verify
    )


def describe(container: Container) -> dict:
    """生成一份人类可读的摘要（`sc inspect` 的输出底稿）。"""
    out = {
        "overlayStart": container.overlay_start,
        "fileSize": len(container._raw),
        "bootstrap": {
            "magic": container.bootstrap["magic"].decode("ascii"),
            "formatVersion": container.bootstrap["formatVersion"],
            "runtimeOffset": container.bootstrap["runtimeOffset"],
            "runtimeSize": container.bootstrap["runtimeSize"],
            "sectionCount": container.bootstrap["sectionCount"],
        },
        "sections": [],
    }
    for e in container.entries:
        info = {
            "name": e.name,
            "offset": e.offset,
            "storedSize": e.stored_size,
            "originalSize": e.original_size,
            "codec": CODEC_NAMES.get(e.codec, str(e.codec)),
            "sha256": e.digest.hex(),
        }
        try:
            raw = container.read_section_raw(e.name)
            info["verified"] = sha256(decompress(raw, e.codec, e.original_size)) == e.digest
        except ContainerError:
            info["verified"] = False
        out["sections"].append(info)
    return out
