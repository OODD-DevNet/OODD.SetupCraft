# SetupCraft Studio

可视化 Windows 安装包设计器 + 命令行出包工具。用拖拽方式设计安装向导页面，导出为**单文件 `setup.exe`**；运行时原生支持组件选择、增量修改安装、卸载、Lua 事件脚本与 MCP 服务端。

- 仓库：<https://github.com/OODD-DevNet/OODD.SetupCraft>
- 当前版本：**0.1.1**（Release）
- 许可证：**Apache License 2.0**（见根目录 [LICENSE](LICENSE)）

---

## 1. 它解决什么问题

传统安装包的制作门槛高：要么写 MSI/XML，要么用大型商业工具。SetupCraft 把「安装向导」抽象成一份工程 JSON，提供 Studio 图形设计器编辑它，再由 CLI 把工程编译成一个自包含的 `setup.exe`。最终用户看到的是正常安装向导；开发者得到的是可版本化、可脚本化的纯文本工程。

典型流程：

```
新建工程 → 设计向导页面（欢迎/许可/确认/组件/完成）→ 配置载荷与动作 → 出包 → 静默或交互安装
```

核心能力：

- **向导设计**：ScButton / ScLabel / ScTextBox / ScCheckBox / ScComboBox / ScCard / 图片等 36 类控件、60+ 属性，拖拽布局、所见即所得。
- **按钮动作**：`next`（翻页，末页兼容安装）、`back`、`install`（任意页立即安装，装完继续后续页）、`finish`、`browse`、`cancel`。
- **组件裁剪**：Feature 定义 → 自动生成组件选择页 → 勾选结果直接裁剪安装动作清单。
- **安装形态**：全新安装、升级、同版本修复、降级策略（upgrade/force/coexist/block）、组件增量修改（Modify）、崩溃续装、快照回滚。
- **卸载**：生成卸载清单与 `uninstall.bat`，支持控制面板「修改/卸载」入口、卸载确认、卸载前后钩子。
- **Lua 事件钩子**：页面进入/离开、安装前后、卸载前后可挂 Lua 脚本（`MoonSharp`）。
- **MCP 服务端**：`OODD.Studio.App.exe --mcp-server` 形态的工具调用（工程结构、校验、JSON、资源）。
- **单文件容器**：自研 SCPK 容器，区段化 `MANIFEST / PAGES / THEME / PAYLOAD / RUNTIME / I18N / SCRIPTS`，附 SHA-256 校验。

---

## 2. 目录结构

| 路径 | 说明 |
|---|---|
| `src/Sc.Core` | 内核：模型、计划、版本策略、本地化、MCP 服务端（零 UI 依赖） |
| `src/Sc.Pack` | SCPK 容器读写、Deflate、SHA-256、PE 图标/版本资源写入 |
| `src/Sc.Install` | 安装会话、快照、续装日志、组件修改协调器、卸载清单 |
| `src/Sc.Scripting` | Lua 脚本引擎（MoonSharp）与沙箱约束 |
| `src/Sc.UI.Abstractions` | UI 无关抽象（控件模型、主题契约） |
| `src/Sc.UI.Wpf` | WPF 控件构建器 `ScBuilder` 与样式 |
| `src/Sc.Launcher.Wpf` | 安装运行时：`SetupRuntime` / `WizardWindow` / 卸载向导 |
| `src/Sc.Studio` | 设计器主程序（工程模型、命令、面板、模板、出包服务） |
| `src/Sc.Cli` | `sc.exe` 命令行（validate / build / verify / inspect） |
| `src/Sc.Bootstrap` | `setup.exe` 原生引导 stub |
| `src/Sc.Uninstaller` | 独立卸载器 `uninstall.exe` |
| `tests/Sc.Tests` | xUnit 回归测试 |
| `build/*.ps1` | 同步、出包、验收与真机验证脚本 |
| `build/_studio_package/` | Studio 自身的出包工程（工程 JSON + CLI + 随包文档） |
| `docs/skill/` | 随包发布的 AI Skill（面向 AI 辅助设计安装包） |
| `samples/` | 示例工程与载荷 |

> 开发过程中产生的调研、设计、待办、交接类文档不在仓库中；仓库只保留代码、构建/验收脚本、用户文档与随包 Skill。

---

## 3. 快速开始

### 3.1 使用安装包（最终用户）

运行 `setup.exe`，依次完成欢迎 → 许可 → 确认 → 选择组件 → 安装 → 完成。静默安装：

```
setup.exe /S /D=C:\Program Files\MyApp /LOG=C:\temp\install.log
```

### 3.2 使用 CLI 出包（开发者）

```bat
sc.exe validate <工程.json>
sc.exe build   <工程.json> -o <输出目录> --force
sc.exe verify  <setup.exe>
sc.exe inspect <setup.exe>
```

`sc build` 支持 `--stub <bootstrap.exe>` 与 `--runtime <目录>` 覆盖默认引导程序与运行时目录。

### 3.3 使用 Studio 设计工程

启动 `net48\SetupCraft.Studio.exe`：新建工程 → 在画布上拖控件 → 右侧属性面板编辑 → 设置载荷源与动作 → 「生成并预览」→ 出包。工程以分布式目录或单文件 `.scpkg` 保存。

---

## 4. 安装包附带的文件（0.1.1）

