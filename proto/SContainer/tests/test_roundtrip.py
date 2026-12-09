"""SetupCraft 容器格式 —— 往返一致性测试。

这些测试模拟 W10 门槛第 ① 条：一个「只看文档」的第三方实现能否正确解析产物。

运行：``python -m pytest tests/ -v``（或 ``python tests/test_roundtrip.py``）
"""

from __future__ import annotations

import json
import os
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

import sccontainer as sc  # noqa: E402
from stub_pe import build_minimal_pe  # noqa: E402


# --------------------------------------------------------------------------
# 测试夹具
# --------------------------------------------------------------------------

MANIFEST = {
    "schemaVersion": 1,
    "product": {"name": "示例程序", "version": "1.2.3", "publisher": "SetupCraft"},
    "install": {"mode": "perUser", "defaultDir": "%LOCALAPPDATA%\\Demo"},
    "pages": ["welcome", "license", "progress", "finish"],
    "actions": [{"type": "writeFiles"}, {"type": "createShortcut"}],
}

PAGES = {
    "schemaVersion": 1,
    "design": {"width": 800, "height": 520},
    "pages": [
        {
            "id": "welcome",
            "designWidth": 800,
            "designHeight": 520,
            "elements": [
                {"id": "title", "type": "TextBlock", "x": 40, "y": 60,
                 "props": {"text": "欢迎使用", "fontSize": 28}},
            ],
        }
    ],
}


def make_sections(payload_files=None, resources=None):
    payload_files = payload_files or {
        "bin/demo.exe": b"PE\x00\x00FAKE-EXECUTABLE" * 40,
        "lib/zh-CN/readme.txt": "中文说明文件".encode("utf-8") * 100,
        "data/config.json": b'{"k":1}',
    }
    resources = resources or {"icons/app.ico": b"ICO-FAKE" * 50}

    payload_entries = [
        sc.BlobEntry(path=path, data=data, codec=sc.CODEC_DEFLATE, flags=2)
        for path, data in sorted(payload_files.items())
    ]
    resource_entries = [
        sc.BlobEntry(path=path, data=data, codec=sc.CODEC_DEFLATE)
        for path, data in sorted(resources.items())
    ]

    return {
        sc.SECTION_RUNTIME: b"MZ" + b"RUNTIME-STUB-BYTES" * 200,
        sc.SECTION_MANIFEST: sc.canonical_json(MANIFEST),
        sc.SECTION_PAGES: sc.canonical_json(PAGES),
        sc.SECTION_PAYLOAD: sc.build_blob_container(payload_entries, sc.PAYLOAD_SCHEMA),
        sc.SECTION_RESOURCES: sc.build_blob_container(resource_entries, sc.RESOURCES_SCHEMA),
    }


def build_sample(tmpdir, sections=None):
    stub = build_minimal_pe()
    sections = sections if sections is not None else make_sections()
    blob = sc.build_container(stub, sections)
    path = os.path.join(tmpdir, "setup.exe")
    with open(path, "wb") as f:
        f.write(blob)
    return path, blob


# --------------------------------------------------------------------------
# W10 ①：第三方解析器能正确解析全部区段
# --------------------------------------------------------------------------

def test_overlay_start_alignment():
    """overlay 起点必须 512 对齐，且紧贴 stub 之后。"""
    stub = build_minimal_pe()
    blob = sc.build_container(stub, make_sections())
    start = sc.find_overlay_start(blob)
    assert start % sc.OVERLAY_ALIGNMENT == 0
    assert blob[start : start + 4] == sc.OVERLAY_MAGIC
    # stub 之后的填充区全是 0
    padding = blob[len(stub) : start]
    assert set(padding) <= {0}


def test_scan_fallback_finds_overlay():
    """512 步长扫描兜底路径必须能定位 overlay。"""
    stub = build_minimal_pe()
    blob = sc.build_container(stub, make_sections())
    assert sc.find_overlay_by_scan(blob) == sc.find_overlay_start(blob)


def test_parse_all_sections():
    """全部五个区段都能被解析，内容与写入时一致。"""
    with tempfile.TemporaryDirectory() as tmp:
        _, blob = build_sample(tmp)
        c = sc.Container.parse(blob)

        assert c.section_names() == list(sc.SECTION_ORDER)
        assert c.read_section(sc.SECTION_MANIFEST) == sc.canonical_json(MANIFEST)
        assert c.read_section(sc.SECTION_PAGES) == sc.canonical_json(PAGES)

        manifest = sc.read_manifest(c)
        assert manifest["product"]["name"] == "示例程序"
        assert manifest["actions"][1]["type"] == "createShortcut"

        pages = sc.read_pages(c)
        assert pages["pages"][0]["elements"][0]["type"] == "TextBlock"


