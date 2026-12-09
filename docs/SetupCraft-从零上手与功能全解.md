# SetupCraft 从零上手与功能全解

> 面向第一次接触 SetupCraft 的使用者，以及想把功能用全、用对的人。
> 本文把「它是什么 → 怎么装好环境 → 三条出包路线 → Studio 每个面板每个字段 → 全部功能点 → 出包后怎么验/怎么排错」串成一条完整路径。
> 版本：2026-11-19。配套速查见《SetupCraft-完整使用文档.md》；提新需求见《SetupCraft-功能蓝图与提需求指南.md》。

---

## 目录

- [第 1 章 认识 SetupCraft](#第-1-章-认识-setupcraft)
- [第 2 章 环境准备与构建顺序](#第-2-章-环境准备与构建顺序)
- [第 3 章 三分钟出第一个包（三条路线）](#第-3-章-三分钟出第一个包三条路线)
- [第 4 章 Studio 界面全解](#第-4-章-studio-界面全解)
- [第 5 章 工程 JSON 与字段逐项说明](#第-5-章-工程-json-与字段逐项说明)
- [第 6 章 全部功能点详解](#第-6-章-全部功能点详解)
- [第 7 章 出包、验包、签名、发布](#第-7-章-出包验包签名发布)
- [第 8 章 运行时行为与现场排错](#第-8-章-运行时行为与现场排错)
- [第 9 章 常见问题 FAQ](#第-9-章-常见问题-faq)

---

## 第 1 章 认识 SetupCraft

### 1.1 一句话定位

SetupCraft 是一个**面向开发者的 Windows 单文件安装包构建平台**：你在图形界面（Studio）里画好安装向导、配好要装的文件和动作，它给你编译出一个可以发给最终用户的 `setup.exe`。

### 1.2 最重要的心智模型：显示 ≠ 安装

这是理解整个工具的关键，也是它区别于"安装脚本生成器"的地方：

- **页面（PAGES）** 只描述"用户看到什么"——欢迎词、输入框、按钮、图片、进度条。
- **动作（MANIFEST）** 才描述"真正干什么"——复制文件、写注册表、建快捷方式、注册服务、跑脚本。
- 用户在页面上勾选组件、填安装路径，本质是**写变量**；安装开始前，这些变量被编译进一份**安装计划（Plan）**，再由事务引擎一步步执行。

> 好处：页面可以随便改版（加 logo、换布局），不影响安装逻辑；安装逻辑可以复用在不同页面上。改外观不会改坏安装行为。

### 1.3 三个时态、三个产物

| 时态 | 你在做什么 | 产物 |
|---|---|---|
| 设计态 | Studio 里画页面、配动作/变量/多语言/脚本 | `setupcraft.json`（工程文件） |
| 构建态 | Studio 点"生成"或 CLI `sc build` | `setup.exe`（单文件安装包） |
| 运行态 | 最终用户双击 `setup.exe` | 目标机器上的安装结果 + 卸载入口 |

### 1.4 三条操作入口（等价于同一条链路）

1. **Studio（GUI）**：适合人用，可视化拖拽设计。
2. **`sc` 命令行（CLI）**：适合自动化、批处理、脚本集成。
3. **MCP 服务**：适合 AI 客户端直接调用（让 AI 帮你建工程、出包）。

三者共用同一套工程模型和出包链路，工程文件互通。

---

## 第 2 章 环境准备与构建顺序

### 2.1 运行环境

- Windows 10/11（产物为 Windows-only，.NET Framework 4.8 运行库通常系统自带）。
- 构建需要 .NET SDK（工程为 `net48` / `net40` 混合，详见 `SetupCraft.slnx`）。

### 2.2 关键构建顺序（新手最容易踩的坑）

安装包本体 `setup.exe` 由三段拼成：**引导头 Bootstrap（net40）** + **安装器运行时 Launcher（net40）** + **尾段容器（overlay）**。所以：

> **第一次构建前，必须先分别构建 `Sc.Bootstrap` 和 `Sc.Launcher.Wpf`（Release 或 Debug 均可），否则只能得到一个占位包 `setup.pkg`，不是可交付的 `setup.exe`。** Studio 工具栏的「产物类型」下拉可显式选择 `setup.exe`、`setup.pkg`（仅中间数据容器，不能双击安装）或 `setup.exe + setup.msi`；选可运行包但依赖缺失时输出区会明确告警，不会再静默只给 pkg。

用 `sc status` 可以查看这两个依赖是否就绪。

```bat
:: 首次准备（在仓库根目录执行）
dotnet build src/Sc.Bootstrap/Sc.Bootstrap.csproj -c Debug
dotnet build src/Sc.Launcher.Wpf/Sc.Launcher.Wpf.csproj -c Debug
:: 之后正常出包
sc status
```

### 2.3 目录速览

| 路径 | 作用 |
|---|---|
| `src/Sc.Core` | 核心模型、序列化、校验、能力库、MCP 服务端协议 |
| `src/Sc.Studio` | Studio 设计器（WPF 主窗口、工具箱、画布、各 Tab 面板） |
| `src/Sc.UI.Wpf` | 运行时控件与 `ScBuilder`（工程 → WPF 可视树） |
| `src/Sc.Pack` / `src/Sc.Install` | 容器封装/解封装、安装执行引擎 |
| `src/Sc.Bootstrap` | 引导头 exe（net40） |
| `src/Sc.Launcher.Wpf` | 安装器运行时（net40，含 Lua 沙箱） |
| `src/Sc.Scripting` | Lua 引擎（MoonSharp，白名单 API + 2 秒防死循环） |
| `src/Sc.Cli` | `sc` 命令行 + MCP 工具注册 |
| `dist/setup.exe` | 已构建、可交付的安装包 |

---

## 第 3 章 三分钟出第一个包（三条路线）

### 3.1 路线 A：CLI（最快）

> 用完整路径调用 `sc.exe`（`src/Sc.Cli/bin/Debug/net48/sc.exe`），裸 `sc` 会命中 Windows 系统服务命令。

```bat
sc templates                                      :: 1. 看有哪些模板
sc new standard -o C:\demo\app.json --name 我的应用  :: 2. 用标准向导模板建工程
sc schema                                         :: 首次可看工程 JSON 结构样例
sc validate C:\demo\app.json                      :: 3. 校验工程合法性
sc build C:\demo\app.json -o C:\demo\out          :: 4. 出包
sc verify C:\demo\out\setup.exe                   :: 5. 验包（区段完整性）
sc inspect C:\demo\out\setup.exe                  :: 看包内区段摘要
```

到 `C:\demo\out` 拿到 `setup.exe` 即完成。

### 3.2 路线 B：MCP（给 AI 客户端）

客户端配置（`mcp.json`）：

```jsonc
{"mcpServers":{"setupcraft":{
  "command":"g:\\OpenSoft\\OODD.SetupCraft\\src\\Sc.Cli\\bin\\Debug\\net48\\sc.exe",
  "args":["--mcp-server"]}}}
```

调用顺序：`template.list` → `project.new` → `project.validate` → `project.build` → `package.verify`。详见《MCP-使用文档.md》。

### 3.3 路线 C：Studio（图形化）

启动 Studio → 启动中心选模板（或直接新建空白）→ 各 Tab 配置 → 菜单「生成安装包」。详见下一章。

### 3.4 五个内置模板

| 模板 Id | 名称 | 用途 |
|---|---|---|
| `minimal` | 极简单页 | 一页完成安装，轻量工具 |
| `standard` | 标准向导 | 欢迎/许可/组件/确认/完成（默认） |
| `enterprise` | 企业许可 | 含许可协议与安装密码场景 |
| `portable` | 绿色便携 | 无注册表写入，仅释放文件 |
| `game` | 游戏媒体 | 大文件释放 + 进度展示 |

---

## 第 4 章 Studio 界面全解

Studio 顶部有 6 个 Tab：**常规 / 多语言 / Lua 脚本 / 打包文件 / 工程变量 / 工程设置**。下面逐个拆开讲。

### 4.1 常规（页面设计与动作编排）

左侧竖排 5 个子栏：**页面流 / 安装动作 / 组件 / 生命周期 / 页面钩子**。

#### 4.1.1 中间画布

- 默认设计区 640×440，从右侧控件箱拖控件上来，支持拖拽定位、缩放、对齐。
- 右侧属性面板分两组：**基本信息**（文本/变体/绑定/写变量）与 7 组 42+ 通用属性（布局对齐、文本字体、颜色、边框阴影、行为交互、数据绑定、高级）。全部随工程保存、改完即重绘。
- 控件箱 37 个控件：标签、文本块、按钮、输入框、数字框、复选框、单选框、开关、下拉框、密码框、滑块、日期选择、日历、列表、多行文本、链接按钮、图片、卡片、网格/纵向/换行/绝对/均分/停靠/滚动视图、分组框、折叠面板、页签容器、进度条/进度环、滚动条、提示文本、超链接、边框、分隔线，以及**目录选择**（`ScFolderPicker`）。

#### 4.1.2 变体（Variant）——按钮的语义

按钮的 `variant` 决定它在向导里的作用：

- `back` / `next` / `finish`：导航到上一页/下一页/完成。
- `capability:<kind>`：能力按钮，点击只把动作放进待执行队列（设计态零副作用），安装期由 SetupRuntime 并入执行计划。

#### 4.1.3 安装动作（本轮新增阶段编排）

左侧「安装动作」里双击任一动作，打开参数对话框，从上到下：

1. **执行阶段**（本轮新增）：`prepare → install → finalize`，默认 install。
   - `prepare` 准备阶段：适合停服务、备份等前置动作。
   - `install` 主安装阶段：绝大多数动作。
   - `finalize` 收尾阶段：适合启动服务、写完成标记等。
   - 编译期按此顺序**稳定排序**（同级保持你添加的顺序），列表里非 install 的动作会显示 `[prepare]` / `[finalize]` 前缀。
2. **执行条件 when**：留空=总是执行；支持条件表达式（见《条件表达式-when-用户指南.md》）。
3. **需要管理员权限**：勾选后影响整个计划的提权判定。
4. **动作参数**：按动作类型自动生成（有候选值的字段是下拉框）。

#### 4.1.4 组件 / 生命周期 / 页面钩子

- **组件**：定义可勾选安装的 Feature（名称/描述/是否必选/默认选中/关联动作 id）。运行时组件选择页写 `component:<id>` 变量，安装前同步到选中组件再裁剪计划。
- **生命周期**：`on_load / on_page / on_before_install / on_after_install` 四个钩子，可绑 Lua 脚本。
- **页面钩子**：页面级的进入/离开行为。

### 4.2 多语言

左侧语种列表（zh-CN / en），右侧翻译表格。页面/提示文本里写词条 key，运行时按当前 UI 语言自动取对应翻译；运行时也会按系统 UI 语言自动检测首选语言。完整性可用 `sc i18n.check` 校验。

### 4.3 Lua 脚本

- 左侧脚本列表增删改（双击/按钮重命名），中间带行号编辑框，右侧规整缩进 / 试运行 / API 速查。
- 4 个钩子时机（同生命周期）。
- 白名单 API：`Log / GetVar / SetVar / Capability / Navigate / UiText`。
- 沙箱：MoonSharp 白名单 + 独立线程 + **2 秒超时**防死循环；脚本随包进 `SCRIPTS` 区段。
- 安全评估见《能力库与Lua安全评估-20261119.md》与《Lua脚本引擎设计-20261119.md》。

### 4.4 打包文件

- 主列表：要装进包的文件/文件夹，支持多选、右键（打开所在文件夹/复制完整路径/移除）、Delete 键移除；构建时物化为 `PAYLOAD`。
- **分架构 payload（本轮新增，面板底部折叠区）**：为 `x64 / x86 / arm64` 分别指定源目录（多个用分号分隔）。构建时读环境变量 `OODD_BUILD_ARCH`（如 `x64`、`amd64`、`i386` 会被归一化），选中对应源；留空的架构回退主列表的通用源。适合"一个工程出多个 CPU 架构包"。详见 §6.3。

### 4.5 工程变量

`{变量名}` 占位符的值来源。内置可读 `{AppName}/{AppVersion}/{Publisher}/{InstallDir}`；`{LicenseText}` 在工程设置维护。变量与点名在绑定求值时"变量名优先"。

### 4.6 工程设置

分区如下：

| 分区 | 字段 | 说明 |
|---|---|---|
| 产品信息 | 产品名/版本/发布者/默认目录名 | 决定安装标题、卸载元数据、默认安装目录 |
| 安装选项 | 创建快捷方式、注册卸载项 | 两个开关 |
| 许可协议文本 | 多行文本 | 留空=安装流程不显示"我同意"步骤 |
| **完成后运行程序（本轮新增）** | 程序路径/命令行参数/工作目录 | 安装成功后自动启动；路径留空=不启用；支持 `{InstallDir}` 等变量；启动失败不影响安装结果 |
| Authenticode 签名 | 证书 pfx/密码/时间戳 URL | 正式发布配置；开发期留空不签名 |

---

## 第 5 章 工程 JSON 与字段逐项说明

工程文件是一个 `setupcraft.json`。完整字段字典见《工程JSON字段字典.md》，这里给出带说明的骨架：

```jsonc
{
  "schemaVersion": 1,
  "project": {
    "appName": "我的应用", "appVersion": "1.0.0", "publisher": "某公司",
    "installDirHint": "MyApp", "createShortcut": true, "createUninstaller": true,
    "signCertPath": "", "signPassword": "", "signTimestampUrl": ""
  },
  "theme": { "preset": "Light" },
  "variables": { "InstallDir": "C:\\Program Files\\MyApp" },
  "pages": [ { "id", "title", "designWidth": 640, "designHeight": 440,
               "hooks": [], "elements": [ /* 控件 */ ] } ],
  "features": [ { "id", "name", "description", "required", "selectedByDefault", "actionIds": [] } ],
  "actions": [ { "id", "kind", "feature", "phase": "install", "when", "requiresElevation", "params": {} } ],
  "hooks": [], "i18n": { "zh-CN": {}, "en": {} },
  "scripts": [], "payloadSources": [],
  "runAfterFinishPath": "", "runAfterFinishArgs": "", "runAfterFinishWorkDir": "",
  "payloadByArch": { "x64": "D:\\bin\\x64", "x86": "D:\\bin\\x86" }
}
```

要点：

- `schemaVersion` 有迁移管线：旧版本自动升级，未来版本明确拒绝并提示（`ProjectVersionTooNewException`）。
- 元素 `props` 是通用属性袋（42+ 属性），加属性只改 schema 表，零迁移成本。
- `actions.kind` 与能力库一致；`params` 随 kind 不同（字段名用 `sc params` 查）。
- `phase` / `runAfterFinish*` / `payloadByArch` 是本轮新增字段，旧工程缺字段按空值/默认值处理，无破坏性迁移。
- 所有字段都可以通过 Studio 界面设置，无需手改 JSON（手改也行）。

---

## 第 6 章 全部功能点详解

本章把能力逐项讲透。字段名的权威速查用 `sc params`（CLI）或 MCP `project.schema` 的 `actionParams` 格式。

### 6.1 安装动作能力库（17 项）

| # | 动作 kind | 典型用途 |
|---|---|---|
| 1 | `copyFiles` | 复制文件（参数含 `source`/`target`、**`overwrite`** 覆盖策略） |
| 2 | `extractFiles` | 解压文件到目标目录（含 `overwrite`） |
| 3 | `ensureDir` | 创建目录 |
| 4 | `writeConfig` | 写配置文本文件（支持变量） |
| 5 | `deleteFiles` | 删除文件（升级清理） |
| 6 | `writeRegistry` | 写注册表（含 **`view`** 注册表视图；有逆动作 deleteRegistryValue） |
| 7 | `createShortcut` | 创建快捷方式（有逆动作 deleteShortcut） |
| 8 | `setEnvVar` | 设置环境变量（有逆动作 restoreEnvVar） |
| 9 | `fileAssociation` | 注册文件关联（有逆动作 removeFileAssociation） |
| 10 | `registerService` | 注册 Windows 服务（有逆动作 unregisterService） |
| 11 | `registerUninstall` | 注册卸载入口（有逆动作 unregisterUninstall） |
| 12 | `run` | 运行外部命令/脚本；也用于编译期生成补偿回滚动作 |
| 13 | `deleteRegistryValue` | 删注册表值（多为上述动作的回滚补偿） |
| 14 | `deleteShortcut` | 删快捷方式（多为回滚补偿） |
| 15 | `restoreEnvVar` | 还原环境变量（多为回滚补偿） |
| 16 | `unregisterService` | 注销服务（多为回滚补偿） |
| 17 | `unregisterUninstall` | 注销卸载入口（多为回滚补偿） |

> 完整、准确的字段清单用 `sc params` 输出——它是从代码里的 `ActionParamSchema` 这一份真源生成的，永不与 UI 不同步。
> 说明：安装动作只有以上 17 类；Lua 是独立的 `ScriptHooks` 脚本引擎（4 个钩子），"计划任务/防火墙/权限设置/完成页跳转"当前**不是**内置动作——需要时用 `run` 命令动作实现，或提新需求（见《功能蓝图与提需求指南.md》）。

### 6.2 覆盖策略与注册表视图（本轮补齐文档的两个能力）

- **覆盖策略 `overwrite`**（copyFiles / extractFiles）：`always`（默认，总是覆盖）/ `skipIfExists`（存在则跳过）/ `ifNewer`（仅源更新时覆盖）/ `ifNewerVersion`（按文件版本比较）。升级安装时避免覆盖用户配置文件很有用。
- **注册表视图 `view`**（writeRegistry）：`default` / `registry64` / `registry32`。32 位安装器写 64 位视图（或反之）时必须显式指定，否则被重定向到错误的注册表分支；回滚时按同一视图恢复。

### 6.3 分架构 payload（本轮新增）

场景：同一套页面/逻辑，但要出 x64 和 x86 两个包。

步骤：

1. 在「打包文件 → 分架构 payload」折叠区分别填 `x64` / `x86` / `arm64` 的源目录（每个架构可多个，用分号分隔）。
2. 构建时设置环境变量指定目标架构：

```bat
set OODD_BUILD_ARCH=x64
sc build app.json -o out\x64
set OODD_BUILD_ARCH=x86
sc build app.json -o out\x86
```

`amd64` / `x86_64` 会归一化为 `x64`，`i386` / `i686` / `win32` 归一化为 `x86`。未声明映射的架构、或未设置环境变量时，回退到通用 `payloadSources`（零回归）。

### 6.4 完成后运行程序（本轮新增）

在工程设置填"完成后运行程序"的路径/参数/工作目录。安装成功后，SetupRuntime 会用当前安装上下文展开变量（如 `{InstallDir}\app.exe`），文件存在则启动。**启动失败静默忽略，不影响安装结果**（安装本身已成功）。路径留空=不启用。

### 6.5 阶段编排（本轮新增）

动作按 `prepare → install → finalize` 三阶段执行，编译期稳定排序。典型用法：

```
prepare:   stop-service(MyAppSvc)
install:   copyFiles(...) / writeRegistry(...) / createShortcut(...)
finalize:  start-service(MyAppSvc) / writeConfig(done.flag)
```

保证"停服务"永远在复制文件前、"启动服务"永远在最后，即使你在列表里添加顺序打乱了。

### 6.6 条件执行（when）

动作、钩子、控件显示都支持 `when` 条件表达式。语法与示例见《条件表达式-when-用户指南.md》。常见用法：仅当勾选了某组件时执行某动作、仅当安装路径非空时写某配置。

### 6.7 多语言

词条 key + zh-CN/en 两份翻译。运行时按系统 UI 语言自动检测，也支持用户在向导里切换。用 `sc i18n.check` 校验是否所有 key 都有全语言翻译。

### 6.8 主题与样式覆盖

工程有主题预设（Light 等），控件有 42+ 通用属性可覆盖默认外观（颜色/字体/边框/阴影/对齐等）。设计态改完即重绘，所见即所得。

### 6.9 事务、回滚、断点续装（本轮补齐接线）

安装执行是事务化的，详见 §8.2。这里只记功能点：

- 每步执行写 Journal（带 HMAC 校验），失败逆序回滚。
- 中途断电/强杀后重跑：检测到未提交 Journal 会询问"续装/重新开始"（静默模式按策略自动处理）。
- 手工点"取消"：协作式取消，在当前动作完成后停止并回滚，退出码 1602。

### 6.10 单实例互斥（本轮新增）

同一 `setup.exe` 被双击两次时，第二个实例不会并发安装：交互模式弹"另一个安装正在进行中"，静默模式返回退出码 1618。不同产品的 `setup.exe` 互不影响。

### 6.11 磁盘空间预检（本轮新增）

安装开始前估算载荷大小并检查目标磁盘可用空间，不足则阻止安装并提示。默认开启的运行时策略，无需配置。

### 6.12 签名与杀软误报（本轮新增指引）

安装包未签名容易被杀软误报。正式发布建议 Authenticode 签名。应对误报、提交杀软厂商申诉的完整指引见《杀软误报与签名发布指引.md》。

---

## 第 7 章 出包、验包、签名、发布

### 7.1 出包

三条入口任选（见第 3 章）。出包后先 `sc verify setup.exe` 验区段完整性，`sc inspect setup.exe` 看区段摘要。

### 7.2 单文件容器结构

`setup.exe` 尾部叠加 5 个区段（overlay）：

| 区段 | 内容 |
|---|---|
| MANIFEST | 工程/动作/流程的结构定义 |
| PAGES | 向导页面视觉定义 |
| THEME | 主题配色 |
| PAYLOAD | 要安装的文件 |
| RUNTIME | 安装器运行时 |

此外还有两个可选区段 `I18N`（多语言词条）、`SCRIPTS`（Lua 脚本）。不在这 5 个固定区段之列。

**先组装后签名**——签名必须在所有区段写入完成后进行，否则签名失效。

### 7.3 静默安装与退出码（本轮新增规范）

```bat
setup.exe /S
```

静默模式不显示向导，直接按计划安装。退出码规范：

| 退出码 | 含义 |
|---|---|
| 0 | 成功 |
| 3010 | 成功，但需要重启 |
| 1602 | 用户取消 |
| 1618 | 另一个安装正在进行 |
| 1603 | 一般失败 |

细分错误码（1001-1105 等）写入 `setup-install.log`，`[时间][级别][步骤Id][错误码] 消息`。码表真源在 `src/Sc.Core/Install/InstallDiagnostics.cs`。

### 7.4 签名

```bat
sc sign setup.exe --cert my.pfx
```

也可在工程设置里配证书（密码建议 CLI 传参覆盖，避免明文存工程）。签名后不要再改动 exe，否则签名失效。

---

## 第 8 章 运行时行为与现场排错

### 8.1 安装流程内部

1. **引导头 Bootstrap** 解压运行时到临时目录，拉起 Launcher。
2. **Launcher** 显示向导（交互模式）或直接执行（静默）。
3. `PrepareInstall`：注入变量、同步组件勾选、裁剪计划、预检磁盘。
4. **事务执行**：按 `prepare → install → finalize` 排序，每步写 Journal，进度回调驱动"正在执行 X"。
5. 成功 → 写 COMMIT → 写卸载清单 → 执行"完成后运行程序"。
6. 失败 → 逆序回滚 → 保留 Journal。

### 8.2 事务状态机与恢复

```
Prepared → Executing（INTENT/DONE 逐步写 Journal）→ Committed
                └─ 失败/取消 → ROLLBACK → RolledBack（或回滚也失败 → Failed，保留 Journal）
```

恢复策略（启动时检测稳定位置的 Journal，路径 `%APPDATA%\OODDStudio\SetupCraft\journals`）：

- 已 COMMIT / 已 ROLLBACK / 失败 → 全新安装。
- 有已完成步骤但未提交（崩溃中断）→ 询问续装（跳过已完成幂等动作）。
- Journal 篡改/损坏 → 全新安装（安全重来）。

### 8.3 日志与排错

- 安装日志：`setup-install.log`（统一格式，含错误码）。
- 根因定位：先看退出码定大类，再看日志里的 `[步骤Id][错误码]` 定具体步骤。
- `sc verify` 失败通常是包被改动或签名后改了文件；重新出包并签名。

### 8.4 现场排错清单

| 现象 | 先查 |
|---|---|
| 只生成 setup.pkg 没有 exe | Studio「产物类型」是否选了数据容器；否则查 Bootstrap/Launcher 是否构建（见 §2.2） |
| 安装到一半失败 | setup-install.log 的错误码与步骤 Id |
| 重跑卡住/提示已在安装 | 上一个进程还在，等它结束；或清理残留 |
| 32 位机注册表写错位置 | writeRegistry 的 `view` 参数 |
| 升级覆盖了用户配置 | copyFiles 的 `overwrite` 改 `skipIfExists` |
| 杀软报毒 | 签名 + 《杀软误报与签名发布指引.md》 |
| 完成后没启动程序 | 路径是否为空/变量展开是否正确/文件是否存在 |

---

## 第 9 章 常见问题 FAQ

**Q：显示和安装分离，会不会页面改了动作就丢？**
不会。页面和动作是工程里两个独立列表，页面只存视觉与变量写入，动作存在 MANIFEST，互不干扰。

**Q：能不能一个工程出 32 位和 64 位两个包？**
能。用分架构 payload（§6.3），设 `OODD_BUILD_ARCH` 分别构建。

**Q：脚本会不会卡死安装器？**
不会。Lua 在独立线程跑，2 秒超时强杀，且有白名单 API 限制。

**Q：用户改了安装目录，动作里的路径会跟着变吗？**
会。动作参数里用 `{InstallDir}` 等变量，运行时按用户填写展开。

**Q：升级安装怕覆盖用户的配置文件怎么办？**
把配置文件的 copyFiles 动作 `overwrite` 设为 `skipIfExists` 或 `ifNewer`。

**Q：我不懂 JSON，能全用界面做吗？**
能。所有字段都有 Studio 界面入口；工程 JSON 只是底层存储，手改是可选的进阶方式。

**Q：想加一个新功能，该怎么写需求？**
见《SetupCraft-功能蓝图与提需求指南.md》——它列了现有能力边界、扩展点和"需求描述模板"，按模板写能让需求更快落地。

---

> 本文随功能更新同步维护。发现描述与代码不符，以代码与 `sc params` / `sc schema` 输出为准，并欢迎提 issue 修正文档。