安装包默认勾选「使用文档」组件，安装后写入 `{InstallDir}\docs\`：

| 文件 | 说明 |
|---|---|
| `SetupCraft-从零上手与功能全解.md` | 新手入门与完整功能导览 |
| `SetupCraft-完整使用文档.md` | Studio/CLI 全字段与操作参考 |
| `SetupCraft-企业分发与静默部署指南.md` | 静默参数、日志、升级策略、企业分发 |
| `工程JSON字段字典.md` | 工程 JSON 全部字段释义 |
| `SetupCraft-Lua-API手册.md` | 事件脚本可用 API |
| `LICENSE` | 本项目的 Apache-2.0 许可证全文 |
| `skill\**` | AI Skill 树（SKILL.md + references/assets），供 AI 辅助设计安装包 |

安装包的许可协议页声明 **Apache License 2.0**，并指向 `docs\LICENSE`。

---

## 5. 二次开发指南

### 5.1 项目引用关系

```
Sc.Core          （无项目引用）
Sc.Pack          （无项目引用）
Sc.UI.Abstractions → Sc.Core
Sc.UI.Wpf          → Sc.Core, Sc.UI.Abstractions
Sc.Scripting       → Sc.Core                + MoonSharp 2.0.0
Sc.Install         → Sc.Core, Sc.Pack
Sc.Launcher.Wpf    → Sc.Core, Sc.Install, Sc.Scripting, Sc.UI.Abstractions, Sc.UI.Wpf
Sc.Studio          → Sc.Core, Sc.UI.Abstractions, Sc.UI.Wpf, Sc.Install, Sc.Scripting, Sc.Pack
Sc.Cli             → Sc.Core, Sc.Scripting, Sc.Studio, Sc.Pack, Sc.Install
Sc.Uninstaller     → Sc.Core, Sc.Scripting, Sc.Install, Sc.UI.Abstractions, Sc.UI.Wpf
```

### 5.2 外部依赖

| 包 | 版本 | 用途 |
|---|---|---|
| `Microsoft.NETFramework.ReferenceAssemblies.net40` | 1.0.3 | net40 编译期引用程序集（PrivateAssets=all） |
| `Microsoft.NETFramework.ReferenceAssemblies.net48` | 1.0.3 | net48 编译期引用程序集（PrivateAssets=all） |
| `MoonSharp` | 2.0.0 | Lua 5.2 兼容解释器（BSD-3-Clause） |

运行时零第三方 UI 依赖；核心层强制零 UI 引用，由 `build/check-core-no-ui.ps1` 校验。

### 5.3 构建与测试

```bat
dotnet build SetupCraft.slnx -c Release
dotnet test  tests/Sc.Tests/Sc.Tests.csproj -c Release
```

目标框架：核心/运行时/UI/卸载器/引导器为 **.NET Framework 4.0**，Studio/CLI/测试为 **.NET Framework 4.8**。语言版本受 `Directory.Build.props` 约束（C# 5），请避免使用本地函数、字符串插值等新语法。

### 5.4 重新出包

```bat
powershell -NoProfile -ExecutionPolicy Bypass -File build\_sync_bootstrap.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File build\_sync_runtime.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File build\_sync_studio.ps1
build\_studio_package\cli\sc.exe build build\_studio_package\setupcraft.json -o dist --force
build\_studio_package\cli\sc.exe verify dist\setup.exe
powershell -NoProfile -ExecutionPolicy Bypass -File build\verify-release.ps1 -Exe dist\setup.exe
```

> `build/_studio_package/setupcraft.json` 的 `payloadSources` 使用本机绝对路径。换机器二次开发时，先按实际目录调整这几条路径（Studio bin、cli、docs、卸载器 bin），再执行出包。系统安装目录下的 CLI 可能持有旧 `SetupCraft.Studio.exe`，**必须用 `build/_studio_package/cli/sc.exe` 出包**，否则会生成错误的组件页。

### 5.5 扩展点

- **新增控件**：在 `Sc.UI.Abstractions` 定义元素类型 → `Sc.UI.Wpf/Builder/ScBuilder.cs` 注册构建器 → `Sc.Studio` 属性面板登记字段 → 更新 `ToolboxManifest`/属性清单。
- **新增动作**：`Sc.Core/Plan` 定义动作模型 → `Sc.Install/InstallSession` 注册执行器 → `Sc.Studio/Panels/ActionParamsDialog` 补参数编辑 UI。
- **新增 Lua API**：`Sc.Scripting` 暴露函数 → `docs/skill` 与 `SetupCraft-Lua-API手册.md` 同步。
- **新增 SCPK 区段**：`Sc.Pack/ScContainer.cs` 声明区段名 → `PackageBuilder` 写入 → `ScContainerReader` 读取。

---

## 6. 版本与许可

- 版本号真源：`Directory.Build.props`（程序集版本）与 `build/_studio_package/setupcraft.json`（安装包 `appVersion` / VERSIONINFO）。发布 0.1.1 时两者必须一致；`build/verify-release.ps1` 会同时校验卸载清单、PE VERSIONINFO 与包内 CLI 一致性。
- 本项目采用 **Apache License 2.0**。第三方依赖（如 MoonSharp）各自保留其原始许可，不因本项目许可而改变。

---

## 7. 已知边界

- 仅面向 Windows（.NET Framework 4.0/4.8）；不提供 Linux/macOS 宿主。
- 单文件包内的 PAYLOAD 为流式目录打包，超大载荷（数 GB）建议分卷或外接分发。
- AI Skill 面向 Claude/CodeBuddy 类助手，需配合 `docs/skill/SKILL.md` 使用；它不是运行时依赖。
- 未做代码签名；企业分发场景请参考随包《SetupCraft-企业分发与静默部署指南.md》配置签名与信誉。
