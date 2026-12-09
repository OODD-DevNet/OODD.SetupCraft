# SetupCraft 完整使用文档

> 面向人类用户与 AI 助手：从零做一个 Windows 单文件安装包。
> 版本：2026-11-19。Studio 图形化设计 + `sc` 命令行 + MCP 三条入口，共用同一条出包链路。

---

## 0. 它是什么

SetupCraft 是「**显示与安装分离**」的安装包制作工具：

- **设计态**：Studio 里拖控件画安装向导页面（欢迎/许可/组件/确认/完成…），配变量、多语言、Lua 脚本、打包文件、能力按钮。
- **构建态**：把工程编译成一个 `setup.exe` —— 引导头（bootstrap）+ 安装器运行时 + 尾段容器（overlay）。
- **运行态**：最终用户双击 `setup.exe`，走画好的向导，执行安装动作（复制文件/写注册表/建快捷方式/注册服务…），支持卸载与回滚。

产物是一个**自包含单文件**：`sc.exe`（CLI）/ Studio 构建 → `setup.exe`（可交付）。

---

## 1. 目录与产物

| 路径 | 作用 |
|---|---|
| `src/Sc.Core` | 核心模型/序列化/校验/能力库/MCP 服务端协议 |
| `src/Sc.Studio` | Studio 设计器（WPF 主窗口、工具箱、画布、属性面板、各 Tab） |
| `src/Sc.UI.Wpf` | 运行时控件与 `ScBuilder`（工程→WPF 可视树） |
| `src/Sc.Pack` / `src/Sc.Install` | 容器封装/解封装、安装执行引擎 |
| `src/Sc.Bootstrap` | 引导头 exe（net40） |
| `src/Sc.Launcher.Wpf` | 安装器运行时（net40，含 Lua 沙箱） |
| `src/Sc.Scripting` | Lua 引擎（MoonSharp，白名单 API + 2 秒防死循环） |
| `src/Sc.Cli` | `sc` 命令行 + MCP 工具注册 |
| `dist/setup.exe` | 已构建、可交付的安装包 |

构建前提：先构建 `Sc.Bootstrap` 与 `Sc.Launcher.Wpf`（Debug），否则只能得到占位包 `setup.pkg`。`sc status` 可查依赖是否就绪。

---

## 2. 三分钟出包（AI 首选：MCP 或 CLI）

### 2.1 CLI 方式

```bat
sc templates                                   :: 1. 看模板
sc new standard -o C:\demo\app.json --name 我的应用   :: 2. 建工程
sc schema                                      :: 首次：看工程 JSON 结构样例
sc validate C:\demo\app.json                   :: 3. 校验
sc build C:\demo\app.json -o C:\demo\out       :: 4. 出包
sc verify C:\demo\out\setup.exe                :: 5. 验包
sc inspect C:\demo\out\setup.exe               :: 看区段摘要
sc sign C:\demo\out\setup.exe --cert my.pfx    :: 可选：签名
sc params                                      :: 所有动作的参数速查表（写 actions 时查字段名）
sc i18n.check                                  :: 校验各语言词条是否齐全
```

> 注意用完整路径调用 `sc.exe`（`src/Sc.Cli/bin/Debug/net48/sc.exe`）；裸 `sc` 会命中 Windows 系统服务命令。

### 2.2 MCP 方式（给 AI 客户端）

客户端配置：

```jsonc
{"mcpServers":{"setupcraft":{
  "command":"g:\\OpenSoft\\OODD.SetupCraft\\src\\Sc.Cli\\bin\\Debug\\net48\\sc.exe",
  "args":["--mcp-server"]}}}
```

调用顺序：`template.list` → `project.new` → `project.validate` → `project.build` → `package.verify`（详见 `docs/MCP-使用文档.md`）。

### 2.3 三条入口等价

