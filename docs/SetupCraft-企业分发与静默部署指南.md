# SetupCraft 企业分发与静默部署指南（v1.2）

> 面向企业 IT / 桌面运维：如何把 SetupCraft 产出的安装包通过 GPO、SCCM/ConfigMgr、Intune 等集中分发平台静默部署到大量终端。
> 适用产物：`setup.exe`（自有静默约定）与 `setup.msi`（v1.2.3 起的 A′ 企业分发外壳，推荐给集中分发平台）。
> 前置：详细功能见《SetupCraft-从零上手与功能全解.md》；方案论证见《MSI-MSIX-输出方案调研.md》。

---

## 0. 先选对产物：setup.exe 还是 setup.msi

| 产物 | 静默参数 | 适用场景 | 说明 |
|---|---|---|---|
| `setup.exe` | `/S /D=路径 /LOG=... /LANG=...` | 脚本批处理、早期部署工具、无需 MSI 管理的场景 | 自有静默约定，零额外依赖 |
| `setup.msi` ✅ 推荐 | MSI 标准 PUBLIC PROPERTIES（`INSTALLDIR=` 等） | **GPO / SCCM / Intune / WSUS 等以 MSI 为一等公民的平台** | A′ 哑外壳：MSI 负责提权与 ARP 可见，真正的安装仍由内嵌 setup.exe 完成 |

**一句话**：能被企业集中分发平台"看得见、管得了"的是 `.msi`；所以走集中分发一律用 `setup.msi`，仅在纯脚本场景用 `setup.exe`。

### A′ 模式的能力边界（务必先读）

`setup.msi` 是"哑外壳 + 单延迟自定义动作调 setup.exe 静默模式"，因此：

- ✅ **MSI 能做的**：静默安装/卸载、 PUBLIC PROPERTIES 透传、ARP（添加/删除程序）可见、UAC 提权、标准退出码、企业平台的标准分发与上报。
- ❌ **MSI 做不到的**：组件级管理（GPO 按 Feature 修装）、MSI 原生 repair/modify、MSI 事务回滚内层安装（内层由 SetupCraft 自有 Journal 负责）。
- 这是 v1.2 的有意取舍。若将来需要组件级管理，走路线 B（PlanCompiler 直接发射 MSI 表）——见《MSI-MSIX-输出方案调研.md》§5/§9。

---

## 1. 出包：同时产出 setup.exe + setup.msi

### 1.1 CLI

```bat
:: 一条命令同时产出 setup.exe 与 setup.msi（需本机装 WiX v4 CLI）
sc build app\setupcraft.json -o C:\dist --msi
:: 产物：
::   C:\dist\setup.exe
::   C:\dist\setup.msi
::   C:\dist\_build\build-report.txt      （审计，含 MSI 段落与 UpgradeCode）
::   C:\dist\_msi\setup-a-prime.wxs       （生成的 WiX 源，便于审计/复现）
```

`--msi` 失败（如未装 wix）只记 Warning，**不影响 setup.exe 主产物**——MSI 是增强，不是主产物。

### 1.2 MCP（给 AI / 自动化流水线）

`project.build` 工具加 `msi: true`：

```json
{ "path": "C:\\app\\setupcraft.json", "outputDir": "C:\\dist", "msi": true }
```

### 1.3 UpgradeCode（升级稳定标识）

MSI 的 UpgradeCode 由 `AppName|Publisher` 确定性生成（MD5，同工程恒定），保证：

- 同一产品多次出包 UpgradeCode 不变 → 企业平台能识别为"同一产品的升级/重装"。
- 改 AppName 或 Publisher → UpgradeCode 变 → 视为不同产品。

升级策略：新版 `setup.msi` 安装时，`MajorUpgrade` 会先卸旧版外壳再装新版（详见《MSI-MSIX-输出方案调研.md》§4 对双重事务的说明）。

---

## 2. 静默参数规范

### 2.1 setup.msi（推荐）

标准 `msiexec` 语法，PUBLIC PROPERTIES 全部 `Secure=yes`，可在提权后的执行序列里生效：

```bat
msiexec /i setup.msi /qn /norestart INSTALLDIR="C:\Program Files\MyApp" /L*v C:\logs\install.log
```

| PUBLIC PROPERTY | 含义 | 映射到 setup.exe 参数 | 默认 |
|---|---|---|---|
| `INSTALLDIR` | 安装目录 | `/D=` | MSI 默认目录（`ProgramFilesFolder\ScInstall`） |
| `SETUPCRAFTLOG` | 安装器自身日志路径 | `/LOG=` | 空（用 bootstrap 默认日志） |
| `SETUPCRAFTLANG` | 界面语言 | `/LANG=` | 空（跟随系统/工程默认） |

示例（指定日志与语言）：

