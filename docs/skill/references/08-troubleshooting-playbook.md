# 排错手册（症状 → 根因 → 动作）

## 1. 只输出 setup.pkg，没有 setup.exe

- 根因：bootstrap stub 或 runtime 未找到，产物降级为不可运行容器。
- 先分清两个组件是什么（新版本 Studio 的提示已用白话解释，不再只甩术语）：
  - **启动引导程序** = `SetupCraft.Bootstrap.exe`：双击 setup.exe 时负责启动安装的壳，决定安装包文件图标。
  - **安装器程序目录** = `runtime\`（内含 `SetupCraft.exe`）：真正显示安装向导、执行安装动作的程序。
  - 两者缺一不可；`setup.pkg` 只是数据包，**不能双击安装**，不要当安装包交付。
- 检查：`sc status`；Studio 产物类型是否选了「数据容器」（选错会显式只出 pkg，不算降级）。
- 解决（任选）：
  - 从安装包装的 Studio：用**完整安装包**重装 Studio，安装目录下 `SetupCraft.Bootstrap.exe` 与 `runtime\` 会自动就位；
  - 开发者/绿色版：编译 `Sc.Bootstrap` 与 `Sc.Launcher.Wpf` 两工程，把产物放到 Studio 主程序同目录；
  - CLI：`sc build ... --stub <SetupCraft.Bootstrap.exe 路径> --runtime <含 SetupCraft.exe 的目录>` 显式指定。
- 若提示仍看不懂：这是 U30 前的旧版提示，升级到新包即可看到「怎么办」分步指引。
- 旧版 Studio 默认依赖定位只查 Debug，从 Release Studio / `_studio_package/cli` 启动必失配；现版本已对齐 CLI 多候选解析（发布布局同目录 → Release → Debug）。

## 2. 点按钮直接翻页，页面没变化

- 根因：按钮 `variant` 是 `next/back/finish`，点击触发导航；Lua 写入结果被立刻翻页掩盖。
- 动作：纯测试按钮把 `variant` 改成空字符串；保留单独的「下一步」按钮。

## 3. Lua 点了没任何变化

按序排查：

1. `componentId` 是否写对：用 `GetArg('componentId')` 打日志，确认是元素 Id 而不是类型名。
2. `prop` 是否在白名单：`Text/IsEnabled/IsVisible/Left/Top/Width/Height/ToolTip/IsChecked/Value`。
3. 写的是否是 `ScTextBlock`：旧 RUNTIME 的 `ApplyUiProp` 漏了 TextBlock 分支；重出包（U20 已修）。
4. 事件是否绑定：页面元素 `events` 数组里要有对应 `interacted`；事件名大小写不敏感但必须拼对。
5. 脚本是否有错：在 Studio「Lua 脚本」页用试运行，或在事件内容里加 `Log('到达点 A')`。
6. 是否用了 `scriptRef` 且引用名对不上：CLI 与 Studio 都会展开，确认 `scripts[].name` 与 `scriptRef` 一致；不放心就 `content` 同时填源码。

## 4. 引用脚本不执行

- **当前 CLI 与 Studio 出包都会在 `StudioBuildService.ExpandScriptRefs` 里把 `EventAction.scriptRef` / `PageHook.scriptRef` 展开为内容**（两者共用 `StudioBuildService.Build`），运行时只读展开后的内容。旧文档说「CLI 不展开」已过时。
- 工程 JSON 保留 `scriptRef` 引用关系，运行时读出包副本里的展开内容；这样脚本改一次，所有引用事件自动同步。
- 若遇到不执行：确认 `scripts[].name` 与 `scriptRef` 拼写完全一致（大小写不敏感），且脚本确实非空；仍不放心可 `scriptRef` 与 `content` 双填同一份源码，跨入口/跨版本都可读可验。

## 5. 颜色改不了

- `UiSetProp` 白名单不含 `Foreground/Background/BorderBrush/FontSize`。
- 需要动态颜色只能新增运行时 API（如 `UiSetColor`），当前无内置方案。

## 6. 属性列表滚动时误改值 / 画布选中态抖动

- 根因：滚轮被未聚焦的 `NumberBox` / `ComboBox` 吃掉，误改属性 → 命令 → 画布重绘。
- 已修：`NumberBox` 仅聚焦响应滚轮；属性 ScrollViewer 拦截未聚焦 ComboBox 滚轮改为滚动列表。
- 用户操作：先点击控件再用滚轮调值。

## 7. 事件名看不懂 / 表单一堆空框

- 已修：Studio 事件下拉与列表显示中文释义；对话框按上下文显隐（无动作只显示引导、Lua 才显示引用脚本、cmd 隐藏引用、回滚框按需显示）。

## 8. 安装中途失败

- 查 `setup-install.log` 的错误码和步骤 Id（见 `07` 的错误码表）。
- 查 Journal 是否可续装；有未提交步骤时按提示选择。
- 常见具体项：
  - 提示已在安装：上一个安装进程仍在。
  - 注册表位置错误：检查 `writeRegistry.view`（registry64/registry32）。
  - 升级覆盖用户配置：检查 `copyFiles.overwrite`。
  - 完成后未启动程序：检查路径、变量展开和文件是否存在。

## 9. 验证假绿

- `cmd /c "A & echo %ERRORLEVEL% & B"` 中 `%ERRORLEVEL%` 是解析期展开，不能判定 `dotnet test`。
- 正确写法：`dotnet test ... > log 2>&1 && echo PASS || echo FAIL`，单条命令只做一次测试。
- 增量编译可能让测试跑旧 DLL；改完被引工程要单独 `dotnet build` 该工程，再 build 测试工程。
- `sc verify` 与实际安装必须走同一条 overlay 路径。

## 10. PowerShell / 编码坑

- PowerShell 5 改 UTF-8 无 BOM 中文文件会乱码；用编辑工具，不用 `Set-Content` 重写中文源码。
- `cmd /c` 里嵌套引号与中文/管道易被吃掉；复杂验证写 `.ps1`，脚本内避免非 ASCII 源码。
- `findstr` 对中文子串偶发假阴性；复核用 `Select-String` 或直接读文件片段。

## 11. 构建被锁 / 半成品

- 运行中的 Studio 锁 DLL：`taskkill /f /im SetupCraft.Studio.exe`（若存在）后重编。
- 中断构建残留半成品 `Sc.Studio.dll`（XAML 未编译）会让构造 MainWindow 的用例报 `No precompiled XAML found`；对策：`dotnet build src/Sc.Studio/Sc.Studio.csproj --no-incremental` 全量重建，不要回滚代码。
- Roslyn 编译服务器偶发锁 DLL（CS2012）：`taskkill /f /im VBCSCompiler.exe` 后重建。

## 12. 旧包没修复

改了 RUNTIME（安装向导/卸载向导）后，用户手上的旧 `setup.exe` 仍内嵌旧代码。必须重新 `sc build ... --force`，并用 `sc inspect/verify` 确认新包。

## 13. 静默安装崩在 MainWindow..ctor（0xE0434352 / FileNotFoundException）

- 症状：`verify-release.ps1` 报 `INSTALL_RC=-532462766`（= 0xE0434352 托管异常），安装日志空、目标目录未创建；Windows 事件日志 `.NET Runtime` 1026 显示 `System.IO.FileNotFoundException 在 SetupCraft.Studio.Shell.MainWindow..ctor()`。
- **首要根因：`sc build --stub` 传错文件**。stub 必须是 `SetupCraft.Bootstrap.exe`；若传成 `SetupCraft.Studio.exe`，生成的包壳/图标错误，launcher 解压后加载错依赖而崩。旁证：构建报告写「内置默认图标」、`ICON_COUNT` 从 2 变 1、包体异常膨胀（如 2.29MB→2.63MB）。
- 动作：用正确参数重出（见 `SKILL.md` 出包参数卡 / `06`）：
  ```bat
  sc.exe build build\_studio_package\setupcraft.json -o dist ^
    --stub src\Sc.Bootstrap\bin\Release\net40\SetupCraft.Bootstrap.exe ^
    --runtime build\_studio_package\cli\runtime --force
  ```
  重出后 `ICON_COUNT=2`、安装 exit 0 才算修好。
- 排查手法：事件日志比安装日志更早暴露真因——`Get-WinEvent -FilterHashtable @{LogName='Application';StartTime=...}` 看 `.NET Runtime` 1026 的异常类型与栈顶。

## 14. 属性面板输入框打字时画布选中消失 / 复制粘贴无效

- 症状：选中控件改属性，在文本框按键后画布选中框消失、属性面板变回空提示；文本框 Ctrl+V/Ctrl+Z 不生效。
- 根因在全局快捷键焦点判定：`MainWindow.OnPreviewKeyDown` 用 `Keyboard.FocusedElement` 优先、`OriginalSource` 兜底双判定，任一在输入控件内即让位；`RestoreFocus` 仅在焦点仍在画布内时恢复；`PropertyPanel.OnCanvasSelection` 选中未变且焦点在表单内时跳过 `BuildProps()`。
- 若复现：先确认焦点是否真在 TextBox，再查这几处守卫是否被绕过；参考 `U28KeyboardFocusTests`。用户操作层面：先点一下输入框再输入。

## 15. 颜色按钮看不到默认色 / 枚举字段要手输 true-false

- 颜色色块是独立 Border（不受 Button hover 覆盖），空值显示「默认」占位，有值显实色。
- 固定枚举（对齐/字体样式/换行/图片拉伸等）是下拉框；bool 属性是勾选框。若看到裸文本框，说明该面板版本旧，需重出包/更新 Studio。
- 按钮动作/组合框用途用语义下拉（中文标签），不再是裸「变体」文本框。

## 16. 图标数不对 / 任务栏仍显示默认图标

- `ICON_COUNT`（`verify-release.ps1`）应为 2；为 1 多半是 stub 传错（见 #13）或图标未写入 PE。
- 安装包图标来自 `--stub` 的 PE 资源；任务栏图标由安装后 Launcher 从 `setup.exe` 提取（旧缺陷是 WizardWindow 强制覆盖为内嵌默认图标，已修）。两者独立，文件图标对不代表任务栏对，反之亦然。

## 18. 向导能走完、但没拷贝进度页、点「完成」没反应（末页只有 finish 按钮）

- 现象：welcome→license→confirm→finish 一路能翻到完成页，但从未出现拷贝文件进度；点「完成」毫无反应，程序没装上。静默 `/S` 却能正常安装（退出码 0、文件全落盘）——说明是交互触发链路问题，与工程 payload/actions 无关。
- 根因（产品机制）：SetupCraft **没有「安装」专用按钮 variant**，安装只在「点击最后一页的 Next」时触发（`SetupRuntime.OnNext()` → `IsLastPage` → `StartInstall/StartInstallAsync`，`src/Sc.Launcher.Wpf/SetupRuntime.cs:672-698`）。若最后一页是只含 `variant=finish` 按钮的 finish 页：
  - confirm 页的 next 因「不是末页」只翻页（`SetupRuntime.cs:686`）→ 安装没触发；
  - finishBtn 绑 `FinishCommand` → `Finish()` 原本在 Phase=Wizard 时直接 return、也不关窗（`SetupRuntime.cs:734-738`）→ 表现为「点完成没反应」；
  - Phase 没变成 Installing → 宿主进度 UI 不显示（`WizardWindow.ApplyPhase`, `WizardWindow.cs:224-248`）→ 没有拷贝进度页。
  - 致命组合：finish 页有 `variant=finish` 按钮 → `HasDesignNavigation` 判为 true（`WizardWindow.cs:416-423`）→ 宿主兜底 next 条也被隐藏，末页再无 next 入口。
- **正确解法（U32，推荐）**：用 `variant=install` 的按钮作为安装触发点。在确认页放一个按钮、按钮动作选「立即安装（装完继续后面页）」（Variant=`install`）；点它立即安装，**装成功后自动继续走后面的自定义页**（配置页/完成页），最后末页的 `finish` 按钮只退出。这支持"装完还要引导用户手动配置"的场景。流程示例：`welcome → license → confirm(installBtn) → post-config → finish`。安装失败则进宿主失败页。引擎实现：`SetupRuntime.TriggerInstallInWizard` + `CompleteInstall` 成功分流（`Context.SetPhase(Wizard)` 回设计页 + `AdvancePage()` 前进一页），异步路径经 UI SynchronizationContext 封送。
- 兼容兜底（U31）：若最后一页只放 `variant=finish` 按钮（无 install 按钮），`SetupRuntime.Finish()` 在 Wizard 末页补触发安装——但这只适合"装完无后续页"的简单场景；有配置需求必须用 U32 的 install variant。静默安装两条路径都不受影响。
- 旧版包规避：让最后一页带一个 `variant=next` 按钮（删掉多余 finish 页、让 confirm 成为末页），装完的成功页由宿主自动生成——同样不支持装后配置页。
- 设计器里设置：选中按钮 → 属性面板「按钮动作 / 能力库」→ 选「立即安装（装完继续后面页）」。`next` 现在明确标注「下一步（末页才安装）」，两者不再混淆。
- 排错判别：先跑 `sc build` + `/S` 静默安装——若静默能装、交互不能装，几乎必是安装触发点配置问题。

## 17. 按文档写的工程「能打包、装完却用不了」——载荷目录层级与空串参数

> 来源：真实用户模板 `setupcraft.json`（appName=若即见消息通知）按文档填写，`sc validate` 除「载荷源不存在」外全过、`sc build` 成功，但装完快捷方式点不开、服务起不来。以下逐条是**文档表述误导或静默降级**导致的坑，与路径是否存在无关。

### 17.1 头号坑：目录型 `payloadSources` 会套一层子目录名

- 现象：`payloadSources` 填了 `E:\...\staging`（整个目录），`copyFiles` 的 `source:"payload"` `target:"{InstallDir}"`。装完主程序落在 `C:\Program Files\XXX\staging\MyApp.exe`，但快捷方式 `target` 和服务 `registerService.imagePath` 写的是 `{InstallDir}\MyApp.exe`（根）→ 快捷方式失效、服务启动失败。
- 根因（源码）：`StudioBuildService.CombinePayloadDir`（`src/Sc.Studio/Project/StudioBuildService.cs:986-1003`）对每个目录源取 `name = Path.GetFileName(src)`，复制成 `stage\<name>\...`，目录名成为包内一级目录；安装期 `PayloadStreamer.Extract` 保留相对路径。只有「无 payloadSources、走 legacy `copyFiles.source` 绝对路径」时才平铺到根（同文件 :1005-1014）——**两种语义不一致，是历史遗留**。
- 修法（二选一）：
  1. 把要落在根的文件/子目录**逐个**写成 `payloadSources`（展开 `staging` 的下一级），保持快捷方式/服务路径 `{InstallDir}\MyApp.exe` 不变；
  2. 或保持整个目录源，把所有 `{InstallDir}\Xxx.exe` 改成 `{InstallDir}\staging\Xxx.exe`。
- 文档同步：`11-ai-template-contract.md` 原写「目录按目录名整体进入包根」易被理解成内容平铺，已改为明确「目录自身作为一层子目录」。

### 17.2 空字符串参数被静默当成 `false`，不是默认值

- `setEnvVar` 的 `machine:""` → 执行器 `action.Arg("machine","false")=="true"` 判为 **用户级**环境变量（非系统级）；`dedupe:""` → 跳过去重，重复安装会让 Path 堆积重复条目。二者都不会报错、校验器也放过（Optional 字段）。
- 想要系统级 + 去重，显式填 `"machine":"true"`、`"dedupe":"true"`。
- 同类：`timeoutMs:""` 的 `run` 动作被解析为 0 = **不限时**（不是 0 秒超时）。脚本若卡住（如 `Stop-Service` 等待）会无限挂起安装，不是快速失败。
- 通识：`PlanAction.Arg` 对空串不做默认值回退（`Sc.Core/Plan/InstallPlan.cs:39-43`），空串原样传执行器；各执行器普遍用 `== "true"` / `int.TryParse` 处理，空串走 false/0 分支。

### 17.3 `run` 动作的 powershell 命令与退出码

- 命令形态 `powershell -NoProfile -Command "..."` 本身可执行（`SplitCommand` 只切出 `powershell`，引号块原样传给 CreateProcess）。
- 坑 ①：JSON 里的 `\"` 只解决 JSON 层转义，PowerShell 仍按自己的规则解析内部双引号；脚本里再嵌引号优先改用单引号或独立 `.ps1` 文件。
- 坑 ②：`successCodes:"0"` 时，脚本里任一命令返回非零即整单回滚失败。若用了 `-ErrorAction SilentlyContinue`，务必在脚本末尾显式 `exit 0`，否则 PowerShell 退出码取决于最后一条命令。
- 坑 ③：脚本内 `Start-Service`/`Stop-Service` 对不存在服务的处理要显式吞错 + `exit 0`，否则会误判安装失败。