| 能力 | Studio | CLI | MCP |
|---|---|---|---|
| 建工程 | 启动中心/模板 | `sc new` | `project.new` |
| 校验 | 构建时自动 | `sc validate` | `project.validate` |
| 出包 | 菜单「生成安装包」 | `sc build` | `project.build` |
| 验包/查结构 | 构建报告 | `sc verify/inspect` | `package.verify/inspect` |

---

## 3. Studio 图形化设计

顶部 Tab（控制整个工作区）：**常规 / 多语言 / Lua 脚本 / 打包文件 / 工程变量 / 工程设置**。

### 3.1 常规（页面设计）

- **左侧竖排 Tab**：页面流、安装动作、组件、生命周期、页面钩子。
- **中间画布**：设计区（640×440 默认），拖工具箱控件上来，拖拽/缩放/对齐。
- **右侧**：控件箱（36 个控件，分常用/输入/容器/高级）、元素大纲、属性编辑。
- **属性面板**：基本信息（文本/变体/绑定/写变量）、位置尺寸、组合框用途、**样式覆盖**、以及 7 组 42+ 通用属性（布局对齐/文本字体/颜色/边框阴影/行为交互/数据绑定/高级），全部随工程保存、改完即重绘。

工具箱 36 控件：标签、文本块、按钮、输入框、数字框、复选框、单选框、开关、下拉框、密码框、滑块、日期选择、日历、列表、多行文本、链接按钮、图片、卡片、网格/纵向/换行/绝对/均分/滚动视图、分组框、折叠面板、页签容器、进度条/进度环、滚动条、提示文本、超链接、边框、分隔线。

**变体（Variant）**：`next`=翻页（仅最后一页才触发安装）、`install`=**立即安装并在装完后继续走后面的自定义页**（装后配置引导用这个）、`back`=上一步、`finish`=完成/退出、`cancel`=取消；能力按钮 `capability:<kind>` 点击只写 pending 队列（设计态零副作用），安装期由 SetupRuntime 并入执行计划。

> 想做「安装完再让用户手动配置」：确认页放一个 `install` 按钮，后面接配置页、完成页。点 `install` 立即安装，装完自动进入配置页；不要用 `next`（它只翻页，装完直接进宿主完成页，走不了后续页）。

### 3.2 多语言

左侧语种列表（zh-CN / en）+ 右侧翻译表格。文本里用词条 key，运行时按当前 UI 语言取对应翻译。

### 3.3 Lua 脚本

左侧脚本列表 CRUD（双击/按钮重命名）、中间带行号的大编辑框、右侧规整缩进/试运行/API 速查。无脚本时编辑区禁用并显示「请创建 Lua 脚本」。

- 钩子：`on_load` / `on_page` / `on_before_install` / `on_after_install`。
- 白名单 API：`Log / GetVar / SetVar / Capability / Navigate / UiText`（脚本与程序强绑定、互操作）。
- 沙箱：MoonSharp 白名单 + 独立线程 + 超时/内存上限双护栏（**默认 2 秒超时、128MB 内存上限**）；脚本随包进 `SCRIPTS` 区段。
- **每段脚本可在右侧面板自定义护栏**：「超时(ms)」0=默认 2 秒；「内存上限(MB)」0=默认 128、-1=不限。超限强制中断并只记日志、不中止安装。设置为进程内 soft 限制（托管堆增量检测 + 线程中断），非操作系统级硬隔离——完全可信的内部工程可调大，第三方脚本建议保守取值。

### 3.4 打包文件

管理要装进包的文件/文件夹（多选、右键菜单、Delete 移除）。列表显示图标 + 文件名 + 完整路径；构建时物化为 `PAYLOAD`。

