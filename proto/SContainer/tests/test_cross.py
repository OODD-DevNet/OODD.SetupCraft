"""交叉对拍：Python 第三方实现 vs C# 托管侧实现。

这是 W10 门槛第 ① 条与第 ③ 条的自动化载体，也是 R51「C 与 C# 双实现
漂移」风险的拦截点。

同一个 setup.exe，两个**完全独立**的实现（Python 只按文档写、C# 只按
同一份规范写）读出的结构摘要必须**逐字节相同**。

用法：
    python tests/test_cross.py
"""

from __future__ import annotations

import json
import os
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, ROOT)

import sccontainer as sc  # noqa: E402
from stub_pe import build_minimal_pe  # noqa: E402

CSHARP_EXE = os.path.join(
    ROOT, "csharp", "ScContainer", "bin", "Release", "net40", "sc-inspect.exe"
)


def _build_sample(target: str) -> str:
    """造一个样例产物（用 Python 实现构建）。"""
    manifest = {"schemaVersion": 1, "product": {"name": "示例程序", "version": "1.2.3"}}
    pages = {"schemaVersion": 1, "pages": [{"id": "welcome", "elements": []}]}
    sections = {
        sc.SECTION_RUNTIME: b"MZ" + b"RUNTIME" * 500,
        sc.SECTION_MANIFEST: sc.canonical_json(manifest),
        sc.SECTION_PAGES: sc.canonical_json(pages),
        sc.SECTION_PAYLOAD: sc.build_blob_container(
            [sc.BlobEntry(path="bin/a.exe", data=b"PE\x00\x00" * 200)], sc.PAYLOAD_SCHEMA
        ),
        sc.SECTION_RESOURCES: sc.build_blob_container(
            [sc.BlobEntry(path="i.ico", data=b"ICO" * 100)], sc.RESOURCES_SCHEMA
        ),
    }
    blob = sc.build_container(build_minimal_pe(), sections)
    with open(target, "wb") as f:
        f.write(blob)
    return target


def _run_csharp_inspect(path: str) -> str:
    if not os.path.exists(CSHARP_EXE):
        raise RuntimeError(
            f"未找到托管侧可执行文件：{CSHARP_EXE}\n"
            "请先执行：dotnet build -c Release  (csharp/ScContainer)"
        )
    proc = subprocess.run(
        [CSHARP_EXE, path], capture_output=True, text=True, encoding="utf-8"
    )
    if proc.returncode != 0:
        raise RuntimeError(f"sc-inspect 失败：{proc.stderr}")
    return proc.stdout


def _python_inspect(path: str) -> str:
    container = sc.Container.open(path)
    info = sc.describe(container)
    # 与 C# 侧同构的 JSON 文本输出（同样的缩进、同样的键序）
    lines = ["{"]
    lines.append(f'  "overlayStart": {info["overlayStart"]},')
    lines.append(f'  "fileSize": {info["fileSize"]},')
    lines.append('  "bootstrap": {')
    lines.append('    "magic": "SCPK",')
    lines.append(f'    "formatVersion": {info["bootstrap"]["formatVersion"]},')
    lines.append(f'    "runtimeOffset": {info["bootstrap"]["runtimeOffset"]},')
    lines.append(f'    "runtimeSize": {info["bootstrap"]["runtimeSize"]},')
    lines.append(f'    "sectionCount": {info["bootstrap"]["sectionCount"]}')
    lines.append("  },")
    lines.append('  "sections": [')
    secs = info["sections"]
    for i, s in enumerate(secs):
        tail = "," if i < len(secs) - 1 else ""
        lines.append(
            f'    {{"name": "{s["name"]}", "offset": {s["offset"]}, '
            f'"storedSize": {s["storedSize"]}, "originalSize": {s["originalSize"]}, '
            f'"codec": "{s["codec"]}", "sha256": "{s["sha256"]}", '
            f'"verified": {"true" if s["verified"] else "false"}}}{tail}'
        )
    lines.append("  ]")
    lines.append("}")
    return "\n".join(lines) + "\n"


def test_cross_implementation_output_identical():
    """两个独立实现的输出必须逐字节相同。"""
    with tempfile.TemporaryDirectory() as tmp:
        path = _build_sample(os.path.join(tmp, "setup.exe"))
        py_out = _python_inspect(path)
        cs_out = _run_csharp_inspect(path)

        if py_out != cs_out:
            print("--- Python ---")
            print(py_out)
            print("--- C# ---")
            print(cs_out)
            raise AssertionError("两个实现的输出不一致！")

        # 同时验证两边都是合法 JSON 且内容等价
        py_json = json.loads(py_out)
        cs_json = json.loads(cs_out)
        assert py_json == cs_json


def test_cross_implementation_bootstrap_agrees():
    """bootstrap 窄契约：两边的 runtimeOffset / runtimeSize 必须一致。"""
    with tempfile.TemporaryDirectory() as tmp:
        path = _build_sample(os.path.join(tmp, "setup.exe"))
        cs = json.loads(_run_csharp_inspect(path))
        py = json.loads(_python_inspect(path))
        assert cs["bootstrap"] == py["bootstrap"]


def test_cross_implementation_detects_tamper():
    """篡改 1 字节后，两个实现都必须拒绝（不能有一个放行）。"""
    with tempfile.TemporaryDirectory() as tmp:
        path = _build_sample(os.path.join(tmp, "setup.exe"))
        with open(path, "rb") as f:
            blob = bytearray(f.read())
        container = sc.Container.parse(bytes(blob))
        entry = container.section(sc.SECTION_MANIFEST)
        blob[container.overlay_start + entry.offset] ^= 0xFF
        bad = os.path.join(tmp, "bad.exe")
        with open(bad, "wb") as f:
            f.write(bytes(blob))

        # Python 侧：必须抛错
        py_rejected = False
        try:
            c = sc.Container.open(bad)
            c.read_section(sc.SECTION_MANIFEST, verify=True)
        except sc.ContainerError:
            py_rejected = True
        assert py_rejected, "Python 实现未检出篡改！"

        # C# 侧：sc-inspect 对篡改文件仍会打印 verified=false（不崩）
        cs_out = json.loads(_run_csharp_inspect(bad))
        assert all(not s["verified"] for s in cs_out["sections"] if s["name"] == "MANIFEST"), \
            "C# 实现未检出篡改！"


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