### 17.4 `registerService` 失败会整单回滚

- `failureActions:"restart/5000/restart/10000/restart/30000"` 格式正确（按 `/` 切分，`restart` 后数字为延迟毫秒）。
- 真正中止路径：`sc.exe create` 或 `sc.exe failure` 返回非零（服务名冲突、权限不足、imagePath 指向的文件不存在均可能）→ `ActionResult.Fail` → `TransactionRunner` 回滚、安装失败。结合 17.1，imagePath 路径写错是常见诱因。

### 17.5 这些字段「看着可疑但其实无害」，别误改

- `signVerifyAfter:true` + `signCertPath:""`：证书空→整个签名/验签块不执行，纯打包期死配置，不影响安装（未签名只影响 SmartScreen/杀软提示）。
- `upgradeUninstallCommand:""`：空=不启用旧版卸载流程，不生成升级动作，无害；真正会导致「无法安装」的是目标机已装**更高版本**时 `upgradePolicy` 判 `Block`（`InstallVersionPolicy`/`SetupRuntime` 版本门禁）。
- `elevationMode:"requireAdministrator"` + 动作 `requiresElevation:true`：冗余但无害，运行时无逐动作提权，子动作继承安装器管理员令牌。
- `payloadSources` 里同时列了 `C:\Program Files\SetupCraft Studio\uninstall.exe` 和 `Sc.*.dll`：**这是构建器默认要求的卸载器来源**（`StudioBuildService.ResolveDefaultUninstaller` + 子目录 DLL 提升到 payload 根），同名覆盖是设计行为，删掉反而可能让卸载器缺失。