> ⚠️ **目录层级**：添加一个文件夹时，该文件夹**自身作为一层子目录**进入包。例如添加 `D:\build\staging`，安装后文件在 `{InstallDir}\staging\MyApp.exe`，而不是 `{InstallDir}\MyApp.exe`。若快捷方式/服务路径按根目录写就点不开。想让文件直接落在安装根目录，请展开到下一级、逐个添加里面的文件/子目录，或把快捷方式/服务路径改成带文件夹名前缀。（详见 skill 排错手册 #17.1）
面板底部的「分架构 payload（可选）」折叠区可为 `x64 / x86 / arm64` 分别指定源目录（多个用分号分隔）；构建时由环境变量 `OODD_BUILD_ARCH` 选择对应源，留空的架构回退上方通用源（详见《从零上手与功能全解》§6.3）。

### 3.5 工程变量

`{变量名}` 占位符的值（如 `InstallDir`）。内置可读 `{AppName}/{AppVersion}/{Publisher}/{InstallDir}`；`{LicenseText}` 在工程设置维护。

### 3.6 工程设置

应用名/版本/发布者、安装目录提示、快捷方式/卸载项开关、许可协议文本、**完成后运行程序**（Path/Args/WorkDir，留空不启用）、签名证书配置。

**安装包图标**：在「工程设置」里选一个真正的 `.ico` 文件（PNG 改扩展名无效）。它同时决定两处显示：setup.exe 的文件图标，以及**安装后控制面板「程序和功能」列表里的图标**——卸载项注册表 `DisplayIcon` 指向安装目录的 `uninstall.exe`，打包时会把同一个图标写进这个 exe。留空会回退到 SetupCraft 内置默认图标（控制面板就显示打包器 logo），构建日志会明确提示。改完记得点保存，再重新出包、重装（控制面板可能缓存旧图标，必要时重启资源管理器）。

### 3.7 安装动作（阶段编排）

左侧「安装动作」里双击动作打开参数对话框，顶部可选**执行阶段** `prepare / install / finalize`（默认 install）：prepare 先执行（如停服务）、install 主安装、finalize 收尾（如启动服务），编译期按此顺序稳定排序。when 条件、提权开关、各动作参数也在同一对话框。

---

## 4. 工程 JSON 格式

由 `sc schema` / MCP `project.schema` 输出真实样例。顶层字段：

```jsonc
{
  "schemaVersion": 1,
  "project": { "appName": "...", "appVersion": "1.0.0", "publisher": "...",
               "installDirHint": "...", "createShortcut": true, "createUninstaller": true,
               "signCertPath": "", "signPassword": "", "signTimestampUrl": "" },
  "theme": { "preset": "Light" },
  "variables": { "InstallDir": "C:\\Program Files\\..." },
  "pages": [ { "id": "welcome", "title": "欢迎", "designWidth": 640, "designHeight": 440,
               "hooks": [], "elements": [ /* 控件：id/type/variant/text/x/y/width/height/props... */ ] } ],
  "features": [ { "id", "name", "description", "required", "selectedByDefault", "actionIds": [] } ],
  "actions":  [ { "id", "kind", "feature", "phase": "install", "when", "requiresElevation", "params": {} } ],
  "hooks": [], "i18n": { "zh-CN": {}, "en": {} },
  "scripts": [], "payloadSources": [],
  "runAfterFinishPath": "", "runAfterFinishArgs": "", "runAfterFinishWorkDir": "",
  "payloadByArch": { "x64": "D:\\bin\\x64", "x86": "D:\\bin\\x86" }
}
```

要点：
- 元素 `props` 是通用属性袋（42+ 属性），加属性只改这张表，零迁移成本。
- `actions.kind` 与能力库一致；`params` 随 kind 不同（如 `copyFiles` 的 `source/target`）。
- 旧工程缺新字段时按空值处理，无破坏性迁移。

---

## 5. 能力库（17 项安装动作）

