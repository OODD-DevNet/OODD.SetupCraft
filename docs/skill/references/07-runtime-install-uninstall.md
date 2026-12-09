# 安装/卸载运行时行为

## 1. Bootstrap → Launcher 链路

1. 用户双击 `setup.exe`（尾部 overlay 容器）。
2. `Sc.Bootstrap` stub 释放 `RUNTIME` 等区段到工作目录，拉起 `Sc.Launcher.Wpf`。
3. `SetupRuntime.Load(workDir)` 读取 MANIFEST/PAGES/SCRIPTS，注入变量、命令、Lua 引擎。
4. `WizardWindow.RenderPage()` 用 `ScBuilder` 把 `PageModel` 变成 WPF 控件；`IndexElements` 建立 `id → FrameworkElement` 索引供 Lua UI API 使用。
5. 用户交互触发组件事件 → `SetupRuntime.DispatchElementEvent` → 动作执行。
6. 点 `next/finish` 进入 `PrepareInstall`：变量展开、组件同步、计划裁剪、磁盘预检；事务执行器按 `prepare/install/finalize` 执行并写 Journal。
7. 成功写 COMMIT 和卸载清单；失败逆序回滚并保留 Journal。

## 2. 向导态外观

- 向导态窗口透明，只显示设计画布那张圆角 Card。
- 宿主标题行/进度条/状态行在设计页里；若设计页没放这些元素，运行时外壳默认隐藏，不要误判为「缺进度条」。
- 设计页有 `back/next/cancel` 导航元素时，宿主不再叠加自己的导航按钮（`HasDesignNavigation`）。

## 3. 组件事件在向导中的接线

`ScBuilder.LifecycleEventHook = (evt, el, args) => _runtime.DispatchElementEvent(evt, el, args)`。

`WireComponentEvents` 按绑定存在性挂 WPF 事件：Loaded、Visibility 变化、Unloaded、ButtonBase.Click 等。`interacted` 带 `interactionType=click`。

⚠ 如果按钮同时是 `variant:"next"`，点击会同时触发 Lua 事件和导航；纯测试按钮请用空 variant。

## 4. Lua UI 写入的线程模型

### 安装向导

- `UiGetProp`：同步读取；非 UI 线程用 `Dispatcher.Invoke`。
- `UiSetProp` / `UiSetVisible` / `UiSetEnabled`：非 UI 线程用 `Dispatcher.BeginInvoke` 异步排队。
- 写入失败可能被 `LuaApiRegistry.Safe` 吞掉；关键路径要写 `Log()` 并用界面文本变化验证。
- `ApplyUiProp` 的 `Text` 分支支持 TextBox / PasswordBox / TextBlock / ContentControl（Button/Label）。旧包缺 TextBlock 分支会导致 ScTextBlock 静默无效；U20 已修，必须重出包。

### 卸载向导

- `UninstallEventHost` 是 UI 事件宿主：
  - `_elements` 索引读写加锁；
  - 事件派发只入队，后台单线程串行执行，UI 不阻塞；
  - `WaitForIdle()` 是测试同步点；
  - `UiSetProp` 用 `Dispatcher.BeginInvoke`，`UiGetProp` 用 `Dispatcher.Invoke`；
  - 写入异常显式日志化；
  - 变量回写、TagReader/TagWriter 全部加锁。

## 5. 变量与上下文

- `ScPageContext` 是页面上下文；工程变量通过 `Context.SetVariable/GetVariable` 读写。
- 内置可读：`AppName / AppVersion / Publisher / InstallDir / InstallPath / LicenseText` 等。
- `Binding`：变量 → 控件显示；`WriteVar`：控件变化 → 变量。
- Lua 的 `SetVar` 写入当前 `EventContext.Variables`，派发结束后由宿主回写到 Context。
- `when` 条件在计划编译期读取变量；变量值变化可影响后续动作是否执行。

## 6. 日志与 Journal

- 安装日志：`setup-install.log`，格式 `[时间][级别][步骤Id][错误码] 消息`。
- Journal 目录：`%APPDATA%\OODDStudio\SetupCraft\journals`。
- 有 COMMIT/ROLLBACK/失败标记 → 走全新安装；有已完成步骤但未提交 → 询问续装；Journal 篡改/损坏 → 全新安装。
- 细分错误码：
  - `1001-1006`：Before/After 钩子失败、缺执行器、动作失败、回滚不完整。
  - `1101-1107`：许可未接受、离开钩子阻止、磁盘不足、启动异常、用户取消、版本策略阻止、修复快照失败。
  - `1201-1202`：卸载清单为空、卸载钩子失败。

## 7. 静默安装与退出码

静默参数：`setup.exe /S`。

| 退出码 | 含义 |
|---|---|
| 0 | 成功 |
| 3010 | 成功但需要重启 |
| 1602 | 用户取消 |
| 1618 | 另一个安装正在进行 |
| 1603 | 一般失败 |

`ExitCodes.Resolve()` 优先级：`anotherRunning → cancelled → !success → restartRequired → success`。

## 8. 升级与维护

- `upgradePolicy`：`upgrade`（默认）、`force`、`coexist`、`block`。
- `EnableComponentModify` + `ShowModifyInControlPanel` + 自动注册卸载动作写出 ARP 修改入口；修改请求由 `SetupRuntime.PrepareInstall` 的 `modifyRequested` 分流。
- `ConfirmOnUninstall=true`：QuietUninstallString 不带 `/S`，控制面板卸载走确认框；`/S` 显式静默零回归。
- `enableComponentModify=true` 时写 NoModify=0 + ModifyPath（指向 setup.exe 带 `/Set:__requestModify=true`）。

## 9. 卸载向导

- `uninstallPages` 走同套 PageModel/ScBuilder；事件宿主换成 `Sc.Uninstaller.UninstallEventHost`。
- 卸载页示例：`samples/LuaUiDemo/setupcraft.json` 的 `ui-demo` 页，演示写入/回读、隐藏/禁用、慢脚本不阻塞 UI。
- 卸载钩子：`on_before_uninstall / on_after_uninstall`；页面钩子同样支持 `pageEntered/pageLeft`。
- 卸载动作与清理：`afterUninstall` 全局 hook 可删目录/注册表；卸载清单驱动文件删除。
