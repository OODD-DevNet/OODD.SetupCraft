# 事件、钩子与动作执行

## 1. 事件名与语义（单一真源 `ComponentLifecycle`）

| 事件 | 作用域 | 含义 |
|---|---|---|
| `created` | 组件 | 构建页面时触发，每个控件一次 |
| `loaded` | 组件 | 控件 Loaded，每个实例一次 |
| `shown` | 组件 | 变为可见；切回页面会再次触发 |
| `interacted` | 组件 | 点击/输入/选择等；可多次 |
| `hidden` | 组件 | 变为不可见；切走页面会触发 |
| `destroyed` | 组件 | 页面关闭/向导结束，每个控件一次 |
| `pageEntered` | 页面 | 导航进入该页面 |
| `pageLeft` | 页面 | 导航离开该页面 |

顺序：`Created → Loaded → Shown → (Interacted*) → Hidden → Destroyed`。`Shown/Hidden` 可成对多次。

`ScBuilder` 只在元素存在对应事件绑定时才挂真实 WPF 事件，零事件工程零开销。`interacted` 参数含 `interactionType=click`、`text/value/checked` 等。

## 2. EventAction 三种 kind

| kind | 执行内容 |
|---|---|
| `lua` | `LuaActionExecutor.Execute` 解释 `Content` |
| `cmd` | 命令行执行器 |
| `powershell` | PowerShell 执行器 |

字段：`id / kind / content / scriptRef / timeoutMs / continueOnError / rollbackOnFailure / rollback / when`。

- 动作按 `Actions` 数组顺序执行。
- `when` 为空=总是；条件语法见 `03-project-json-reference.md`。
- `continueOnError=true`：单个动作失败不阻断后续。
- `rollbackOnFailure=true` + `rollback`：失败时执行回滚（在 Studio 事件对话框里只有勾选后回滚输入框才显示）。
- `scriptRef` 只在 Lua 语义下有「引用工程脚本」意义；cmd/powershell 必须内联，Studio UI 会隐藏引用下拉并在切换类型时清掉残留 ScriptRef。

## 3. scriptRef 展开链

1. 工程 JSON 保存 `EventAction.scriptRef = ScriptEntry.Name`，`content` 可留空。
2. **Studio 与 CLI 出包都会展开**：两者共用 `StudioBuildService.Build`，其中 `ExpandScriptRefs` 按名字不区分大小写匹配 `scripts[].source`，写入构建副本的 `content`；工程模型不被污染。旧文档说「CLI 不展开」已过时。
3. 运行时执行器只读 `content`，不认识 scriptRef；写示例工程或跨入口复用时仍建议 `scriptRef` 与 `content` 双填同一份源码，保证跨版本可读可验。
4. 脚本改一次，所有引用事件在下次出包时自动同步，无需逐处改 `content`。

页面钩子同理：`PageHook.ScriptRef` 在 Studio 与 CLI 出包时都展开到 `Command`。

## 4. 页面钩子 PageHook

```jsonc
{ "id": "h1", "point": "beforeEnter", "kind": "lua", "scriptRef": "",
  "command": "Log('enter')", "when": "", "continueOnError": false }
```

- `point`：`beforeEnter / afterEnter / beforeLeave / afterLeave`。
- `Entering()` 依次触发 `beforeEnter`、`afterEnter`；`Leaving()` 依次触发 `beforeLeave`、`afterLeave`。
- Before 钩子失败且 `continueOnError=false` → 阻止导航；After 失败只记录日志。
- 无注入执行器时 cmd 钩子跳过；无 Lua 执行器时 Lua 钩子只记「跳过」，不阻断。
- 命令支持 `{Var}` 展开，未解析占位符写日志。

## 5. 生命周期脚本钩子（ScriptHooks）

代码真源 6 个：

- 安装期：`on_load / on_page / on_before_install / on_after_install`
- 卸载期：`on_before_uninstall / on_after_uninstall`

用户文档中「4 个钩子」只指安装期四个。钩子可用 `Capability()` 请求受控动作；安装期真正执行在 CapabilityQueue 合并阶段。

## 6. 事件派发路径

### 安装向导（Sc.Launcher.Wpf）

```
ScBuilder 建页 → LifecycleEventHook → SetupRuntime.DispatchElementEvent
  → DispatchOneBinding → CreateEventDispatcher().Dispatch(actions, EventContext)
  → LuaActionExecutor / Cmd / PowerShell → LuaLog 写 Context.Log
```

- `WizardWindow` 在构造时把 `EventBindingsConfigurator = ConfigureLuaBindings`，注入 `UiGetProp/UiSetProp/UiSetVisible/UiSetEnabled/OnEvent/Navigate` 等 UI handler。
- UI 写入若不在 UI 线程，用 `Dispatcher.BeginInvoke` 异步排队；读取用 `Dispatcher.Invoke` 同步回值。
- 日志写 `Context.Log`；向导态状态栏折叠，所以要靠界面文本变化 + 日志共同验证。

### 卸载向导（Sc.Uninstaller）

- `UninstallEventHost` 把事件派发改为 UI 只入队、后台单线程串行执行；提供 `WaitForIdle()` 作为测试同步点。
- `UiSetProp` 写属性用 `Dispatcher.BeginInvoke`，`UiGetProp` 用 `Dispatcher.Invoke`；写入异常显式日志化（因为 `LuaApiRegistry.Safe` 会吞异常）。
- 组件索引 `_elements` 与快照加锁，变量回写/TagReader/TagWriter 全部加锁。

## 7. 安装动作（MANIFEST.actions）

- 17 项动作见 `03-project-json-reference.md`。
- 阶段：`prepare → install → finalize` 稳定排序。
- 组件裁剪：Feature 的 `actionIds` 决定动作归属；`component:<id>` 变量决定组件是否选中。
- 条件：动作的 `when` 在计划编译期求值。
- 事务：执行成功写 Journal/COMMIT 和卸载清单；失败逆序回滚并保留 Journal。
- 覆盖策略：`copyFiles.overwrite` 见 `03`。
- 注册表视图：`writeRegistry.view = default/registry64/registry32`，解决 32 位安装器写 64 位视图重定向。

## 8. 事件与安装动作的分工

- 页面 `interacted` 事件：适合即时 UI 反馈、写变量、请求能力、动态订阅。
- 安装动作：适合真正落盘、写注册表、建快捷方式等副作用。
- 不要把文件复制直接写在 Lua 事件里；用 `Capability('copyFiles', ...)` 登记或把动作放进 MANIFEST。
