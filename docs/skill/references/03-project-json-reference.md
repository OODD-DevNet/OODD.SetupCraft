# setupcraft.json 字段参考

## 1. 定位与序列化真源

- 工程文件是唯一事实源；Studio 和 CLI 都通过 `StudioBuildService.Load(path)` → `ProjectSerializer.Deserialize` 读取。
- 序列化真源：`src/Sc.Studio/Project/ProjectSerializer.cs`；模型真源：`src/Sc.Studio/Project/StudioProject.cs`、`src/Sc.Core/Model/PageModel.cs`。
- 修改 JSON 后先 `sc validate <file>`；0 诊断再出包。
- `schemaVersion` 有迁移管线：旧版本自动升级；未来版本明确拒绝。

## 2. 顶层结构

```jsonc
{
  "schemaVersion": 1,
  "project": { /* 产品与安装器全局设置 */ },
  "theme": { "preset": "Light" },
  "variables": { "DemoCount": "0" },
  "pages": [ /* PageModel[]，安装向导页 */ ],
  "uninstallPages": [ /* PageModel[]，卸载向导页 */ ],
  "features": [ /* 组件勾选 */ ],
  "actions": [ /* 真实安装动作 */ ],
  "hooks": [ /* 全局安装/卸载钩子 */ ],
  "i18n": { "zh-CN": {}, "en": {} },
  "scripts": [ /* ScriptEntry[]，Lua 源码 */ ],
  "payloadSources": [ /* 主载荷源，文件或目录 */ ],
  "payloadByArch": { "x64": "C:\\Deps\\x64\\payload;D:\\Extra\\x64.zip", "x86": "C:\\Deps\\x86\\payload" },
  "payloadInclude": [], "payloadExclude": [], "uninstallExclude": [],
  "prerequisites": [],
  "runAfterFinishPath": "", "runAfterFinishArgs": "", "runAfterFinishWorkDir": "",
  "minOsVersion": "", "architectures": [],
  "upgradeUninstallCommand": "", "uninstallKeepDataText": ""
}
```

## 3. `project` 常用字段

| 字段 | 含义 |
|---|---|
| `appName` / `appVersion` / `publisher` | 产品信息；可通过 `{AppName}` 等变量读取 |
| `installDirHint` | 默认安装目录名；浏览父目录后自动追加（可由 `appendDirNameOnBrowse` 控制） |
| `appendDirNameOnBrowse` | 选择父目录后是否追加默认目录名，默认 true |
| `createShortcut` | 是否创建快捷方式 |
| `createUninstaller` | 是否生成卸载入口；需要卸载器 payload |
| `enableUninstallWizard` | 是否启用自定义卸载向导页 |
| `enableComponentModify` | 控制面板是否显示「修改」 |
| `showModifyInControlPanel` | 配合修改入口 |
| `confirmOnUninstall` | 非静默卸载是否弹确认框 |
| `signCertPath` / `signPassword` / `signTimestampUrl` | Authenticode 签名配置 |
| `elevationMode` | 默认 `requireAdministrator` |
| `outputFileName` / `applicationIcon` / `versionCompany` | 输出与版本资源 |
| `upgradePolicy` | `upgrade`（默认）/ `force` / `coexist` / `block` |
| `signDualSign` / `signVerifyAfter` | 默认 false / true |

## 4. `pages` / `uninstallPages` — PageModel

```jsonc
{
  "id": "demo",
  "title": "页面标题",
  "designWidth": 640,
  "designHeight": 440,
  "hooks": [ /* 页面钩子 PageHook[] */ ],
  "events": [ /* 页面事件 EventBinding[]，pageEntered/pageLeft */ ],
  "elements": [ /* PageElement[] */ ]
}
```

### PageElement 关键字段

```jsonc
{
  "id": "btnInline",              // componentId；Lua Ui* API 用它定位
  "type": "ScButton",            // 控件类型，不是 componentId
  "variant": "",                  // back/next/finish/capability:<kind>/空
  "text": "按钮文字",
  "x": 48, "y": 244, "width": 240, "height": 44,
  "binding": "",                  // 变量 → 控件（上下文刷新页面）
  "writeVar": "",                 // 控件值变化 → 变量
  "toolTip": "", "enabled": true, "visible": true,
  "background": "", "foreground": "", "borderBrush": "", "borderThickness": "",
  "cornerRadius": "", "fontSize": "", "fontWeight": "", "padding": "",
  "props": {},                    // 通用属性袋（大小写不敏感）
  "events": [ /* EventBinding[] */ ]
}
```