| Kind | 名称 | 风险 | Kind | 名称 | 风险 |
|---|---|---|---|---|---|
| `copyFiles` | 复制文件 | high | `registerService` | 注册服务 | high |
| `extractFiles` | 释放载荷 | high | `registerUninstall` | 注册卸载项 | medium |
| `ensureDir` | 创建目录 | low | `run` | 运行命令 | high |
| `writeConfig` | 写配置文件 | medium | `deleteRegistryValue` | 删除注册表值 | medium |
| `deleteFiles` | 删除文件 | high | `deleteShortcut` | 删除快捷方式 | low |
| `writeRegistry` | 写注册表值 | medium | `restoreEnvVar` | 恢复环境变量 | medium |
| `createShortcut` | 创建快捷方式 | low | `unregisterService` | 注销服务 | high |
| `setEnvVar` | 设置环境变量 | medium | `unregisterUninstall` | 注销卸载项 | medium |
| `fileAssociation` | 文件关联 | medium | | | |

「显示 ≠ 安装」：设计态点能力按钮只写 pending 队列变量（`__capability:*`），真正副作用在安装期统一执行。

### 5.1 动作参数速查表（CLI/MCP 无需 GUI 即可查）

上表只列动作 Kind；每个动作的 `params` 字段名、中文标签、默认值、候选值与说明，用以下命令获取（数据源与 Studio 属性面板相同，均为 `ActionParamSchema`，不会两处漂移）：

- CLI：`sc params` —— 输出所有动作的参数速查表，例如 `writeConfig` 的 `target/content`、`createShortcut` 的 `location/target/name/arguments/icon/workingDir`、`registerUninstall` 的 `id/name/uninstaller/quietUninstaller/displayVersion/displayIcon/installLocation/estimatedSize`。
- MCP：`project.schema {format:"actionParams"}` —— 返回同一份文本（另有 `format:"jsonSchema"` 输出 draft-07 JSON Schema）。
- 字段名即工程 JSON `actions[].params` 的键；支持 `{InstallDir}` 等变量的参数在说明里标注。
- 示例片段（`sc params` 摘录）：

  ```text
  ## writeConfig
  - `target` — 配置文件路径；默认={InstallDir}\config\app.json；支持变量占位符
  - `content` — 文件内容；默认=空；以 UTF-8 无 BOM 写入，支持多行
  ```

多语言词条完整性用 `sc i18n.check` 校验：以英语基准，逐语言列出缺失 key；内置 24 种语言当前全部完整，缺失时运行时按 `当前语种 → en → 原文` 回退，不显示空白。

---

## 6. 打包容器格式

`setup.exe` = bootstrap/runtime 可执行文件 + 尾部 overlay 区段，区段表记录每段 offset/stored/original/codec。

| 区段 | 内容 |
|---|---|
| `MANIFEST` | 工程清单（应用信息/变量/特性/动作/报告） |
| `PAGES` | 向导页面与控件树（已渲染配置） |
| `THEME` | 主题预设 |
| `PAYLOAD` | 打包文件/文件夹 |
| `RUNTIME` | 安装器运行时依赖 |
| `I18N` | 多语言词条 |
| `SCRIPTS` | Lua 脚本（JSON） |

- 核心区段 `MANIFEST/PAGES/THEME/PAYLOAD/RUNTIME` 参与 SHA-256 完整性校验（`sc verify`）。
- codec：`raw` 或 `deflate`（`sc inspect` 可见）。
- SCRIPTS 为可选区段，旧 Reader 零影响。

---

## 7. 出包参数与排错

`sc build <json> -o <dir> [--stub <bootstrap.exe>] [--runtime <dir>] [--force]`

- 默认自动解析 stub/runtime（开发布局相对路径）；`sc status` 查就绪。
- 出包前内置校验，有 Error 拒绝（MCP `force=true` / CLI `--force` 可跳过，不推荐）。
- 产物非可运行（只有 `setup.pkg`）→ 非 0 退出码 + stderr 强提示：先构建 Bootstrap/Launcher 或用参数指定路径。
- 构建报告：`_build/build-report.txt`。

