# sc CLI、出包、验包与签名

## 1. 命令总表

工具路径写全：`g:\OpenSoft\OODD.SetupCraft\src\Sc.Cli\bin\Release\net48\sc.exe`。裸 `sc` 在 Windows 会命中服务控制命令。

| 命令 | 说明 |
|---|---|
| `templates` | 列出内置模板 |
| `new <template> -o <project.json> [--name 产品名]` | 从模板创建工程 |
| `schema [--json-schema]` | 输出 standard 样例 JSON 或 draft-07 JSON Schema |
| `params` | 输出 17 项动作的权威参数表（由 `ActionParamSchema` 生成） |
| `lua.api` | 输出 Lua API 手册（由 `LuaApiRegistry` 生成） |
| `i18n.check` | 校验内置词条各语言缺失 |
| `validate <project.json>` | 出包前校验；有 Error 返回 1 |
| `build <project.json> -o <dir> [--stub <exe>] [--runtime <dir>] [--force] [--msi]` | 出包 |
| `inspect <setup.exe>` | 查看 overlay 起点、区段数、每区段 offset/stored/original/codec |
| `verify <setup.exe>` | 校验所有区段 SHA-256 |
| `run <setup.exe>` | 以包所在目录为工作目录启动 |
| `sign <setup.exe> [--cert pfx] [--password pwd] [--timestamp url] [--signtool path] [--verify]` | 签名/验签；另识别 `--dual` / `--self-verify` |
| `status` | 模板数、stub/runtime 就绪状态 |
| `split <file> -o <dir> [--size bytes]` | 分卷（默认 50MiB）并生成 `.sfv` |
| `join <file.sfv> -o <merged>` | 合并并校验 SHA-256，失败返回 3 |

MCP 服务端当前支持不完整，暂不纳入标准 CLI 流程；需要时再单独评估，不要作为默认方案推荐。

退出码：未知命令/缺参通常 2；命令内部异常 1；`build` 产物不可运行返回 1。

## 2. 出包前依赖

优先顺序：分发布局（与宿主同目录的 `SetupCraft.Bootstrap.exe`、`runtime\`）→ 开发布局 Release → Debug → 测试宿主目录。

- `sc status` 检查。
- 缺依赖只能出 `setup.pkg`，不能双击安装。
- Studio 有「产物类型」下拉显式选择 exe / pkg / exe+MSI。

显式参数（自动化/Release 出包推荐写全，防止命中错误版本）：

```bat
%SC% build build\_studio_package\setupcraft.json -o dist ^
  --stub src\Sc.Bootstrap\bin\Release\net40\SetupCraft.Bootstrap.exe ^
  --runtime build\_studio_package\cli\runtime --force
```

- `--stub` 必须是 **bootstrap PE**（`SetupCraft.Bootstrap.exe`），提供安装包外壳与品牌图标；绝不可传成 Studio.exe（会导致图标丢失、包体膨胀、静默安装 FileNotFoundException，详见 `08` #13）。
- `--runtime` 是含 `SetupCraft.exe` 的运行时目录，由 `_sync_runtime.ps1` 从 Launcher Release 同步。
- 两者与 `payloadSources`（安装到目标机的内容）是不同概念。

## 3. build 行为

- 默认因校验错误拒绝出包；`--force` 跳过。
- 产物不可运行会返回 1 并明确提示占位包。
- `--msi` 需要本机 WiX v4 `wix` CLI；失败只记警告，exe 照常产出。
- `build` 内部使用 `StudioBuildService.Load` → `ProjectValidator.Validate` → 生成 PAGES/MANIFEST 等区段。
- CLI 与 Studio 都在 `StudioBuildService.ExpandScriptRefs` 展开事件/钩子的 `scriptRef`（两者共用出包服务）；工程 JSON 保留引用关系、出包副本写入展开内容。写示例时 `scriptRef` 与 `content/command` 双填最稳妥。

## 4. setup.exe 区段（overlay）

固定：`MANIFEST`、`PAGES`、`THEME`、`PAYLOAD`、`RUNTIME`。
可选：`I18N`、`SCRIPTS`。

区段含义：

- `MANIFEST`：features/actions/variables/hooks/组件/升级策略。
- `PAGES`：安装页与卸载页的页面模型（含控件事件）。
- `THEME`：主题。
- `PAYLOAD`：载荷文件压缩包。
- `RUNTIME`：`Sc.Launcher.Wpf` 运行目录（安装向导/卸载向导宿主）。
- `I18N`：多语言表。
- `SCRIPTS`：Lua 源码表。

签名必须发生在所有区段写入完成后；签名后任何改动都会让签名失效。

## 5. 标准出包与验证流程

```bat
set SC=g:\OpenSoft\OODD.SetupCraft\src\Sc.Cli\bin\Release\net48\sc.exe
%SC% status
%SC% validate samples\LuaButtonDemo\setupcraft.json
%SC% build samples\LuaButtonDemo\setupcraft.json -o %TEMP%\lua-btn-demo --force
%SC% inspect %TEMP%\lua-btn-demo\setup.exe
%SC% verify %TEMP%\lua-btn-demo\setup.exe
%SC% run %TEMP%\lua-btn-demo\setup.exe
```

`verify` 与实际安装必须走同一条 overlay 路径；曾出现 verify 加 overlay 而 `PayloadStreamer.Extract` 没加导致假阳性。

## 6. 重出包触发条件

以下任一改动后，旧 `setup.exe` 不再代表当前代码，必须重出：

- `Sc.Launcher.Wpf`（安装向导 `WizardWindow`、`SetupRuntime`）
- `Sc.Uninstaller`（卸载向导/事件宿主）
- `Sc.Bootstrap`（stub/释放逻辑）
- `StudioBuildService`（出包展开与区段生成）
- 工程 JSON 本身

只改 Studio UI（如属性面板、事件对话框、API 速查）不进包，只需 Release 编译 + `_sync_studio.ps1`。

## 7. 签名

- 工程设置可配置证书路径/密码/时间戳；正式发布建议密码通过 CLI 覆盖。
- 本机无真实代码签名证书时，正式包未签名；双签/时间戳/验签自检由 Fake 进程单测锁定，`signVerifyAfter` 默认 true。
- 杀软误报：签名 + 发布指引，不要试图用混淆绕过。

## 8. 分架构出包

```bat
set OODD_BUILD_ARCH=x64
%SC% build project.json -o dist\x64 --force
set OODD_BUILD_ARCH=x86
%SC% build project.json -o dist\x86 --force
```

架构归一：`amd64/x86_64→x64`、`x86/i386/i686/win32→x86`、`arm64/aarch64→arm64`。未命中或映射为空时回退 `payloadSources`。