- `Binding` 是「上下文 → 页面」；`WriteVar` 是「控件 → 上下文变量」。
- 背景/前景等样式覆盖是设计态字段；Lua 运行时 UI API 白名单**不包含**颜色，不能动态改。
- `variant:"next"` 的按钮点击会翻页；纯测试按钮请用空 variant，否则 Lua 写入结果可能被立刻翻页掩盖。

## 5. `features` / `actions` — 安装模型

### Feature

```jsonc
{ "id": "feat-core", "name": "示例文件", "description": "...", "required": true,
  "selectedByDefault": true, "actionIds": ["a-copy"], "showDuringInstall": true, "hidden": false }
```

### InstallAction

```jsonc
{ "id": "a-copy", "kind": "copyFiles", "feature": "feat-core",
  "phase": "install", "when": "", "requiresElevation": false,
  "params": { "source": "payload", "target": "{InstallDir}" } }
```

- `phase`：`prepare / install / finalize`，默认 `install`，编译期稳定排序。
- `when`：空=总是执行；有限语法见 `05-events-hooks-and-actions.md`。
- `params` 字段名以 `sc params` 输出为准，不要从 UI 猜。

17 项动作：`copyFiles`、`extractFiles`、`ensureDir`、`writeConfig`、`deleteFiles`、`writeRegistry`、`createShortcut`、`setEnvVar`、`fileAssociation`、`registerService`、`registerUninstall`、`run`、`deleteRegistryValue`、`deleteShortcut`、`restoreEnvVar`、`unregisterService`、`unregisterUninstall`。

## 6. `events` — EventBinding / EventAction

```jsonc
{
  "event": "interacted",
  "actions": [
    {
      "id": "a-inline",
      "kind": "lua",              // lua / cmd / powershell
      "content": "UiSetProp('statusLabel','Text','完成')",
      "scriptRef": "",            // 引用 scripts[].name；非空时出包展开到 content
      "timeoutMs": 10000,
      "continueOnError": true,
      "rollbackOnFailure": false,
      "rollback": "",
      "when": ""
    }
  ]
}
```

组件事件：`created / loaded / shown / interacted / hidden / destroyed`。
页面事件：`pageEntered / pageLeft`。
`interacted` 参数包含 `componentId / componentType / interactionType` 等，可用 `GetArg(name)` 读取。

## 7. `scripts` — ScriptEntry

```jsonc
{
  "name": "按钮脚本",
  "source": "UiSetProp('statusLabel','Text','完成')\nLog('done')",
  "timeoutMs": 10000,   // 0=默认 2000ms
  "maxMemoryMb": 0      // 0=默认 128MB；负数=不限
}
```

脚本钩子（代码真源 6 个）：`on_load / on_page / on_before_install / on_after_install / on_before_uninstall / on_after_uninstall`。

## 8. `hooks` — 页面钩子与全局钩子

页面钩子（在 PageModel.hooks）：

```jsonc
{ "id": "h1", "point": "beforeEnter", "kind": "lua", "scriptRef": "按钮脚本",
  "command": "", "when": "", "continueOnError": false }
```

- `point`：`beforeEnter / afterEnter / beforeLeave / afterLeave`。
- `kind`：默认 `cmd`；`lua` 执行 Lua 源码。
- `scriptRef`：引用 `scripts[].name`，出包时展开到 `command`。
- Before 钩子失败且 `continueOnError=false` 会阻止导航；After 失败只记录。

全局 hooks（顶层 `hooks`）：字段只有 `id/point/command/when/continueOnError/actionFilter/timeoutMs`；没有 `kind` / `scriptRef`，那两个字段只属于页面钩子。

## 9. 条件语法 `when`

支持：空/`true`/`false`；`osIs('windows')`、`archIs('x64')`；`var == value`、`var != value`；`var contains value`；裸变量真值；`A && B`。长度 ≤4096，`&&` 深度 ≤64。动作、钩子、控件显示均可使用。

## 10. 覆盖策略与架构

- `copyFiles.overwrite`：`always`（默认）、`skipIfExists`、`ifNewer`、`ifNewerVersion`。流式载荷下除 `always` 外，只要目标存在就跳过。
- 架构归一：`amd64/x86_64→x64`、`x86/i386/i686/win32→x86`、`arm64/aarch64→arm64`。
- 构建时读 `OODD_BUILD_ARCH`；未设置按进程位数选 x64/x86；未命中分架构映射则回退 `payloadSources`。