## 19. 装完控制面板显示打包器 logo，不是我设置的 logo

- 现象：用户以为自己设了 logo，装完「程序和功能」列表里却是 SetupCraft 内置图标（通用打包器图标）。
- 图标来源链路（三条独立通道，别混）：
  1. **控制面板列表图标** = 注册表 `...\Uninstall\<id>\DisplayIcon`，自动注册卸载动作写 `{InstallDir}\uninstall.exe`（`auto-registerUninstall`）；它读的是**该 exe 内嵌的 PE 图标资源**，不是某个单独的 logo 字段。
  2. **setup.exe 文件图标** = bootstrap stub 的 PE 资源（见 #13），构建期由 `PeIconWriter` 写工程图标。
  3. **安装向导任务栏图标** = launcher `SetupCraft.exe` 自带的 `AppIcon.ico`，与前两条独立（见 #16）。
- 头号根因：`applicationIcon` **根本没进工程 JSON**。常见情形：在 Studio 界面选了图标但没点保存；或手写 JSON 时漏了 `applicationIcon` 键。此时出包静默回退到 `PeIconWriter.GetDefaultIcon()`（打包器内置图标），控制面板自然显示打包器 logo。真实用户模板 `setupcraft.json` 全文就没有 `applicationIcon` 这个键。
- 次要根因：① `applicationIcon` 指向 PNG 改扩展名的 `.ico`——`PeIconWriter.ParseIcon` 只认真 ICO（头部 reserved=0 / type=1），写入失败且旧版无告警；② 图标路径失效；③ 发布布局下 `ResolveDefaultUninstaller()` 返回 null 时旧版整段图标写入被跳过，用户自己放进 `payloadSources` 的 `uninstall.exe` 也拿不到品牌图标（**已修**：改为按 stage 中是否真有 `uninstall.exe` 判断）。
- 判别/修法：
  1. 打开工程 JSON 搜 `applicationIcon`——**没有这个键就是根因**。在 Studio「工程设置 → 安装包图标」选真正的 `.ico` 文件并保存，确认 JSON 出现 `"applicationIcon": "....ico"` 后重新出包、重装。
  2. 构建日志现在会明确告警「未设置安装包图标……控制面板与 setup.exe 将显示 SetupCraft 默认图标」「不是有效的 .ico 文件」「卸载器图标写入失败」——看到任一条就说明品牌图标没生效。
  3. 重装后若仍是旧图标，清 Windows 图标缓存/重启资源管理器再确认（控制面板会缓存 ARP 图标）。
