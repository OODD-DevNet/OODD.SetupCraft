# 操作配方与示例

## 配方 A：三分钟出第一个包（CLI）

```bat
set SC=g:\OpenSoft\OODD.SetupCraft\src\Sc.Cli\bin\Release\net48\sc.exe
%SC% status
%SC% templates
%SC% new standard -o myapp.json --name "MyApp"
%SC% validate myapp.json
%SC% build myapp.json -o dist --force
%SC% inspect dist\setup.exe
%SC% verify dist\setup.exe
%SC% run dist\setup.exe
```

## 配方 B：Studio 里做一个按钮触发 Lua

1. 打开 Studio → 常规 → 页面流，选中页面。
2. 从控件箱拖一个 `ScButton` 到画布，右侧「属性」设置 `Id`（如 `btnApply`）和文字。
3. 切到右侧「事件」子 Tab → 新增事件 → 选 `interacted` → 添加动作 → 类型 `lua`。
4. 选择「内联编写」，写：
   ```lua
   UiSetProp('statusLabel','Text','已执行，按钮='..GetArg('componentId'))
   Log('按钮触发')
   ```
5. 页面上放一个 `ScTextBlock`，`Id` 设为 `statusLabel`，初始文字 `【未执行】`。
6. 若按钮 `variant=next` 会翻页；纯测试请留空。
7. 构建出包并安装验证。

## 配方 C：多处复用一段 Lua（scriptRef）

1. Studio → Lua 脚本 → 新建脚本，命名 `共用脚本`，写源码。
2. 事件动作里把「引用脚本」下拉选为 `共用脚本`；`Content` 留空即可（Studio 出包会展开）。
3. 若同时要用 CLI 出包，在 JSON 里给该动作同时填 `content` 为同一源码：
   ```jsonc
   { "id": "a-ref", "kind": "lua", "scriptRef": "共用脚本",
     "content": "UiSetProp('statusLabel','Text','来自引用脚本')" }
   ```
4. `sc validate` → `sc build`。

## 配方 D：页面进入时执行 Lua

在页面 `hooks`（或页面 `events`）配置：

```jsonc
"events": [
  { "event": "pageEntered", "actions": [
      { "id": "a-page", "kind": "lua",
        "content": "UiSetProp('statusLabel','Text','进入页面'); Log('pageEntered')" }
  ]}
]
```

或用页面钩子：

```jsonc
"hooks": [
  { "id": "h-enter", "point": "afterEnter", "kind": "lua",
    "command": "Log('afterEnter')", "continueOnError": true }
]
```

## 配方 E：页面钩子引用脚本

```jsonc
"hooks": [
  { "id": "h1", "point": "beforeEnter", "kind": "lua",
    "scriptRef": "共用脚本", "command": "", "continueOnError": false }
]
```

CLI 出包时需把 `command` 也填同一源码；Before 失败且 `continueOnError=false` 会阻止进入页面。

## 配方 F：用 LuaButtonDemo 做真机验证

示例工程：`samples/LuaButtonDemo/setupcraft.json`（另有 `assets/lua-button-demo-setupcraft.json` 副本）。

```bat
set SC=g:\OpenSoft\OODD.SetupCraft\src\Sc.Cli\bin\Release\net48\sc.exe
%SC% validate samples\LuaButtonDemo\setupcraft.json
%SC% build samples\LuaButtonDemo\setupcraft.json -o %TEMP%\lua-btn-demo --force
%SC% run %TEMP%\lua-btn-demo\setup.exe
```

预期：安装向导第一页点「① 内联 Lua」或「② 引用脚本」：

- 第一行 `statusLabel` 从 `【未执行】...` 变为 `【已执行】...运行成功`；
- 第二行显示 `btnInline` / `btnRef`；
- 第三行点击次数递增；
- 日志出现 `[LuaButtonDemo]` 行；
- 页面不自动翻页（测试按钮 variant 为空）。

## 配方 G：Lua 操作 UI 的完整示例

```lua
local btn = GetArg('componentId')
UiSetProp('headline', 'Text', '安装向导 · 已就绪')
UiSetProp('statusText', 'Text', '按钮 ' .. btn .. ' 已触发')
UiSetProp('installPath', 'Text', 'C:\\SetupCraft')
UiSetProp('languageCombo', 'Value', '简体中文')
UiSetVisible('advancedPanel', true)
UiSetEnabled('nextBtn', true)
UiSetProp('agreeCheck', 'IsChecked', 'true')
UiSetProp('nextBtn', 'ToolTip', '下一步（Lua 已更新）')
local n = tonumber(GetVar('clickCount') or '0') or 0
n = n + 1
SetVar('clickCount', tostring(n))
UiSetProp('clickLabel', 'Text', '点击次数：' .. n)
Log('Lua UI 操作完成，按钮=' .. btn)
```

## 配方 H：卸载向导 Lua 测试

示例：`samples/LuaUiDemo/setupcraft.json` 的 `ui-demo` 卸载页，三个按钮分别验证：

1. 写入 + 回读：`UiSetProp('nameBox','Text','Done')` 后 `UiGetProp` 显示到 `readbackLabel`。
2. 隐藏 + 禁用：`UiSetVisible('hintLabel',false)` + `UiSetEnabled('btnToggle',false)`。
3. 慢脚本：150 万次循环，验证 UI 不卡（后台派发）。

安装后运行 `uninstall.exe` 进入卸载向导测试。验证脚本：`samples/LuaUiDemo/verify-sample.ps1`。

## 配方 I：条件执行

动作的 `when` 可用有限语法：

```jsonc
"when": "osIs('windows') && var == value"
"when": "archIs('x64')"
"when": "FeatureSelected contains feat-core"
"when": "Ready"
```

真值：非空非 0 数字、`true/yes/on` 等；不支持的表达式求 false。长度 ≤4096，`&&` 深度 ≤64。

## 配方 J：分架构出包

```bat
set OODD_BUILD_ARCH=x64
%SC% build project.json -o dist\x64 --force
set OODD_BUILD_ARCH=x86
%SC% build project.json -o dist\x86 --force
```

在 `payloadByArch` 里为 x64/x86/arm64 配不同源目录；未命中回退 `payloadSources`。