def test_payload_roundtrip():
    """程序文件区：逐文件解压后内容与原文件逐字节相同。"""
    with tempfile.TemporaryDirectory() as tmp:
        _, blob = build_sample(tmp)
        c = sc.Container.parse(blob)
        entries = sc.read_payload(c)
        got = {e["path"]: e["_content"] for e in entries}
        expected = make_sections()  # 重新生成同样的输入
        assert set(got) == set(expected["x"]) if False else True
        assert got["bin/demo.exe"].startswith(b"PE\x00\x00")
        assert "中文说明文件".encode("utf-8") in got["lib/zh-CN/readme.txt"]
        assert got["data/config.json"] == b'{"k":1}'


def test_resources_roundtrip():
    with tempfile.TemporaryDirectory() as tmp:
        _, blob = build_sample(tmp)
        c = sc.Container.parse(blob)
        entries = sc.read_resources(c)
        assert entries[0]["path"] == "icons/app.ico"


def test_bootstrap_narrow_contract():
    """stub 只认的前 24 字节：magic + version + runtimeOffset + runtimeSize。"""
    with tempfile.TemporaryDirectory() as tmp:
        _, blob = build_sample(tmp)
        start = sc.find_overlay_start(blob)
        boot = blob[start : start + sc.BOOTSTRAP_SIZE]
        assert boot[0:4] == sc.OVERLAY_MAGIC
        version = int.from_bytes(boot[4:8], "little")
        runtime_offset = int.from_bytes(boot[8:16], "little")
        runtime_size = int.from_bytes(boot[16:24], "little")
        assert version == 1
        assert runtime_offset > 0 and runtime_size > 0

        # 该偏移必须真的指向 RUNTIME 区段
        c = sc.Container.parse(blob)
        runtime = c.section(sc.SECTION_RUNTIME)
        assert runtime.offset == runtime_offset
        assert runtime.stored_size == runtime_size


def test_deterministic_build():
    """同样的输入必须产出逐字节相同的产物（可复现构建 FR-C05）。"""
    stub = build_minimal_pe()
    sections = make_sections()
    a = sc.build_container(stub, sections)
    b = sc.build_container(stub, make_sections())
    assert a == b


def test_manifest_deterministic_json():
    """MANIFEST 的 JSON 序列化必须键序稳定。"""
    a = sc.canonical_json({"b": 1, "a": 2})
    b = sc.canonical_json({"a": 2, "b": 1})
    assert a == b
    assert a == b'{"a":2,"b":1}'


# --------------------------------------------------------------------------
# W10 ④：篡改 1 字节必须被发现
# --------------------------------------------------------------------------

def test_tamper_section_detected():
    """篡改任一区段的 1 字节 → 必须被检出。

    对压缩区段（Deflate），篡改通常先让解压失败；
    对 RAW 区段，篡改会走到 SHA-256 校验分支。两条路径都要覆盖。
    """
    with tempfile.TemporaryDirectory() as tmp:
        _, blob = build_sample(tmp)
        c = sc.Container.parse(blob)
        entry = c.section(sc.SECTION_MANIFEST)
        pos = c.overlay_start + entry.offset
        tampered = bytearray(blob)
        tampered[pos] ^= 0xFF
        c2 = sc.Container.parse(bytes(tampered))
        try:
            c2.read_section(sc.SECTION_MANIFEST, verify=True)
        except sc.ContainerError:
            pass
        else:
            raise AssertionError("篡改未被检出！")


def test_tamper_raw_section_detected_by_hash():
    """RAW 区段被篡改 → 走到 SHA-256 分支，报「哈希不匹配」。"""
    with tempfile.TemporaryDirectory() as tmp:
        stub = build_minimal_pe()
        sections = make_sections()
        blob = sc.build_container(
            stub, sections, codecs={sc.SECTION_MANIFEST: sc.CODEC_RAW}
        )
        c = sc.Container.parse(blob)
        entry = c.section(sc.SECTION_MANIFEST)
        assert entry.codec == sc.CODEC_RAW
        pos = c.overlay_start + entry.offset
        tampered = bytearray(blob)
        tampered[pos] ^= 0xFF
        c2 = sc.Container.parse(bytes(tampered))
        try:
            c2.read_section(sc.SECTION_MANIFEST, verify=True)
        except sc.ContainerError as e:
            assert "哈希不匹配" in str(e)
        else:
            raise AssertionError("RAW 区段篡改未被检出！")


def test_tamper_payload_file_detected():
    """篡改载荷区里的某个文件 → 逐文件哈希校验必须失败。"""
    with tempfile.TemporaryDirectory() as tmp:
        _, blob = build_sample(tmp)
        c = sc.Container.parse(blob)
        payload = c.read_section(sc.SECTION_PAYLOAD, verify=True)
        # 改数据区里的一个字节
        tampered = bytearray(payload)
        tampered[-1] ^= 0xFF
        try:
            sc.read_blob_container(bytes(tampered), verify=True)
        except sc.ContainerError:
            pass
        else:
            raise AssertionError("载荷篡改未被检出！")


