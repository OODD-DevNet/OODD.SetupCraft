# 编译、测试、同步与维护

## 1. 工程与测试工程

- 解决方案：`SetupCraft.slnx`；工作区不是 git 仓库，用文件时间戳与 `docs/交接文档.md` 判断状态。
- 测试：`tests/Sc.Tests/Sc.Tests.csproj`（`net48`，xUnit + Sta.Run 包装 WPF STA 测试）。
- 当前基线（U28 后）：**568/568 通过**。新增测试类请看 `U27UiPolishTests`、`U28KeyboardFocusTests`。

## 2. 可靠命令写法（防假绿）

```bat
cd /d g:\OpenSoft\OODD.SetupCraft
dotnet build src\Sc.Studio\Sc.Studio.csproj -v q > %TEMP%\b.log 2>&1 && echo BUILD_OK || echo BUILD_FAIL
dotnet test tests\Sc.Tests\Sc.Tests.csproj --no-restore > %TEMP%\t.log 2>&1 && echo TESTS_OK || echo TESTS_FAIL
```

禁止：`cmd /c "A & echo %ERRORLEVEL% & B"`——`%ERRORLEVEL%` 解析期展开，会假绿。

测试后读汇总：`Get-Content $env:TEMP\t.log | Select-Object -Last 4`。

## 3. 改动后的验证矩阵

| 改动范围 | 必做 |
|---|---|
| Studio UI（面板/对话框/工具箱） | Studio build + Sc.Tests + Release build + `_sync_studio.ps1` |
| `Sc.Core` 模型/序列化 | 全 solutions build + Sc.Tests + 用新工程 JSON 往返验证 |
| `StudioBuildService` / 出包语义 | 全测试 + `sc validate/build/inspect/verify` + 真机安装 |
| `Sc.Launcher.Wpf`（安装向导） | 全测试 + **重出包** + 真机点按钮验证 |
| `Sc.Uninstaller`（卸载向导） | 全测试 + **重出包** + 真机卸载验证 |
| `Sc.Bootstrap` | 全测试 + 重出包 + 全新安装验证 |
| Lua API 注册表 | `sc lua.api` + Studio API 速查 + Lua 相关单测 |

## 4. Release 与同步

```bat
dotnet build SetupCraft.slnx -c Release -v q
powershell -NoProfile -ExecutionPolicy Bypass -File build\_sync_bootstrap.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File build\_sync_runtime.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File build\_sync_studio.ps1
```

- `_sync_bootstrap.ps1` 同步 bootstrap stub（图标+启动壳来源）。
- `_sync_runtime.ps1` 同步 Launcher Release 的 dll/exe/pdb 到 `cli/runtime`，并刷新 cli 目录的 CLI 程序集（避免 `Sc.Pack.dll` 版本不一致引发 TypeLoadException）。
- `_sync_studio.ps1` 把 Release Studio 产物、用户文档、`docs/skill` 子树同步到 `_studio_package`；用户文档清单在 `build/user-docs.txt`，研发文档不进包。

## 4.5 重出可运行安装包（完整流程）

改了运行时/出包语义、或要把最新 Studio 打进包时，按此顺序（缺一步就出旧包或坏包）：

```bat
cd /d g:\OpenSoft\OODD.SetupCraft
dotnet build SetupCraft.slnx -c Release -v q
powershell -NoProfile -ExecutionPolicy Bypass -File build\_sync_bootstrap.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File build\_sync_runtime.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File build\_sync_studio.ps1
src\Sc.Cli\bin\Release\net48\sc.exe build build\_studio_package\setupcraft.json -o dist --stub src\Sc.Bootstrap\bin\Release\net40\SetupCraft.Bootstrap.exe --runtime build\_studio_package\cli\runtime --force
powershell -NoProfile -ExecutionPolicy Bypass -File build\verify-release.ps1 -Exe dist\setup.exe
```