- 产品侧：`ResolveBrandIconBytes` 统一 setup.exe 与 uninstall.exe 图标来源，空/缺失/非法格式均给告警；`PeIconWriter.ApplyBytes` 返回值纳入校验；发布布局下 payload 自带的卸载器也写品牌图标。

## 20. 许可页看不到按钮 / 卸载向导为什么有系统边框

### 20.1 许可页按钮"不可见"——不是渲染器隐藏，是模板没放

- 根因：内置模板许可页用 `QuickPage(..., withButtons:false)`，本身就没有按钮元素（只有标题/副标题/正文/「我同意」勾选框）。Studio 画布用 `ScBuilder` 忠实渲染工程 JSON，不会凭空补按钮。
- 运行时为什么又有按钮：`WizardWindow.HasDesignNavigation(page)` 判为 false → 显示宿主兜底导航条（纯代码创建，不是 `PageElement`）。兜底条**不在工程 JSON 里，属性面板选不中**，所以样式/位置都改不了——这才是"不可见、没法设置"的真相。
- 修法（已落地）：
  1. **新模板**：Standard/Enterprise 许可页已自带「上一步 / 下一步」设计按钮，开箱即可在属性面板调样式、位置、按钮动作。
  2. **已有工程**：画布空白处右键 →「补齐导航按钮（可编辑）」，自动添加 `back/next` 两个 `PageElement`（页面已有可见导航按钮时不重复添加）。之后就能像其它按钮一样编辑。
  3. 按钮动作：普通翻页选「下一步」（variant=next）；想在当前页立即安装并继续后续配置页选「立即安装（装完继续后面页）」（variant=install）。
  4. 未勾选「我同意」时 next/install 按钮会变灰且点击无效——许可门禁（`LicenseGateBlocking`）通过命令 `CanExecute` 生效，是预期行为，勾选后自动恢复。