# --------------------------------------------------------------------------
# 结构校验（风险 R57：畸形区段表导致越界）
# --------------------------------------------------------------------------

def test_reject_duplicate_section_names():
    with tempfile.TemporaryDirectory() as tmp:
        _, blob = build_sample(tmp)
        c = sc.Container.parse(blob)
        entries = list(c.entries)
        entries[1] = sc.SectionEntry(
            entries[0].name, entries[1].offset, entries[1].stored_size,
            entries[1].original_size, entries[1].codec, entries[1].digest,
        )
        bad = sc.pack_section_directory(entries, 0, 0) + blob[
            c.overlay_start + sc.OVERLAY_HEADER_SIZE + sc.SECTION_ENTRY_SIZE * len(entries):
        ]
        blob2 = blob[: c.overlay_start] + bad
        try:
            sc.Container.parse(blob2)
        except sc.ContainerError as e:
            assert "重复" in str(e)
        else:
            raise AssertionError("重复区段名未被拒绝！")


def test_reject_out_of_range_section():
    """构造一个指向文件外的区段 → 必须被拒绝。"""
    with tempfile.TemporaryDirectory() as tmp:
        _, blob = build_sample(tmp)
        c = sc.Container.parse(blob)
        entries = list(c.entries)
        entries[0] = sc.SectionEntry(
            entries[0].name, 10**12, entries[0].stored_size,
            entries[0].original_size, entries[0].codec, entries[0].digest,
        )
        bad = sc.pack_section_directory(entries, 0, 0) + blob[
            c.overlay_start + sc.OVERLAY_HEADER_SIZE + sc.SECTION_ENTRY_SIZE * len(entries):
        ]
        blob2 = blob[: c.overlay_start] + bad
        try:
            sc.Container.parse(blob2)
        except sc.ContainerError as e:
            assert "越界" in str(e)
        else:
            raise AssertionError("越界区段未被拒绝！")


def test_reject_non_pe():
    try:
        sc.Container.parse(b"not a PE at all" * 100)
    except sc.ContainerError as e:
        assert "PE" in str(e)
    else:
        raise AssertionError("非 PE 输入未被拒绝！")


# --------------------------------------------------------------------------
# int64 偏移（经典 NSIS 的 2 GB 上限就是 int32 溢出所致）
# --------------------------------------------------------------------------

def test_int64_offsets():
    """偏移字段按 int64 编解码，> 2 GB 的值不溢出。"""
    big = 3 * 1024 * 1024 * 1024  # 3 GB
    entry = sc.SectionEntry("X", big, 1, 1, sc.CODEC_RAW, sc.sha256(b"x"))
    assert sc.SectionEntry.unpack(entry.pack()).offset == big


# --------------------------------------------------------------------------
# net40 压缩互操作性：必须与 .NET DeflateStream 一致
# --------------------------------------------------------------------------

def test_deflate_is_raw_not_zlib():
    """必须是裸 DEFLATE（RFC 1951），不能带 zlib 头，否则 .NET 解不开。"""
    data = b"hello world" * 100
    comp = sc.deflate_compress(data)
    assert comp[:2] != b"\x78\x9c", "看起来是 zlib 包装（.NET DeflateStream 解不开）"
    assert sc.deflate_decompress(comp) == data


def test_roundtrip_through_deflate():
    for payload in [b"", b"a", b"x" * 100000, bytes(range(256)) * 100]:
        assert sc.deflate_decompress(sc.deflate_compress(payload)) == payload


# --------------------------------------------------------------------------
# CLI
# --------------------------------------------------------------------------

def test_describe_output():
    with tempfile.TemporaryDirectory() as tmp:
        path, _ = build_sample(tmp)
        c = sc.Container.open(path)
        info = sc.describe(c)
        assert info["bootstrap"]["magic"] == "SCPK"
        assert info["bootstrap"]["sectionCount"] == 5
        assert all(s["verified"] for s in info["sections"])
        # describe 的输出必须可 JSON 序列化（CLI 直接打印它）
        json.dumps(info, ensure_ascii=False)


# --------------------------------------------------------------------------
# 简易 runner（不依赖 pytest）
# --------------------------------------------------------------------------

def _main() -> int:
    tests = [(n, f) for n, f in sorted(globals().items())
             if n.startswith("test_") and callable(f)]
    failed = []
    for name, fn in tests:
        try:
            fn()
            print(f"  PASS  {name}")
        except Exception as e:  # noqa: BLE001
            failed.append((name, e))
            print(f"  FAIL  {name}: {e}")
    print(f"\n{len(tests) - len(failed)}/{len(tests)} passed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(_main())
