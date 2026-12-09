# 架构、入口与构建顺序

## 1. 一句话定位

SetupCraft 把「安装界面设计」和「安装动作编排」分离：页面只负责呈现与交互，动作清单负责真实安装效果。一个 `setupcraft.json` 可以同时驱动 Studio 可视化编辑和 `sc` 命令行。MCP 服务端当前支持不完整，暂不纳入标准使用流程。

## 2. 核心心智模型

### 显示 ≠ 安装

- `PAGES` 区段：页面尺寸、控件、样式、绑定、事件。只影响用户看到什么。
- `MANIFEST` 区段：features、actions、variables、hooks、组件勾选、条件、阶段。才影响真实安装。
- 用户在页面上的勾选和输入本质是写 `ScPageContext` 变量；`PrepareInstall` 再把变量、组件选择、`when` 条件编译成 Install Plan，最后由事务引擎执行。
- 页面按钮的 `variant`：`back/next/finish` 控制导航；`capability:<kind>` 只把动作放进 Pending 队列，真正执行在安装阶段，设计态零副作用。

### 三个时态与三个产物

| 时态 | 产物 | 内容 |
|---|---|---|
| 设计态 | `setupcraft.json` | 完整工程模型，可进 Studio 继续编辑 |
| 构建态 | `setup.exe` | bootstrap stub + 尾部 overlay 区段 |
| 运行态 | 安装结果、卸载入口、日志、Journal | `%APPDATA%\OODDStudio\SetupCraft\journals` 等 |

### 两条等价入口

1. Studio GUI：适合可视化设计页面、拖控件、配属性/事件/脚本、点构建。
2. `sc` CLI：适合脚本化、CI、批量出包；命令见 `06-cli-build-package.md`。

MCP 服务端当前支持不完整，文档与流程中暂不推荐；需要 AI 客户端集成时再单独评估，不要把它当成与 Studio/CLI 等价的入口。

## 3. 仓库结构

| 工程 | 职责 |
|---|---|
| `Sc.Core` | 与 UI 无关的模型、序列化、事件、计划条件、动作目录、退出码 |
| `Sc.Studio` | Studio GUI、工程序列化、出包服务 `StudioBuildService`、ProjectValidator、模板 |
| `Sc.Cli` | `sc.exe` 命令入口，内部复用 `Sc.Studio` 的 `StudioBuildService.Load` |
| `Sc.Pack` | 包容器读写、区段压缩/校验、覆盖策略 |
| `Sc.Install` | 安装计划编译、事务执行器、动作执行器、Journal |
| `Sc.Scripting` | MoonSharp Lua 引擎、Lua API 注册表、动作执行器、护栏 |
| `Sc.UI.Abstractions` / `Sc.UI.Wpf` | 主题抽象、WPF 控件与 `ScBuilder`（页面模型→WPF 控件） |
| `Sc.Launcher.Wpf` | 安装向导 `WizardWindow`、`SetupRuntime`、UI 事件派发、Lua UI 宿主 |
| `Sc.Bootstrap` | 安装包外壳 stub：释放 RUNTIME、拉起 Launcher |
| `Sc.Uninstaller` | 卸载向导与卸载态事件宿主 |

## 4. 首次构建顺序（最容易踩的坑）

1. 先构建 `Sc.Bootstrap`（默认 `net40`）和 `Sc.Launcher.Wpf`（默认 `net40`），Release/Debug 均可。
2. 再构建 `Sc.Cli` / `Sc.Studio`。
3. 用 `sc status` 检查 stub/runtime 是否就绪。
4. 缺依赖时只能得到 `setup.pkg` 占位包，不能安装。

Studio 与 CLI 的默认依赖定位口径：分发布局（与宿主同目录的 `SetupCraft.Bootstrap.exe` 与 `runtime\`）优先，其次开发布局 `Sc.Bootstrap/bin/Release|Debug/net40`、`Sc.Launcher.Wpf/bin/Release|Debug/net40`，并兼容测试宿主目录。旧版只查 Debug 单一路径，从 Release Studio 或 `_studio_package/cli` 启动会误降级为 pkg，现已修复。

## 4.5 出包三要素：stub / runtime / payload（职责不可混用）

这是最常被 AI 搞混、且出错症状极具误导性的一组概念：

| 要素 | 是什么 | 来自哪里 | 出错症状 |
|---|---|---|---|
| **stub** | bootstrap PE，作为 `setup.exe` 外壳，含品牌图标与释放逻辑 | `src/Sc.Bootstrap/bin/Release/net40/SetupCraft.Bootstrap.exe`（`--stub`） | 传成 Studio.exe → 报告「内置默认图标」、包体膨胀、安装时 `MainWindow..ctor` FileNotFoundException |
| **runtime** | 引导程序目录，含 `SetupCraft.exe` + 安装向导全部依赖 | `build/_studio_package/cli/runtime`（`--runtime`），由 `_sync_runtime.ps1` 从 Launcher Release 同步 | 缺失/版本不一致 → launcher JIT 失败、`0xE0434352` 崩溃 |
| **payload** | 真正安装到目标机的文件清单 | `setupcraft.json` 的 `payloadSources`（Studio Release / cli / docs / 卸载器 DLL） | 漏列 DLL → 安装成功但某功能 TypeLoadException |

记忆口诀：**stub 是壳、runtime 是引导、payload 是内容**。三者分属不同目录、不同参数、不同故障域。

一次完整可运行包 = 正确的 stub + 匹配的 runtime + 完整 payload + 6 区段 overlay（MANIFEST/PAGES/PAYLOAD/RUNTIME/THEME/I18N，含 SCRIPTS 时 7 段）。`sc inspect` 看区段、`sc verify` 验 SHA-256、`verify-release.ps1` 真机静默安装，三者缺一不可声称"包可用"。

## 5. 内置模板

`sc templates` 列出，`sc new <template> -o <project.json> [--name 产品名]` 创建：

- `minimal`
- `standard`
- `enterprise`
- `portable`
- `game`

`sc schema` 输出 standard 样例 JSON；`sc schema --json-schema` 输出 draft-07 JSON Schema。

## 6. 发布/同步约定

- 工作区不是 git 仓库；用 `docs/交接文档.md`、`docs/待办事项.md`、`build/*.ps1` 与文件时间戳判断状态。
- `build/_sync_studio.ps1` 把 Release Studio 产物与用户文档同步到出包暂存目录。
- 只改 Studio UI（不进包）时无需重出主安装包；改 `Sc.Launcher.Wpf` / `Sc.Uninstaller` / `Sc.Bootstrap` / 出包服务语义时必须重出包。
- 运行中的 Studio 会锁 DLL；先关闭 Studio 或 `taskkill /f /im SetupCraft.Studio.exe`（若存在）再全量重建。