**常见问题**
- 属性改了没生效：确认字段非占位、颜色填 `#RRGGBB` 或颜色名，改完即时重绘；样式类属性留空=沿用主题。
- 控件不显示：检查 `visible/enabled`、尺寸宽高、图层；容器类默认给了尺寸。
- Lua 脚本不执行：确认脚本名与钩子函数（`on_*`）拼写、试运行看报错；死循环 2 秒自动中断。
- 校验失败：按 `validate` 输出的逐条诊断修工程 JSON。
- 中文乱码：控制台编码问题，不影响 JSON 与产物。

### 7.1 安装日志与错误码（现场排障）

- 采集日志：`setup.exe /S /LOG=C:\path\install.log` 指定日志路径（不指定则写临时目录 `setupcraft-bootstrap.log`）。静默安装完成后，工作目录还会落 `setup-install.log`，内含统一格式的安装结果行。
- **日志文件分工**（排障先认准看哪份）：

  | 日志 | 产出方 | 内容 |
  |------|--------|------|
  | `setupcraft-bootstrap.log`（或 `/LOG=` 指定） | 引导头 stub | 解压/启动 launcher、最终进程退出码；纯文本 `[时间] 消息` |
  | `setup-install.log`（工作目录） | launcher（静默模式） | 安装结果行 + 逐动作明细，统一格式 `[时间][级别][步骤Id][错误码] 消息` |
  | `setupcraft-uninstall.log`（安装目录） | uninstall.exe | 卸载逐步撤销 + 卸载结果；失败行是统一格式（`[时间][ERROR][uninstall][错误码] 消息`） |
  | `%APPDATA%\OODDStudio\SetupCraft\journals\sc-<哈希>-install.journal.log` | 事务执行器 | 每步 `INTENT`/`DONE` + HMAC 链，供断点续装/回滚诊断 |

- 统一日志行格式：`[时间][级别][步骤Id][错误码] 消息`，例如 `[12:00:01][ERROR][install][1004] 动作 copy 失败：…[动作执行失败]`。级别为 `INFO/WARN/ERROR`；无步骤或错误码时用 `-`。该格式由 `InstallLogFormat.Line` 生成（纯函数，便于自动化解析）。`setup-install.log` 与卸载失败行走此格式；引导头日志与卸载明细步骤是纯文本，按上表区分。
- 进程退出码（`echo %ERRORLEVEL%`，见 `ExitCodes`）：`0` 成功 / `3010` 成功但需重启 / `1602` 用户取消 / `1618` 另一安装进行中（需启用单实例互斥）/ `1603` 通用失败。交互模式进程恒返回 `0`，退出码仅静默模式有效。
- 细分错误码（日志方括号里的码，代码真源 `InstallErrorCodes`）：

  | 码 | 含义 | 码 | 含义 |
  |----|------|----|------|
  | 0 | 无错误 | 1102 | 页面离开钩子阻止安装 |
  | 1001 | 安装前钩子失败 | 1103 | 目标磁盘空间不足 |
  | 1002 | 动作前置钩子失败 | 1104 | 安装程序启动异常 |
  | 1003 | 缺少动作执行器 | 1105 | 用户取消安装 |
  | 1004 | 动作执行失败 | 1106 | 升级策略阻止安装（降级/已装阻止） |
  | 1005 | 动作后置钩子失败 | 1107 | 修复安装无法创建旧目录快照（已中止，未改动原安装） |
  | 1006 | 回滚不完整（Journal 保留供人工恢复） | 1201 | 卸载清单为空 |
  | 1101 | 未接受许可协议 | 1202 | 卸载前钩子失败 |

- 排障步骤：① 先看 `setupcraft-bootstrap.log` 确认解压/退出码；② `setup-install.log`（或卸载的 `setupcraft-uninstall.log`）看结果行与细分错误码 → 上表查含义；③ 按步骤 Id 定位是安装器自身（install）/卸载（uninstall）/某动作（action）/钩子（hook）；④ 失败回滚涉及 Journal 时看 journal 日志的 HMAC 链。`run` 动作以 `3010` 成功时安装器整体返回 `3010`，属预期"需重启"而非失败。
- 说明：退出码管"进程结果"，细分错误码管"日志原因"；两者互补。错误码表以 `src/Sc.Core/Install/InstallDiagnostics.cs` 为代码真源，CLI `sc params` / MCP `project.schema` 不输出本表（属运行时语义，非工程参数）。