### 20.2 卸载向导的系统边框——两套窗口实现未对齐

- 旧版 `UninstallWizardWindow` 从未设置 `WindowStyle`/`AllowsTransparency`/`ResizeMode`，沿用 WPF 默认（系统标题栏 + 可拉伸边框）；安装向导 `WizardWindow` 则显式 `WindowStyle=None + AllowsTransparency=true + ResizeMode=NoResize`，并自带自绘关闭 ×、拖动、Esc、品牌图标。
- 现已对齐：卸载向导同样改为无系统边框 + 圆角卡片，并补齐自绘 × / 拖动 / Esc。关闭语义与原来的系统 × 完全一致——**卸载运行中忽略关闭，其它情况等同"取消"（默认结果 `UserCancelled`，绝不删文件/状态文件）**；完成页的「关闭」按钮照常可用。
- 验证：`build/verify-icon-wizard.ps1` 真机断言窗口可见且关闭后文件保留（PASS）。

## 21. `payloadExclude` 带目录规则无效 / 构建报告谎报图标已写入 / 许可页叠字（GeekDesk 2026-12-08 反馈）

- **带目录 glob 对深层文件失效（真 bug）**：`CopyTree` 递归时 `srcDir` 逐层变深，传给 `GlobFilter.Include` 的 `rel` 只剩当前层 basename——`runtimes/linux-x64/native/libSkiaSharp.dll` 到第 4 层变成 `libSkiaSharp.dll`，`runtimes/linux-x64/**` 这类规则永远匹配不上，只有 `*.pdb` 这种纯 basename 规则生效。后果：跨平台原生库/PDB 全被打进包（GeekDesk 285MB vs 应有 40MB）。**已修**：`rel` 始终相对 payloadSource 根（新增 5 参 `CopyTree(rootDir,srcDir,...)`）。配置 `payloadExclude` 时按相对 payloadSources 根的完整路径写（`runtimes/linux-x64/**`、`**/obj/**`），与字段字典一致。
- **构建报告"安装包图标：…（写入 PE 资源）"不可信（旧版）**：`applicationIcon` 空/路径失效/PNG 伪装 .ico 时旧版报告仍写死"已写入"，控制台告警也缺。**现已统一**：报告图标行走 `ResolveBrandIconBytes` 真实解析，回退时明确写告警 + "回退内置默认图标"；报告文件在 `dist/_build/build-report.txt`（不是 dist 根）。看到"未设置安装包图标"告警就是没生效，去 Studio「工程设置 → 安装包图标」选真 ICO 并保存。
- **许可页"我我阅读并同意许可协议"叠字**：内置模板旧版同时放 `Label("我已阅读…",x=60)` 与 `Check("accept")` 自带 `Text="我同意"`（x=40,w=300），两串文字在 x≈60 重叠。**已修**：只留一个带完整文案的 CheckBox。若用户工程仍有叠字，检查许可页是否有独立 Label 与 CheckBox 文案坐标重合——删掉 Label 或把 CheckBox 的 `Text` 设为完整文案即可。