```bat
msiexec /i setup.msi /qn /norestart ^
  INSTALLDIR="C:\Program Files\MyApp" ^
  SETUPCRAFTLOG="C:\logs\myapp-install.log" ^
  SETUPCRAFTLANG="zh-CN" ^
  /L*v C:\logs\msi-wrapper.log
```

> 说明：`/L*v` 是 **msiexec 自己**的 MSI 外壳日志；`SETUPCRAFTLOG` 是**内嵌 setup.exe** 的安装日志——两者都保留，排障时先看 MSI 日志确认外壳成功，再看安装器日志确认业务安装。

### 2.2 重启策略（MSI 标准 REBOOT）

| 需求 | msiexec 参数 |
|---|---|
| 安装后不自动重启（企业平台常用，交由维护窗口统一重启） | `/norestart` 或 `REBOOT=ReallySuppress` |
| 允许按需重启 | 不带 `/norestart`（安装器返回 3010 时 MSI 调度重启） |
| 强制重启 | `REBOOT=Force` |

退出码（msiexec 与 setup.exe 一致）：

| 退出码 | 含义 |
|---|---|
| 0 | 成功 |
| 3010 | 成功但需要重启 |
| 1602 | 用户取消 |
| 1618 | 另一个安装正在进行 |
| 1603 | 一般失败 |

> 企业平台通常把 0 和 3010 都判为"成功"（3010 额外触发重启合规流程）；1602/1618 可配置重试，1603 视为失败并告警。

### 2.3 setup.exe（纯脚本场景）

```bat
setup.exe /S /D="C:\Program Files\MyApp" /LOG="C:\logs\install.log" /LANG="zh-CN"
```

| 参数 | 含义 |
|---|---|
| `/S`（或 `-s`、`--silent`） | 静默安装 |
| `/D=路径` | 安装目录 |
| `/LOG=路径` | 安装日志 |
| `/LANG=代码` | 界面语言（zh-CN / en） |
| `/Set:NAME=VALUE` | 覆盖工程变量（可重复） |

> ⚠️ 路径含空格时必须给**整个参数**加引号（`/D="C:\Program Files\MyApp"`），不能只包路径；这是历史踩坑点（见《交接文档》v1.1 第二轮）。

### 2.4 工程变量覆盖（SETVAR*）

`setup.msi` 支持把 msiexec 传入的变量值透传给内嵌安装器（用于"同一包不同客户配置"）：

```bat
msiexec /i setup.msi /qn SETVAR1="LicenseKey=ABC123" SETVAR2="ServerHost=srv01"
```

`SETVAR1..SETVAR8` 逐一映射到 setup.exe 的 `/Set:` 参数。该能力目前由 `MsiPackageBuilder.Options.VariableOverrideCount` 控制（默认 0=不生成），CLI/MCP 暂未暴露开关——需要时在构建链里设置该字段即可。

---

## 3. GPO（Group Policy）分发

> Group Policy Software Installation 只认 `.msi`，用 `setup.msi`。

1. **准备共享**：把 `setup.msi` 放到域内 UNC 共享，如 `\\corp\software\MyApp\setup.msi`，确保域计算机有读取权限（`Domain Computers`）。
2. **建 GPO**：组策略管理 → 新建 GPO（如"部署 MyApp"）→ 编辑。
3. **指派包**：计算机配置 → 策略 → 软件设置 → 软件安装 → 新建 → 数据包 → 填 UNC 路径 → 部署方式选**"指派"（Assigned）**。
   - 指派：计算机启动/用户登录时自动安装（推荐）；发布：用户从"添加/删除程序"手动装。
4. **静默参数**：GPO 软件安装默认静默（`/qn`）。若需 `INSTALLDIR`，在包的"属性 → 部署 → 参数"里填 PUBLIC PROPERTIES（GPO 的 MSI 参数窗口接受 `INSTALLDIR="C:\..."`）。
5. **链接 GPO** 到目标 OU，等待组策略刷新（`gpupdate /force` 或重启）。
6. **验证**：目标机 `appwiz.cpl` 应见 MyApp；`C:\logs\install.log`（若设了 SETUPCRAFTLOG）应有安装记录。

---

## 4. SCCM / ConfigMgr 分发

1. **建应用程序**：软件库 → 应用程序 → 新建，选"Windows 安装程序（*.msi）"导入 `setup.msi`（SCCM 会自动读取 ProductCode/UpgradeCode）。
2. **安装命令**：SCCM 自动生成的 `msiexec /i "setup.msi" /qn` 可直接用。需要自定义目录时在"安装程序"选项卡的命令里加：
   ```
   msiexec /i "setup.msi" /qn /norestart INSTALLDIR="C:\Program Files\MyApp" SETUPCRAFTLOG="C:\logs\install.log"
   ```
