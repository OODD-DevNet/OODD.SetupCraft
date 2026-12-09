---
name: setupcraft-usage
description: Comprehensive usage guide for the OODD.SetupCraft repository in g:/OpenSoft/OODD.SetupCraft. This skill should be used when an AI needs to create, edit, validate, build, verify, sign, run, debug, or explain SetupCraft projects, setupcraft.json files, Studio panels, the sc CLI, Lua scripts/events/hooks, install/uninstall wizard behavior, and packaging pipelines. Triggers include questions about SetupCraft Studio UI, setupcraft.json fields, Lua UI APIs, component/page events, scriptRef, setup.pkg fallback, PAGES/MANIFEST/PARCEL sections, silent install exit codes, release/repack procedures, and SetupCraft test/validation commands.
---

# SetupCraft 使用精通

## Overview

SetupCraft 是一个 Windows 安装包构建与运行框架。工程文件 `setupcraft.json` 是唯一事实源；`sc` CLI 与 Studio GUI 两条入口共用同一套模型与出包链路。MCP 服务端目前支持不完整，暂不对用户推荐、也不作为标准入口。产物 `setup.exe` 是「bootstrap stub + 尾部 overlay 区段」的单文件包；运行态由 Bootstrap 释放 RUNTIME 并拉起 WPF 安装向导/卸载向导。

本 skill 让 AI 从零掌握：画页面、配安装动作、写 Lua、挂事件与钩子、出包验包签名、静默安装、排错、回归验证。细节按主题拆分到 `references/`，按需加载；主文档只保留必须常驻的约束和路由。

## 三条铁律（先背下来）

1. **显示 ≠ 安装**：`PAGES` 只决定用户看到什么；`MANIFEST/actions` 才决定真正复制什么、写什么注册表。页面按钮点下去只是导航或写变量，不会自动安装。
2. **工程模型单一真源**：所有修改优先落在 `setupcraft.json` / Studio 工程模型；出包时由 `StudioBuildService` 生成区段副本，不要手改 `setup.exe` 或 `_build` 临时产物。
3. **依赖决定可运行产物**：可运行 `setup.exe` 需要 bootstrap stub + runtime；缺依赖只会得到占位 `setup.pkg`（不能双击安装）。出包前用 `sc status` 或 Studio 产物类型下拉确认。

## 能力地图（用户可能让你做什么）

| 任务 | 一句话做法 | 详细参见 |
|---|---|---|
| 新建一个安装包工程 | 复制 `assets/ai-safe-project-template/` 骨架，替换 5 个占位符，不要空手写 JSON | `11`、`09` |
| 设计安装向导页面 | Studio「常规」拖控件/配属性；或改 `pages[].elements` | `02`、`03` |
| 让界面好看/配色/排版/主题 | 选主题 preset + 卡片布局 + title/subtitle + 次按钮 + 资源图片；别承诺阴影/渐变/自定义主题 | `12` |
| 让按钮点了有反应 | 绑 `events` + `scriptRef`/`content`，分清 `variant` 导航与 capability | `05`、`04` |
| 配真正的文件复制/注册表/快捷方式 | 改 `actions[]`，不是往页面按钮里塞动作 | `03`、`05` |
| 写 Lua 调 UI / 读变量 / 条件判断 | 查 `04` 的 18 个 API + 白名单；试运行验证 | `04` |
| 挂安装/卸载/页面生命周期钩子 | `hooks[]` 与 `pages[].hooks`，注意时机与拦截 | `05` |
| 多语言界面 | `i18n` 词表 + `sc i18n.check` | `02`、`03` |
| 加图片/许可协议等静态资源 | 「资源库」导入 → 控件字段选 `res:Key` | `02`、`03` |
| 出包 / MSI / 签名 | `sc build`（可加 `--msi`）/ `sc sign` | `06` |
| 验收包是否可安装 | `sc inspect/verify` + `verify-release.ps1` 真机静默安装 | `06`、`10` |
| 安装失败 / Lua 不执行 / 只有 pkg | 按症状查排错手册 | `08` |
| 改了源码要同步产物/重出包 | 全量 Release → 三个 sync → 重 build | `10` |

## 何时加载哪份 reference

| 用户意图 | 必读 reference |
|---|---|
| 产品是什么、三条入口、目录结构、构建顺序 | `references/01-architecture-and-entrypoints.md` |
| Studio 界面每个 Tab / 按钮 / 面板怎么用 | `references/02-studio-ui-guide.md` |
| 写/改 `setupcraft.json`、字段含义、模型结构 | `references/03-project-json-reference.md` |
| 写 Lua、API 签名、UI 属性白名单、沙箱限制 | `references/04-lua-api-and-scripting.md` |
| 组件事件、页面钩子、动作执行顺序、scriptRef | `references/05-events-hooks-and-actions.md` |
| `sc` 命令、build 参数、包区段、验包签名、重出包 | `references/06-cli-build-package.md` |
| 安装/卸载运行时、日志、静默安装、退出码 | `references/07-runtime-install-uninstall.md` |
| 报错、界面没反应、Lua 不执行、pkg 降级、假绿 | `references/08-troubleshooting-playbook.md` |
| 从零做示例、按钮触发 Lua、引用脚本、页面钩子 | `references/09-recipes-and-samples.md` |
| 改代码后怎么编译/测试/同步/发布 | `references/10-testing-and-maintenance.md` |
| 生成/审查 `setupcraft.json` 模板，避免 AI 乱写字段 | `references/11-ai-template-contract.md`，并从 `assets/ai-safe-project-template/` 复制 |
| 画好看的界面：主题/配色/排版/控件样式/图标 | `references/12-visual-design-guide.md`（只写真实支持的美化能力，标注做不到的项） |