## 22. 按钮"飘在白色卡片外"——兜底导航条的判定口径（GeekDesk 2026-12-08 复核）

- **现象**：向导某页看到"上一步 / 取消 / 下一步"三个按钮浮在白色设计卡片下方（窗口底部），设计器里选不中、改不了样式/位置。
- **根因**：`WizardWindow` 的 root Grid 第 4 行有一个**宿主兜底导航条**（`_bar`，纯代码创建，不是 `PageElement`）。判定逻辑：`HasDesignNavigation(page)` 只要发现该页有任一**可见**的 `variant∈{next,back,cancel,finish,install}` 设计按钮，就 `Visibility.Collapsed` 隐藏兜底条；否则 Visible。设计卡片在 root 第 1 行（`_pageHost`），兜底条在第 4 行（进度条/状态文案之后），所以一旦触发就"飘在白板外"。
- **排障**：用 Python 或 Studio 画布逐页列出 `elements[].variant/visible`，只要某页 `variant` 命中上述 5 种且 `visible:true` 即为有设计导航；GeekDesk 曾因**许可页缺按钮**（welcome/confirm/finish 都有）触发兜底条，且该页还残留叠字 Label。
- **修复**：给该页补可编辑的 `back/next` 按钮（Studio 右键 →「补齐导航按钮（可编辑）」，或直接在 JSON 加 `ScButton variant=back/next visible=true`）。**兜底条不是 bug，是缺设计按钮时的兜底**；补完即消失，无需改运行时。
- **注意**：`variant=next` 在末页按 `OnNext()` 会触发安装（不需要显式 install 按钮）；只有想"提前安装再继续配置页"才用 `variant=install`。`finish` 绑定 `FinishCommand`（末页才安装/关窗），都不是飘按钮的根因。