### 7.2 事务边界与断点续装

安装执行是事务化的（`TransactionRunner`）：`Prepared → Executing`（每步写 `INTENT`/`DONE` 到 Journal）`→ Committed`；任一步失败则逆序 `ROLLBACK` → `RolledBack`，回滚也失败则 `Failed` 并保留 Journal 供人工恢复。Journal 每条记录带 HMAC 链，断链/篡改会被检测并拒绝续装（安全重来）。

- **journal 落盘位置**：`%APPDATA%\OODDStudio\SetupCraft\journals\sc-<产品哈希>-install.journal.log`（产品哈希由 setup.exe 路径派生，跨重启稳定，不随临时解压目录变化）。这使"重跑 setup.exe 续装"成为可能。
- **中断恢复策略**（启动时不检测会直接全新安装）：
  - 上次已 `COMMIT` / 已 `ROLLBACK` / 失败（`FAIL`）→ **全新安装**（覆盖旧 Journal，干净重来）。
  - 上次中途崩溃（有 `DONE` 的幂等键、未提交）→ **断点续装**：跳过已完成的幂等动作，只执行剩余步骤，完成后写 `COMMIT`。
  - Journal 篡改/损坏 → **全新安装**（绝不带着脏链续装）。
  - 交互模式会弹窗询问"是否从中断处继续 / 重新开始"；静默模式（`/S`）按上述策略自动处理，无需人工干预。
- **幂等键**：由动作的 `idempotencyKey` 决定；续装只跳过 Journal 中已 `DONE` 的键，钩子（`hook:` 命名空间）同样不重跑。
- **边界**：续装前提是同一 setup.exe（同产品哈希）与同一工程计划；换包/换工程后计划不同，建议全新安装。`CopyFiles` 等大动作以文件级粒度记录进度，中断点最多回退最后一条 Journal 记录。

### 7.2.1 卸载前清理钩子（停服务 / 删注册表 / 清理后再卸载）

卸载同样支持生命周期钩子，可在撤销动作**之前/之后**插入清理命令。工程 JSON 顶层 `hooks` 中用 `point` 指定时机：

| point | 时机 | 失败语义 |
|---|---|---|
| `beforeUninstall` | **卸载任何动作之前** | `continueOnError:false`（默认）时**中止整个卸载**（一个逆动作都不执行，错误码 1202，卸载 exit 1603）；清单保留供重试 |
| `afterUninstall` | 所有逆动作执行完毕后 | 失败只记日志，不影响卸载结果（适合删残留目录/注册表兜底） |

**典型场景**：卸载前先停 Windows 服务、删注册表，成功后才卸载。把清理写进 `beforeUninstall` 钩子并确保 `continueOnError:false`：

```json
"hooks": [
  {
    "id": "h-before-clean",
    "point": "beforeUninstall",
    "command": "cmd.exe /c stop-and-clean.bat",
    "continueOnError": false,
    "actionFilter": "",
    "when": ""
  },
  {
    "id": "h-after-dir",
    "point": "afterUninstall",
    "command": "cmd.exe /c rmdir /s /q \"{InstallDir}\"",
    "continueOnError": true,
    "actionFilter": "",
    "when": ""
  }
]
```

`stop-and-clean.bat`（随包放到 `{InstallDir}`，例如由 `copyFiles` 带入）：

```bat
@echo off
sc.exe stop "MySvc"
sc.exe delete "MySvc"
reg delete "HKCU\Software\MyApp" /f
```