验收标志：`构建成功：3 页 / 7 步骤 / 6 区段`、报告写「品牌图标/内置图标写入 PE」、`verify-release` 输出 `ICON_COUNT=2` + `INSTALL_RC=0` + `VERIFY_RELEASE=PASS`，最后写回 `dist/release-check.txt` 的新 SHA/大小。若报告出现「内置默认图标」且包体异常膨胀，八成是 `--stub` 传错（见 `08` #13）。

只改 Studio UI、不进包时，做到第 4 节 `_sync_studio.ps1` 即可，主包 SHA 不变；但要让用户用到新 UI 仍需按 4.5 重出包。

## 5. 文档维护

- `docs/SetupCraft-从零上手与功能全解.md`：面向用户的完整说明书（九章）。
- `docs/交接文档.md`：开发交接、阶段状态、已知坑。
- `docs/待办事项.md`：U 系列批次完成记录与测试数。
- 每次改动后更新交接文档和待办记录；若改了用户可见行为，同步更新用户文档。
- `docs/*.md` 可能被 `.gitignore`；本仓库本地文档不入库，但维护习惯保留。

## 6. 常见构建故障

| 症状 | 处理 |
|---|---|
| MSB3026/MSB3027 文件被占用 | 关闭运行中的 Studio；`taskkill /f /im SetupCraft.Studio.exe` |
| CS2012 VBCSCompiler 锁 DLL | `taskkill /f /im VBCSCompiler.exe` 后重建 |
| `No precompiled XAML found for MainWindow` | 中断构建残留半成品 Sc.Studio.dll；`dotnet build src/Sc.Studio/Sc.Studio.csproj --no-incremental` 全量重建 |
| 测试大量 UI Timeout | 先查是否改了词表 JSON 导致 JsonLocalizer 崩（先跑 Core.Tests）；再看构建锁 |
| 测试偶发 Lua 墙钟超时 | 非配额语义用例放宽 BudgetMs；配额语义用例保持紧预算 |

## 7. 近期 U 系列状态（交接文档摘要）

- U8-U9：组件完整生命周期 + 页面事件。
- U10：Lua API 宿主语义收口。
- U11-U12：卸载向导事件系统与跨线程 UI 写入修复。
- U13-U15：属性/事件子 Tab、ScriptRef、页面钩子 Lua。
- U16：Lua API 参数速查。
- U17：产物类型下拉 + 默认依赖定位修复。
- U18：事件语义标注 + 对话框动态布局。
- U19：属性列表滚轮保护。
- U20：安装向导 Lua 写 TextBlock 修复（进 RUNTIME，必须重出包）。
- U21：Skill 随包发布（重打 skill.zip，MCP 文档下线）。
- U22：AI 安全工程模板 + Skill 误导项修正。
- U23-U25：批量载荷添加（多选文件夹/混合拖放）、颜色/路径/变量编辑器。
- U26：任务栏品牌图标修复 + 控件属性契约（ControlPropertyCatalog）+ 工程资源库（res:Key）。
- U27：UX 精修——合并添加文件/文件夹、色块、枚举下拉、文本资源、画布右键菜单、缩放手柄。
- U28：属性面板输入焦点保持（快捷键让位 + 焦点守卫 + 防冗余重建）。

## 8. 测试覆盖重点

- `EventDialogLayoutTests`：事件说明与动态布局。
- `ScriptPanelApiReferenceTests`：API 速查来自注册表。
- `ScriptRefTests` / `PageHookScriptRefTests`：脚本引用往返与展开。
- `UninstallEventHostTests`：卸载事件、跨线程写入、非阻塞派发。
- `PropertyWheelGuardTests`：滚轮保护。
- `WizardUiPropTests`：安装向导 UI 属性写入（含 TextBlock）。
- `BuildArtifactKindTests`：产物类型映射与默认依赖定位。
- `ResourceAndControlContractTests`：图片属性按控件过滤、资源引用出包展开、图标加载。
- `U27UiPolishTests`：枚举 Choices、文本资源、角手柄容差、色块。
- `U28KeyboardFocusTests`：输入控件焦点识别（快捷键让位的防线）。