## 23. 安装时机：必须先选组件再安装——`install` 按钮要放在组件页（2026-12-08 打包器/GeekDesk 双工程）

- **业务流程**：欢迎 → 许可 → 确认（`next`）→ **选择组件** → 点「立即安装」（`install`）→ 安装 → 完成/配置页。**组件选择必须在安装之前**，否则用户勾选的组件根本影响不到已经执行完的安装。
- **错误做法（本轮踩过）**：把 confirm 页按钮改成 `variant=install` → 点完当场安装，装完才走到自动插入的 `components` 页，组件勾选变成"装完后才知道选了啥"的无意义操作。
- **正解**：confirm 页保持 `variant=next`（进入组件页）；**自动生成的组件页 `BuildComponentSelectionPage` 的前进按钮用 `variant=install`**（文案「立即安装」）。运行时 `TriggerInstallInWizard()` 不判断末页：立即按当前 `SelectedComponents` 编译并安装，装完 `CurrentPageIndex < Pages.Count-1` 时回 Wizard 继续后续页（finish）。已更新 `WizardFixTests.ComponentPage_HasInlineBackInstall`。
- **按钮动作只看 `variant` 不看 `text`**：`next` 只翻页（末页时由 `OnNext()` 兼容旧工程触发安装）；`install` 任意页立即安装；`finish` 末页关窗/完成。
- **验包**：改了 `StudioBuildService`（生成 PAGES 的代码）必须重编 `Sc.Studio` + `Sc.Cli`，`_sync_studio.ps1` 同步到 `build/_studio_package/cli`。⚠️ 系统安装目录 `C:\Program Files\SetupCraft Studio\cli` 可能拒绝覆盖（`Access is denied`）→ 直接用暂存目录 `build/_studio_package/cli/sc.exe` 出包，别用系统 CLI（它带旧 Studio.exe，会把组件页生成回 `next`）。出包后从 `setup.exe` 解 `PAGES` 段核对：confirm 页无 install、components 页有 install。

