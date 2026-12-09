"""SetupCraft 容器格式 —— 全部测试的聚合 runner。

用法：
    python tests/run_all.py

覆盖：
    test_roundtrip.py   容器往返一致性（W10 ① 的一部分）
    test_cross.py       Python ↔ net40 C# 交叉对拍（W10 ① / ③，拦截 R51）
    test_interop.py     跨实现 deflate 互操作（net40 压缩选型，docs/07 §7.4）
"""

from __future__ import annotations

import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, ROOT)
sys.path.insert(0, HERE)

MODULES = ["test_roundtrip", "test_cross", "test_interop"]


def main() -> int:
    total = 0
    failed = 0
    for name in MODULES:
        print(f"\n=== {name} ===")
        mod = __import__(name)
        tests = [(n, f) for n, f in sorted(vars(mod).items())
                 if n.startswith("test_") and callable(f)]
        for tname, fn in tests:
            total += 1
            try:
                fn()
                print(f"  PASS  {tname}")
            except Exception as e:  # noqa: BLE001
                failed += 1
                print(f"  FAIL  {tname}: {e}")
    print(f"\n{'=' * 40}\n{total - failed}/{total} passed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