3. **检测规则**：用 MSI 的 GUID 检测（SCCM 导入 MSI 时自动生成），或用注册表 `HKLM\Software\OODD\SetupCraft\<AppName>\Installed = 1`。
4. **检测卸载**：```
   msiexec /x "{ProductCode}" /qn /norestart
   ```
   （ProductCode 见 `build-report.txt` 或 MSI 属性；UpgradeCode 与 ProductCode 不同，卸载用 ProductCode。）
5. **部署类型** → 分发到设备集合 → 监视部署状态（SCCM 依据退出码 0/3010 判成功）。

---

## 5. Intune（Microsoft Endpoint Manager）分发

> Intune 的 Win32 应用需把 MSI 包成 `.intunewin`，用 install/uninstall 命令控制。

1. **打包**：用 Microsoft Intune Win32 App Packaging Tool：
   ```
   IntuneWinAppUtil.exe -c C:\dist -s setup.msi -o C:\intunewin -q
   ```
   （`-c` 源目录只放 `setup.msi`，避免带 `_build`/`_msi` 子目录。）
2. **新建应用**：Intune → 应用 → Windows → 添加 → 应用类型选"Win32" → 上传 `.intunewin`。
3. **安装命令**：
   ```
   msiexec /i "setup.msi" /qn /norestart INSTALLDIR="C:\Program Files\MyApp"
   ```
4. **卸载命令**：
   ```
   msiexec /x "{ProductCode}" /qn /norestart
   ```
5. **检测规则**：选"手动配置"→ 注册表：`HKLM\SOFTWARE\OODD\SetupCraft\<AppName>`，值名 `Installed`，值 `1`。
6. **返回码**：Intune 默认把 0 和 3010 判成功；确认"重启行为"策略与 `/norestart` 一致（建议配维护窗口统一重启）。
7. **分配**到用户/设备组。

---

## 6. 卸载

| 方式 | 命令 |
|---|---|
| MSI 标准 | `msiexec /x "{ProductCode}" /qn /norestart` |
| 通过 UpgradeCode 找已装版本 | PowerShell: `Get-CimInstance Win32_Product \| ? UpgradeCode -eq '{...}'`（仅排障用，Win32_Product 触发 MSI 修复，勿在大规模脚本用） |
| setup.exe 自带卸载器 | `uninstall.exe /S <安装目录>`（静默；非集中分发的兜底） |

卸载后残留检查：目标目录应清空、卸载器与其依赖 DLL 应被延迟自删（中文路径已修复，见《交接文档》v1.1 第二轮）、ARP 条目消失。

---

## 7. 故障排查 SOP

| 现象 | 先看 | 常见原因 |
|---|---|---|
| MSI 安装退出 1619 | MSI 外壳日志 `/L*v` | 系统有挂起重启 / 同 UpgradeCode 产品已装且版本冲突 |
| MSI 安装退出 1603 | MSI 日志 + SETUPCRAFTLOG 日志 | 内层 setup.exe 失败（权限/磁盘/占用），或 wix 打包时 Binary 路径失效 |
| 装完 ARP 看不到 | 注册表 `HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall` | perMachine 未提权导致写入失败（确认平台以系统权限安装） |
| 提示"另一个安装正在进行" | 退出码 1618 | 单实例互斥；等前一个装完或清理互斥 |
| 装完要重启但没提示 | 重启策略参数 | 平台传了 `/norestart` 或 `REBOOT=ReallySuppress`；检查维护窗口策略 |
| 路径含空格装到错误目录 | 安装日志的 `dirOverride` | `/D=` 或 `INSTALLDIR=` 没给整个参数加引号 |
| `sc build --msi` 报 MSI Warning | `_build\build-report.txt` 的 MSI 段落 | 本机缺 WiX v4 CLI（`dotnet tool install -g wix`），或 setup.exe 未生成（占位包） |

**日志分工**：
- `/L*v <msi.log>`：MSI 外壳（提权、CA 调度、退出码）——排"装不上"。
- `SETUPCRAFTLOG=<app.log>`：内嵌安装器（文件/注册表/服务各步骤）——排"装错/装漏"。
- `_build\build-report.txt`：出包期审计（MSI 段落、UpgradeCode）——排"包没打对"。

---

## 8. 已知限制与后续

- **组件级管理缺失**（A′ 边界）：GPO/SCCM 无法按 Feature 修装；需路线 B。
- **MSI 原生 repair/modify 不支持**：当前 repair 依赖重装。
- **退出码 3010 精细行为**（CA 返回 3010 → MSI 重启调度）尚待干净提权 VM 真机复核；当前会话 msiexec 不稳定（同 v1.1 S07/S08 环境限制）。
- **签名信任链**（v1.2.5）：双签名/SHA256/时间戳/杀软白名单提交尚在规划；当前方案见《杀软误报与签名发布指引.md》。