## 24. 中途装完点 finish 又弹「安装完成」页（2026-12-08 用户截图）

- **现象**：组件页「立即安装」→ 安装成功 → 回 Wizard 到 finish 页 → 点「完成」又冒出宿主「安装完成」页，底部还多一条「上一步/取消/完成」兜底导航条。
- **根因**：中途安装成功走 `CompleteInstall` 的 `continueWizard` 分支（`Context.SetPhase(Wizard)` + `AdvancePage()`），`_installDoneInWizard=true` 但 Phase 仍是 Wizard；设计页 finish 按钮绑 `FinishCommand` → `SetupRuntime.Finish()`，旧代码对 `_installDoneInWizard` 仍调 `ShowCompletion()`（→ Phase=Succeeded）→ `WizardWindow.ApplyPhase()` 渲染第二完成页 + 兜底条。
- **修复**：`SetupRuntime` 加 `CloseRequested` 事件，`Finish()` 在 `_installDoneInWizard` 时优先触发它，有订阅者就不再 `ShowCompletion()`；无订阅者（headless/无 UI 宿主）回落原完成态保持测试语义。`WizardWindow` 订阅后 `Dispatcher.BeginInvoke` 直接 `Close()`，**别调 `FinishAndClose()`**（会再次进 `rt.Finish()` 形成递归）。
- **回归**：`WizardFixTests.Finish_AfterMidwayInstall_RequestsClose_NotSecondCompletionPage` 断言有订阅者时 closeCount==1 且 Phase 保持 Wizard；既有 `InstallVariant_TriggersInstallThenContinuesToLaterPages` 无订阅者仍断言 Succeeded。
- **部署**：改的是 `Sc.Launcher.Wpf`（落在 RUNTIME 区段），重编后必须跑 `_sync_runtime.ps1` 同步到 `build/_studio_package/cli/runtime` 再重出包。反假绿：从 `setup.exe` 解 `RUNTIME` 段取 `SetupCraft.exe` 算 SHA-256，与 `cli/runtime/SetupCraft.exe` 比对（同版本才算带上修复）；仅跑 `sc verify` 只证明完整性、不证明代码是新的。
