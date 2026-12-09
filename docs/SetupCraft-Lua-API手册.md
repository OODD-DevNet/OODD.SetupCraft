# SetupCraft Lua API 速查（自动生成，勿手工编辑）

> 来源：`LuaApiRegistry` 单一真源；命令：`sc lua.api`。
> 全部 API 运行在 MoonSharp 软沙箱（io/os/package/debug 已裁剪），带超时/内存护栏，异常一律吞回安全默认值。

## 基础

| API | 签名 | 说明 | 副作用 |
|---|---|---|---|
| Log | `Log(message)` | 写日志（进入安装/卸载日志与事件日志） | none |
## 数据交互

| API | 签名 | 说明 | 副作用 |
|---|---|---|---|
| GetVar | `GetVar(name) -> string` | 读取工程变量（不存在返回空串） | read |
| GetArg | `GetArg(name) -> string` | 读取当前事件附加参数（componentId/interactionType/text/value/checked 等） | read |
| SetVar | `SetVar(name, value)` | 写工程变量（供 when 条件/后续步骤消费） | write |
| Capability | `Capability(kind, jsonParams) -> bool` | 请求一个受控能力动作（白名单 17 项） | write |
## UI 操作

| API | 签名 | 说明 | 副作用 |
|---|---|---|---|
| Navigate | `Navigate(pageId)` | 请求页面导航（意图记录，宿主决定是否跳转） | ui |
| UiText | `UiText(key) -> string` | 本地化文本查询 | read |
## 状态查询

| API | 签名 | 说明 | 副作用 |
|---|---|---|---|
| GetSystemInfo | `GetSystemInfo(key) -> string` | 只读系统信息（OS/架构/用户名等） | read |
| FileExists | `FileExists(path) -> bool` | 只读文件/目录存在性探测（不暴露内容） | read |
| RegExists | `RegExists(keyPath, valueName) -> bool` | 只读注册表存在性探测（HKLM/HKCU） | read |
## UI 操作

| API | 签名 | 说明 | 副作用 |
|---|---|---|---|
| UiGetProp | `UiGetProp(componentId, prop) -> string` | 读取控件属性（文本/启用/可见等） | read |
| UiSetProp | `UiSetProp(componentId, prop, value)` | 设置控件属性（宿主白名单属性集） | ui |
| UiSetVisible | `UiSetVisible(componentId, visible)` | 设置控件可见性 | ui |
| UiSetEnabled | `UiSetEnabled(componentId, enabled)` | 设置控件启用状态 | ui |
## 事件注册

| API | 签名 | 说明 | 副作用 |
|---|---|---|---|
| OnEvent | `OnEvent(eventName, handlerName)` | 脚本内动态订阅组件/页面事件（函数名字符串） | ui |
## 数据交互

| API | 签名 | 说明 | 副作用 |
|---|---|---|---|
| ReadTag | `ReadTag(tagName) -> string` | 读取点位/设备数据（安装包无 PLC 点位，等价于读工程变量） | read |
| WriteTag | `WriteTag(tagName, value)` | 写入点位/设备数据（安装包无 PLC 点位，等价于写工程变量） | write |
## 状态查询

| API | 签名 | 说明 | 副作用 |
|---|---|---|---|
| GetState | `GetState(key) -> string` | 查询宿主状态（阶段/进度/组件状态） | read |

## 示例

- `Log('开始安装')`
- `local v = GetVar('InstallPath')`
- `if GetArg('interactionType') == 'click' then ... end`
- `SetVar('Ready','true')`
- `Capability('ensureDir','{"path":"C:\\tmp"}')`
- `Navigate('confirm')`
- `UiText('install.success')`
- `GetSystemInfo('os')`
- `if FileExists(p) then ... end`
- `if RegExists('HKLM\\Software\\X','') then ... end`
- `UiGetProp('nameBox','Text')`
- `UiSetProp('statusText','Text','完成')`
- `UiSetVisible('advanced',false)`
- `UiSetEnabled('nextBtn',true)`
- `OnEvent('interacted','on_name_changed')`
- `local v = ReadTag('PLC.T1')`
- `WriteTag('PLC.T1','100')`
- `GetState('phase')`

共 18 项 API。新增 API 请在 `LuaApiRegistry` 注册，本文档自动同步。