要点：
- **钩子同步执行**：`uninstall.exe` 等待每条命令结束后才继续；命令退出码非 0 即视为钩子失败。`beforeUninstall` 失败 → 卸载中止（可逆序重试）。
- **停服务必须写在钩子里**：框架内建的服务逆动作（`registerService` 的逆动作）只做 `sc.exe delete`，**不含 `sc.exe stop`**；服务在运行时直接 delete 会失败。因此"先停后删"要在 `beforeUninstall` 显式编写。
- **变量展开在安装编译期完成**：`{InstallDir}` 等占位符在安装时展开成绝对路径并写入卸载清单 `setupcraft-uninstall.json`，卸载时不再二次展开。`when`/`actionFilter` 对卸载钩子通常留空。
- **删安装目录 / 自删放 `afterUninstall`**：此时 `uninstall.exe` 仍在运行，删除主程序由 `SelfDeleteHelper` 延迟到进程退出后执行。
- **清理失败是否放行**由 `continueOnError` 决定：`false`=清理失败即中止卸载（推荐用于"必须先停服务"这类硬前置）；`true`=尽力而为、失败继续（适合兜底清理）。

### 7.2.2 钩子超时（用户自定，防命令挂起）

钩子命令默认**不限时**（兼容安装 VC++/.NET 依赖等可能耗时数分钟的长命令）。若担心某条钩子挂起卡死安装，在 Studio 的钩子编辑对话框填「超时(ms)」，或工程 JSON 的 `hooks[]` 里加 `timeoutMs`：

```json
{ "id": "h", "point": "beforeInstall", "command": "cmd.exe /c my-check.bat",
  "continueOnError": false, "timeoutMs": 30000 }
```

- `timeoutMs`：`0`（默认）=不限；`>0` 超时后终止命令（含其派生的整个子进程树，`taskkill /T /F`）并判钩子失败——按 `continueOnError` 决定中止安装还是继续。
- 安装钩子、卸载钩子（before/afterUninstall）都支持；安装前/后、每步前后、失败、回滚各时机通用。
- 真机证据见《SetupCraft-真机验证报告》与 `build/verify-limits.ps1`（20s 命令配 800ms 超时→数秒内中止）。

真机证据见《SetupCraft-真机验证报告》，`build/verify-uninstall-hooks.ps1` 覆盖"清理成功才卸载 + 清理失败即中止"两场景。

### 7.3 安装中取消（协作式）

交互模式安装进行中可点"取消"中止：这是**协作式取消**——请求后不会在动作中途硬中断（避免半写入），而是在当前动作完成后的安全点生效，停止后续动作并把已执行动作逆序回滚，Journal 不写 COMMIT，进程用"用户取消"退出码 `1602` 结束。

- UI 反馈：点取消后进度区显示"正在取消…"，取消按钮禁用（令牌幂等，重复点击不产生二次回滚）。
- 静默模式（`/S`）不支持中途取消（无人点击），取消令牌永不触发；退出码只反映安装结果。
- 与断点续装的关系：取消触发的是"主动回滚 + 干净结束"（下次重跑为全新安装）；被动断电才是"断点续装"（§7.2）。两者 Journal 最后阶段不同（有 ROLLBACK vs 有 DONE 未提交），启动检测据此区分。
- 细分错误码 `1105`=用户取消安装（日志）；进程退出码 `1602`（见 §7.1）。

---

## 8. 给 AI 的最短指令模板

> 你是一个安装包构建助手。用 SetupCraft 的 MCP 工具：
> 1) `studio.status` 确认依赖就绪；2) `template.list` 选模板；
> 3) `project.new` 建工程（path 用绝对路径）；4) 需要时 `project.schema` 看结构并改工程 JSON；
> 5) `project.validate` 校验；6) `project.build` 出包；7) `package.verify` 验包；
> 8) 交付 `setup.exe` 路径。任何 `isError=true` 都读 `content[0].text` 修正后重试。
> 详细见 `docs/MCP-使用文档.md` 与本文件。