## 标准工作流（任何任务都先走一遍）

1. **定位入口**：用户说「界面/属性/按钮」→ Studio；说「命令行/自动化/CI」→ sc CLI。两条入口能力等价，不要混用出包路径；MCP 暂不作为推荐入口。
2. **确认状态并锁定骨架**：读 `setupcraft.json` 或 Studio 工程；新建工程必须先复制 `assets/ai-safe-project-template/`，禁止从 `_build` 快照或空手写起；必要时运行 `sc validate <project.json>`，先拿到 0 诊断再改。
3. **按模型改**：只改工程模型/JSON。页面元素、动作、事件、脚本、钩子、变量分别落在对应顶层数组；不要把 UI 文案写进动作参数，也不要把安装动作塞进页面按钮。
4. **选 Lua / cmd / 引用脚本**：事件动作只能选 `lua`/`cmd`/`powershell`；`scriptRef` 仅 Lua/页面钩子有意义，引用 `scripts[].name`，出包时展开为源码。
5. **出包前检查**：`sc status` 确认 stub/runtime 就绪；`sc validate` 0 诊断；Studio 出包时确认「产物类型」不是数据容器。
6. **出包与验证**：`sc build ... -o <dir> --force`（需要时 `--msi`），随后 `sc inspect` 看区段、`sc verify` 验 SHA-256、`sc run` 真机冒烟。
7. **改过运行时必须重出包**：修复 `Sc.Launcher.Wpf`（安装向导）或 `Sc.Uninstaller`（卸载向导）后，旧 `setup.exe` 内嵌旧 RUNTIME，必须重新 build 才生效。

## 快速命令卡

```bat
REM 工具路径必须写全，避免命中 Windows 自带 sc.exe
set SC=g:\OpenSoft\OODD.SetupCraft\src\Sc.Cli\bin\Release\net48\sc.exe

%SC% status
%SC% templates
%SC% new standard -o project.json --name "Demo"
%SC% schema > sample.json
%SC% params
%SC% lua.api
%SC% validate project.json
%SC% build project.json -o dist --force
%SC% build project.json -o dist --force --msi
%SC% inspect dist\setup.exe
%SC% verify dist\setup.exe
%SC% run dist\setup.exe
%SC% sign dist\setup.exe --cert my.pfx --password "***"
%SC% i18n.check
```

### `sc build` 三个路径参数不可混用

```bat
%SC% build build\_studio_package\setupcraft.json -o dist ^
  --stub src\Sc.Bootstrap\bin\Release\net40\SetupCraft.Bootstrap.exe ^
  --runtime build\_studio_package\cli\runtime --force
```

- `--stub`＝**bootstrap PE**（`SetupCraft.Bootstrap.exe`），提供安装包外壳与品牌图标来源。**不是** Studio.exe。传错成 Studio.exe 会导致：报告写「内置默认图标」、包体异常膨胀、静默安装在 `MainWindow..ctor` 抛 `FileNotFoundException`（0xE0434352）。
- `--runtime`＝**含 `SetupCraft.exe` 的运行时目录**（`build\_studio_package\cli\runtime`），由 `_sync_runtime.ps1` 从 Launcher Release 同步。
- 省略参数时 CLI 用 `ResolveDefaultStub/ResolveDefaultRuntime`（分发布局优先 → Release → Debug），CI/自动化建议显式传全路径，避免命中错误版本。
- `payloadSources` 是**安装内容**（要复制到目标机的 Studio/CLI/文档/卸载器），与 stub/runtime（构建壳与引导程序）是不同概念，别把 stub 当成 payload。

- 工作区不是 git 仓库；用文件时间戳、交接文档和 `build/*.ps1` 脚本判断状态，不要假设能 `git diff`。
- Windows + PowerShell 5：改 UTF-8 无 BOM 中文文件会乱码；用编辑工具，不用 `Set-Content` 重写中文源码。
- `cmd /c` 链式命令里 `%ERRORLEVEL%` 是解析期展开，**不能**用来判定 `dotnet test` 成功与否；用单条 `dotnet test ... > log 2>&1 && echo PASS || echo FAIL`。
- `setup.pkg` 不是用户选的包类型，是依赖缺失时的降级容器；Studio 已有「产物类型」下拉显式选择 exe/pkg/exe+MSI。
- 当前 CLI / Studio 出包都会把事件 `scriptRef` 展开为 `Content`；写示例工程仍建议 `scriptRef` 与 `content` 双填，保证跨入口、跨版本可读可验。
- Lua `UiSetProp(id,'Text',...)` 支持的属性只有白名单：`Text / IsEnabled / IsVisible / Left / Top / Width / Height / ToolTip / IsChecked / Value`；`Foreground/Background` 颜色目前不支持。
- `componentId` 就是页面元素的 `Id`（下拉显示名括号前的字符串，或画布自动生成的 `el-xxxxxxxx`），不是 `ScButton` 这样的类型名。

## 回答用户时的风格

- 用户问「怎么写」：先给可直接复制的脚本/JSON/命令，再给一两句验证点。
- 用户问「为什么没生效」：先给根因，再给修复动作；涉及运行时改动必须提醒「重新出包」。
- 用户问「怎么用」：按上面 reference 路由给出步骤，不要一次倾倒全部文档。
- 任何验证失败都要如实说明；禁止用假绿命令或旧 bin 产物冒充验证通过。
