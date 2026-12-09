# SContainer —— 单文件区段容器参考实现

这是 **W10 门槛第 ① 条 / ③ 条**的验证载体：证明 `docs/07-单文件安装包与区段容器设计.md`
的容器规范是**自足的**——一个只看文档的第三方实现能正确解析产物。

---

## 为什么有 Python 和 C# 两套实现

这不是重复劳动，是**刻意的交叉验证**：

| 实现 | 角色 | 依据 |
| --- | --- | --- |
| `sccontainer.py`（Python） | **第三方参考实现**。只读 `docs/07`，不引用 SetupCraft 源码任何一部分 | 验证「文档自足」 |
| `csharp/ScContainer/`（net40） | **托管侧实现**。未来 `Sc.Launcher` 的读取器原型 | 验证 net40 侧可行 |

两套实现**独立编写**（Python 读 Python，C# 读 C#，不共享代码），因此它们的一致性
才有意义。这就是风险 **R51**（区段表在 C 与 C# 两处解析导致偏移不一致）的自动化
拦截点。

> **实测收获**：交叉对拍第一次运行就抓到一个真 bug——C# 侧把 `sectionCount`
> 读成了 0（字段实际在偏移 `0x18`，误写成 18）。纯 Python 测试永远发现不了它。

---

## 快速开始

```bash
# 跑全部测试
python tests/run_all.py

# 只跑往返测试
python tests/test_roundtrip.py

# 构建托管侧工具（net40）
dotnet build -c Release csharp/ScContainer/

# 手工查看产物结构
csharp/ScContainer/bin/Release/net40/sc-inspect.exe inspect setup.exe
csharp/ScContainer/bin/Release/net40/sc-inspect.exe extract setup.exe MANIFEST out.json
```

---

## 文件清单

```
sccontainer.py            容器格式核心：PE 定位 / 区段表 / 载荷 / 资源
stub_pe.py                最小合法 PE 生成器（仅测试用，免依赖真实产物）
tests/
  test_roundtrip.py       往返一致性、篡改检出、结构校验、确定性构建
  test_cross.py           Python ↔ C# 交叉对拍
  test_interop.py         跨实现 deflate 互操作
  run_all.py              聚合 runner
csharp/ScContainer/
  ScContainer.cs          托管侧读取器（net40）
  InspectProgram.cs       sc-inspect（输出 JSON 结构摘要）
  ExtractProgram.cs       sc-extract（解出单个区段）
  Program.cs              子命令分派入口
```

---

## 规范审查结论（本次实现发现的 3 处 docs/07 缺陷）

独立实现的过程本身就是对规范的审查。发现三处**自相矛盾或与实现不符**的地方，
已在 `docs/07` v1.1 中修订：

### ① 区段条目长度：规范写「定长 64 字节」，但字段加起来是 80 字节

`docs/07` §2.2 的条目定义：

```
0x00  16   name           UTF-8，NUL 填充
0x10  8    offset         int64
0x18  8    storedSize     int64
0x20  8    originalSize   int64
0x28  4    codec          u32
0x2C  4    reserved       u32
0x30  32   sha256
```

`0x30 + 32 = 0x50 = **80** 字节`，但正文写「每条固定 64 字节」。
**已修订为 80 字节。**（这也说明「定长条目」这个设计选择是对的——
否则第三方实现会算出不同的偏移。）

### ② bootstrap 契约长度：正文说 16 字节，实际是 24 字节

`docs/07` §4.3 标题写「16 字节的 bootstrap 契约」，但列出的字段是
`magic(4) + version(4) + runtimeOffset(8) + runtimeSize(8)` = **24 字节**，
正文自己也括号注明了「共 24 字节」。**已统一为 24 字节。**

### ③ 区段表头与 bootstrap 头的关系未明确

原规范同时定义了「区段表头 16 字节」和「bootstrap 头 24 字节」，两者都从
overlay 起点开始，但没说清关系。**已合并为单一的 32 字节头**：

```
0x00  4   magic          "SCPK"
0x04  4   formatVersion  u32 = 1
0x08  8   runtimeOffset  i64   ← stub 只用到这 24 字节
0x10  8   runtimeSize    i64
0x18  4   sectionCount   u32
0x1C  4   flags          u32
0x20  ...  entries[]
```

**stub 只读前 24 字节**（窄契约不变），托管侧读完整 32 字节 + 条目。
两份规范合并成一份后，「stub 与托管侧对区段表的认知不一致」这个风险彻底消失。

---

## 若干必须记住的实现细节

| 细节 | 原因 |
| --- | --- |
| **压缩必须用裸 DEFLATE（`wbits=-15`）** | .NET 的 `DeflateStream` 输出 RFC 1951 裸流；Python `zlib.compress` 默认输出 RFC 1950 zlib 包装，**差一个 2 字节头**。`test_interop.py` 专门守护这一点 |
| **所有偏移 int64** | 经典 NSIS 的 2 GB 上限就是 int32 溢出导致的，NSISbi 专门 fork 修复 |
| **overlay 起点 = 各节 raw 末尾的最大值，向上对齐 512** | Windows 加载器完全不关心这段字节（不映射、不重定位） |
| **512 步长扫描作为兜底** | PE 解析是 O(1) 且精确；扫描法更抗 PE 变形。两条都留 |
| **JSON 序列化必须键排序** | 可复现构建（FR-C05 / NFR-08）的前提：同样的输入产出逐字节相同的结果 |
| **区段哈希是「解压后」内容的哈希** | 跨 codec 可比；`describe()` 里 `verified` 字段就是这么算的 |

---

## 当前状态

- [x] Python 第三方参考实现（可解析全部 5 个区段）
- [x] net40 托管侧实现 + `sc-inspect` / `sc-extract`
- [x] 往返一致性测试（18 项）
- [x] Python ↔ C# 交叉对拍（3 项）
- [x] 跨实现 deflate 互操作（2 项）
- [ ] 原生 stub（引导壳）—— 尚未实现；bootstrap 窄契约已按 24 字节定义并测试
- [ ] Authenticode 签名流水线 —— 尚未验证（需要真实证书）

**W10 现状**：第 ① 条（第三方可解析）**已通过**；第 ③ 条（stub 与托管侧解析结果
逐字节相同）的**托管侧已就位**，待原生 stub 完成后补齐最后一半；第 ② 条
（`sc inspect` 与 MANIFEST 一致）待 `sc build` 落地；第 ④ 条（篡改 1 字节验签失败）
需要真实签名证书，用 `signtool` 单独验证。
