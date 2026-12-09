# Lua API 与脚本编写

## 1. 单一真源

`src/Sc.Scripting/LuaApiRegistry.cs` 是 Lua API 元数据与装配的唯一真源：`All()` 返回 18 个描述符，`Find(name)` 查询，`CreateApi(bindings)` 装配宿主。Studio 右侧「API 速查」和 `sc lua.api` 都从这里生成，不要手写清单。

## 2. 18 个 API（签名 / 说明 / 示例）

| 名称 | 签名 | 说明 | 示例 |
|---|---|---|---|
| Log | `Log(message)` | 写日志（安装/卸载日志与事件日志） | `Log('开始安装')` |
| GetVar | `GetVar(name) -> string` | 读工程变量，不存在返回空串 | `local v = GetVar('InstallPath')` |
| GetArg | `GetArg(name) -> string` | 读当前事件附加参数 | `GetArg('componentId')` |
| SetVar | `SetVar(name, value)` | 写工程变量，供 when/后续步骤消费 | `SetVar('Ready','true')` |
| Capability | `Capability(kind, jsonParams) -> bool` | 请求白名单能力动作（17 项） | `Capability('ensureDir','{"path":"C:\\tmp"}')` |
| Navigate | `Navigate(pageId)` | 请求页面导航（意图记录，宿主决定） | `Navigate('confirm')` |
| UiText | `UiText(key) -> string` | 本地化文本查询 | `UiText('install.success')` |
| GetSystemInfo | `GetSystemInfo(key) -> string` | 只读系统信息 | `GetSystemInfo('os')` |
| FileExists | `FileExists(path) -> bool` | 只读存在性探测 | `if FileExists(p) then ... end` |
| RegExists | `RegExists(keyPath, valueName) -> bool` | 只读注册表存在性（HKLM/HKCU） | `RegExists('HKLM\\Software\\X','')` |
| UiGetProp | `UiGetProp(componentId, prop) -> string` | 读控件属性 | `UiGetProp('nameBox','Text')` |
| UiSetProp | `UiSetProp(componentId, prop, value)` | 写控件属性（白名单） | `UiSetProp('statusText','Text','完成')` |
| UiSetVisible | `UiSetVisible(componentId, visible)` | 设置可见性 | `UiSetVisible('advanced',false)` |
| UiSetEnabled | `UiSetEnabled(componentId, enabled)` | 设置启用状态 | `UiSetEnabled('nextBtn',true)` |
| OnEvent | `OnEvent(eventName, handlerName)` | 脚本内动态订阅事件 | `OnEvent('interacted','on_name_changed')` |
| ReadTag | `ReadTag(tagName) -> string` | 读点位（安装包无 PLC，等价读变量） | `ReadTag('PLC.T1')` |
| WriteTag | `WriteTag(tagName, value)` | 写点位（等价写变量） | `WriteTag('PLC.T1','100')` |
| GetState | `GetState(key) -> string` | 查询宿主状态（阶段/进度等） | `GetState('phase')` |

## 3. UI 属性白名单（重要）

`UiGetProp/UiSetProp` 的 `prop` 只认这些（大小写不敏感）：

| prop | 适用控件 | 值格式 |
|---|---|---|
| `Text` | TextBox、PasswordBox、ContentControl（Button/Label）、TextBlock | 字符串 |
| `IsEnabled` | 所有 FrameworkElement | `true/false` |
| `IsVisible` / `Visibility` | 所有 FrameworkElement | `true/false` |
| `Left` / `Top` | Canvas 内元素 | double 字符串，InvariantCulture |
| `Width` / `Height` | 所有 FrameworkElement | 非负 double |
| `ToolTip` | 所有 FrameworkElement | 字符串 |
| `IsChecked` | ToggleButton/CheckBox/RadioButton | `true/false` |
| `Value` | Selector（按下拉项文本匹配）/ Slider | 字符串或数字 |

**不支持** `Foreground`、`Background`、`BorderBrush`、`FontSize` 等颜色/字体属性；需要动态颜色必须新增 API。

⚠ 历史坑：`ScTextBlock` 是纯 `TextBlock`，不是 ContentControl。安装向导 `WizardWindow.ApplyUiProp` 曾漏掉 TextBlock 分支，导致写 Text 静默无效；已修，但旧包需重出。

## 4. `componentId` 是什么

- 就是页面元素的 `Id`：Studio 大纲里括号前的字符串（如 `browseBtn`、`btnInline`），或画布拖入自动生成的 `el-0f87cc`。
- 括号里的 `ScButton / ScLabel / ScTextBox` 是类型，不是 Id。
- 事件里用 `GetArg('componentId')` 拿到当前被点控件的 Id；也可在 Studio 事件面板看到「元素 xxx · ScButton」。
- 元素 Id 比较大小写不敏感。

## 5. 脚本编写范式

### 按钮点击改文本并回读

```lua
local btn = GetArg('componentId')
UiSetProp('statusLabel', 'Text', '已执行，按钮=' .. btn)
local v = UiGetProp('statusLabel', 'Text')
Log('回读值=' .. v)
SetVar('ui_status', v)
```

### 计数（变量跨事件持久）

```lua
local n = tonumber(GetVar('clickCount') or '0') or 0
n = n + 1
SetVar('clickCount', tostring(n))
UiSetProp('countLabel', 'Text', '点击次数：' .. n)
```

### 显隐与禁用

```lua
UiSetVisible('advancedPanel', true)
UiSetEnabled('nextBtn', false)
UiSetProp('agreeCheck', 'IsChecked', 'true')
```

### 动态事件订阅

```lua
function on_name_changed()
  UiSetProp('statusLabel', 'Text', '文本变化了：' .. GetArg('text'))
end
OnEvent('interacted', 'on_name_changed')
```

## 6. 执行与沙箱

- 引擎：MoonSharp；独立线程；默认超时 2000ms（`ScriptEntry.TimeoutMs` 可覆盖）；内存上限默认 128MB（负数不限）。
- 事件动作执行器 `LuaActionExecutor` 每次执行都基于当前 `EventContext` 构造 bindings 并调用宿主的 `EventBindingsConfigurator`，保证 UI handlers 注入不丢。
- 顶层代码直接执行；生命周期钩子（`on_load` 等）由 `CallLuaHook(name,args)` 调用同名全局函数。
- `LuaApiRegistry.CreateApi` 用 `Safe/SafeGet` 吞掉宿主 handler 异常并返回默认值，所以宿主侧 UI 写入失败可能不留痕；关键事件要显式 `Log()` 观测点。
- 脚本进入 `SCRIPTS` 区段；`sc lua.api` 可导出当前 API 手册。

## 7. 常见错误

| 现象 | 根因 |
|---|---|
| Lua 写了没变化 | 元素 Id 写错；prop 不在白名单；写的是 `ScTextBlock` 但运行包是旧 RUNTIME；按钮 `variant=next` 立即翻页 |
| 颜色改不了 | `Foreground/Background` 不在白名单；需新增 API |
| 引用脚本不执行 | CLI 出包不展开 `scriptRef`；示例工程需同时填 `content` |
| 事件没触发 | 事件名拼错或大小写不一致（比较 OrdinalIgnoreCase）；元素没有 `events` 绑定；`variant` 抢先导航 |
| 日志看不到 | 安装向导态 `_status` 折叠，日志写入 `Context.Log`；用 `Log()` + UI 文本变化验证 |
