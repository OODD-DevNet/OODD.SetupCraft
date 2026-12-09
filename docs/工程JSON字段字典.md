# 工程 JSON（setupcraft.json）字段字典

> 权威参考。真源：`src/Sc.Studio/Project/StudioProject.cs`（模型）+ `ProjectSerializer.cs`（键名与序列化）。
> 生成样例：`sc schema`（默认 `format:"sample"`）；JSON Schema：`sc schema --json-schema`；动作参数：`sc params`（见 `完整使用文档 §5.1`）。AI 生成工程必须先复制 `docs/skill/assets/ai-safe-project-template/`，不要自由手写字段。
> 更新：2026-11-19（Issue #17）。所有字段缺省时由 `ProjectMigrator` 兜底，旧工程零迁移。

## 核心纪律

`显示 ≠ 安装`：`pages[]` 只描述视觉（进 PAGES 区段），`actions[]` 只描述安装动作（进 MANIFEST 区段）。两者是两个独立列表，互不引用视觉/动作属性。

## 顶层结构

| 字段 | 类型 | 默认 | 含义 |
|---|---|---|---|
| `schemaVersion` | int | 1 | 工程格式版本 |
| `project` | object | — | 应用基本信息（见下） |
| `theme` | object | — | `{ "preset": "Light" }` 主题预设 |
| `variables` | object&lt;string,string&gt; | 空 | 变量默认值（页面/脚本可读写，`{变量名}` 在参数中展开） |
| `i18n` | object | 空 | 语种码 →（原文 → 译文），随包写 I18N 区段 |
| `pages` | array | 空 | 视觉页面（见"页面"） |
| `actions` | array | 空 | 安装动作（见"动作"） |
| `features` | array | 空 | 组件定义（见"组件"） |
| `hooks` | array | 空 | 生命周期钩子（见"钩子"） |
| `payloadSources` | array&lt;string&gt; | 空 | 待打包文件/目录绝对路径；空=空壳包。⚠ 填目录时该目录名会成为包内一层子目录（源 `...\staging` → 安装后 `{InstallDir}\staging\文件`），想让文件直接落在安装根目录就逐个列文件，别填整个上层目录；详见 skill 排错手册 #17.1 |
| `payloadInclude` / `payloadExclude` | array&lt;string&gt; | 空 | 载荷 glob 过滤（正斜杠，exclude 优先） |
| `uninstallExclude` | array&lt;string&gt; | 空 | 卸载时保留的文件 glob（相对 InstallDir） |
| `minOsVersion` | string | 空 | 最低系统版本，如 `10.0` |
| `architectures` | array&lt;string&gt; | 空 | 目标架构，如 `["x64"]` |
| `upgradeUninstallCommand` | string | 空 | 升级安装：旧版卸载命令（非空启用升级流程） |
| `uninstallKeepDataText` | string | 空 | 卸载"保留用户数据"提示文案 |
| `prerequisites` | array | 空 | 外部依赖链（见"前置依赖"） |
| `runAfterFinishPath` / `runAfterFinishArgs` / `runAfterFinishWorkDir` | string | 空 | 完成后运行的程序/参数/工作目录（Path 空=不启用，支持 `{InstallDir}`） |
| `payloadByArch` | object&lt;string,string&gt; | 空 | 架构 → payload 源目录（键 x64/x86；非空时覆盖 payloadSources） |
| `scripts` | array | 空 | Lua 脚本（见"脚本"） |

## project 对象

| 字段 | 类型 | 默认 | 含义 |
|---|---|---|---|
| `appName` | string | 我的应用 | 应用名（用于默认 InstallDir、卸载项名等） |
| `appVersion` | string | 1.0.0 | 应用版本 |
| `publisher` | string | 我的公司 | 发布者 |
| `installDirHint` | string | 程序文件 | 默认安装子目录名；同时作为「选择父目录后自动追加」的追加内容 |
| `appendDirNameOnBrowse` | bool | true | 目录浏览选到父目录后，是否自动追加 `installDirHint` 作为最终安装目录（如 `D:\Installed` → `D:\Installed\程序文件`）；关闭后选到的目录原样使用。追加内容即 `installDirHint`，可自由配置；旧工程缺省 true |
| `createShortcut` / `createUninstaller` | bool | true | 是否自动创建快捷方式/卸载项 |
| `upgradePolicy` | string | upgrade | v1.3.1 升级策略：`upgrade`（升级允许/降级阻止/同版本 repair，默认）/`force`（允许降级）/`coexist`（已装建议共存）/`block`（已装即拒绝）。安装前检测已装版本（卸载清单优先、注册表 ARP 兜底）并按此决策 |
| `enableComponentModify` | bool | false | v2.0 组件级增量维护：同版本重装按 `setupcraft-components.json` 差异只装变化组件（需定义 features；默认关=快照式完整修复） |
| `showModifyInControlPanel` | bool | false | 控制面板"更改"入口：ARP 写 `NoModify=0` + `ModifyPath`（带 `__requestModify`），需 `enableComponentModify=true` 才生效 |
| `confirmOnUninstall` | bool | true | 卸载前确认（安全默认）：控制面板/双击 uninstall.exe 先弹确认（默认否，防误点）；关掉恢复 `QuietUninstallString /S` 静默。显式命令行 `/S` 始终静默不受影响 |
| `enableUninstallWizard` | bool | true | v2.1 卸载导引页：开启后非静默卸载显示与安装同款向导（确认→选项→进度→完成），关闭则回退旧确认框。写入卸载清单 `enableUninstallWizard`；`/S` 始终静默 |
| `uninstallPages` | array&lt;PageModel&gt; | 空 | v2.1 自定义卸载页面（与顶层 `pages` 同构）。空=使用内置默认向导页；非空=随清单 `uninstallPages` 下发，由卸载器数据驱动渲染。Studio 左栏「页面流」切到“卸载页”即可 WYSIWYG 编辑 |
| `supportUrl` / `helpUrl` / `updateUrl` | string | 空 | 控制面板「程序和功能」选中产品时底部显示的 支持链接 / 帮助链接 / 更新信息（ARP `URLInfoAbout`/`HelpLink`/`URLUpdateInfo`；空=不显示） |
| `elevationMode` | string | requireAdministrator | 提权：`asInvoker`/`highestAvailable`/`requireAdministrator` |
| `outputFileName` | string | 空 | 产物名模板（可含 `{AppName}/{AppVersion}`，空=setup.exe） |
| `applicationIcon` | string | 空 | 品牌图标 `.ico` 路径（**必须是真 ICO，PNG 改扩展名无效**）。出包时对 setup.exe 的 bootstrap stub 临时副本写 `RT_ICON`/`RT_GROUP_ICON`，签名前完成；原 stub 不改。**控制面板「程序和功能」列表图标也取自它**：自动卸载动作把 ARP `DisplayIcon` 指向 `{InstallDir}\uninstall.exe`，打包时同一个图标写入该 exe。留空 / 路径失效 / 格式非法都会回退 SetupCraft 内置默认图标（控制面板显示打包器 logo），构建日志会明确告警。验证脚本 `build/verify-icon-wizard.ps1` 用 `ExtractIconEx` 断言图标数 ≥1 |
| `versionCompany` | string | 空 | PE 版本信息公司名（空=用 publisher） |
| `signCertPath` | string | 空 | Authenticode pfx 路径（空=不签） |
| `signPassword` | string | 空 | 证书密码（正式发布建议 CLI 覆盖，勿入工程） |
| `signTimestampUrl` | string | 空 | RFC3161 时间戳 URL |

## pages[]（视觉，PAGES 区段）

| 字段 | 类型 | 含义 |
|---|---|---|
| `id` / `title` | string | 页面 Id / 标题 |
| `designWidth` / `designHeight` | double | 设计画布尺寸 |
| `elements[]` | array | 控件列表（下表） |
| `events[]` | array | 页面级事件绑定（U9，见下；旧工程缺键＝无事件） |
| `hooks[]` | array | 页面级钩子 |

**elements[] 控件**：`id`、`type`（ElementTypes 白名单）、`x/y/width/height`（double，设计坐标）、`text`、`binding`（绑定表达式，读变量）、`writeVar`（写回变量名）、`variant`、`toolTip`、`enabled`、`visible`（注意：真实键是 `enabled`/`visible`，不是 `isEnabled`/`isVisible`）、样式 `cornerRadius/fontSize/fontWeight/background/foreground/borderBrush/borderThickness/padding`、`props`（控件专有键值字典）、`events[]`（U6 生命周期事件绑定，见下）。

> **按钮 `variant` 取值（ScButton）**：`next`=翻页（仅整条流程的最后一页才触发安装）、`install`=**立即安装并在装完后继续走后面的自定义页**（适合装后配置引导）、`back`=上一步、`cancel`=取消、`finish`=完成/退出、`browse`=浏览安装目录。要"装完再让用户配置"必须用 `install`，不要用 `next`（next 只翻页、末页才安装，装完直接进宿主完成页，走不了后续页）。详见 skill 排错手册 #18。

**elements[].events[]（组件事件绑定）**：`event`（`created`/`loaded`/`shown`/`interacted`/`hidden`/`destroyed`）、`actions[]`——每动作 `id`、`kind`（`lua`/`cmd`/`powershell`）、`content`（脚本源码/命令行）、`timeoutMs`（0=默认）、`continueOnError`（默认 true）、`rollbackOnFailure`、`rollback`（回滚内容，同 kind）、`when`（条件）。触发顺序：created→loaded→shown→(interacted*)→hidden→destroyed；执行器按列表顺序派发，失败按策略继续/中止，可声明回滚，全程 fail-soft。旧工程缺 `events` 键＝无事件（零回归）。可用 Lua API 见随包《SetupCraft-Lua-API手册.md》或 `sc lua.api`。

**pages[].events[]（页面级事件绑定，U9）**：结构与 `elements[].events[]` 完全相同（`event` + `actions[]`），但挂在页面根而非控件上，只接受 `pageEntered`（进入页面，含首屏）与 `pageLeft`（离开页面）。触发时机：切页成功钩子之后、视图刷新之前；进入失败回退时补发回原页面的 `pageEntered`。`EventContext.Scope=page`、`PageId`=页面 Id，`pageTitle`/`pageId` 也可由 Lua `GetArg` 读取。Lua `Navigate('pageId')` 与用户点导航按钮走同一条切页链路，同样触发。脚本跑飞只记日志，不阻断导航。

## actions[]（安装，MANIFEST 区段）

| 字段 | 类型 | 默认 | 含义 |
|---|---|---|---|
| `id` | string | 空 | 动作 Id（回滚/引用用） |
| `kind` | string | copyFiles | 动作类型（`ActionKinds.All()` 17 项，见 `完整使用文档 §5`） |
| `when` | string | 空 | 执行条件表达式，空=总是执行（见 `条件表达式-when-用户指南.md`） |
| `requiresElevation` | bool | false | 是否需要管理员权限 |
| `feature` | string | 空 | 所属组件 Id，空=总是安装 |
| `phase` | string | install | 执行阶段 `prepare`/`install`/`finalize`（编译期稳定排序） |
| `params` | object&lt;string,string&gt; | 空 | 动作参数（**字段名清单见 `sc params`**，本文不重复，避免双源漂移） |

## features[]（组件）

`id`、`name`、`description`、`selectedByDefault`、`required`、`actionIds[]`（该组件包含的动作 Id），另有 `hidden`、`showDuringInstall`（2026-11-21 补实）：

| 字段 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `hidden` | bool | false | 仅 Studio 设计器里弱化显示（标注"（已隐藏）"），不影响安装；保留编辑入口避免自锁 |
| `showDuringInstall` | bool | true | 是否出现在安装向导「选择组件」页；`false` 时不生成 CheckBox，但仍按 `selectedByDefault`/`required` 静默安装（用户看不到也无法取消，适合运行库/卸载支持）。旧工程无此键回退 `true`；设为 `false` 的组件由出包自动并入 `SelectedComponents` |

组件选择页对 `showDuringInstall=true` 的组件自动生成 CheckBox，勾选写 `component:<id>` 变量，安装前同步回 SelectedComponents 再裁剪 Plan。

## hooks[]（生命周期钩子）

`id`、`point`（时机：beforeInstall/beforeStep/afterStep/afterInstall/onFailure/beforeRollback/afterRollback）、`command`、`when`（执行条件）、`continueOnError`、`actionFilter`（仅匹配动作 Id 时触发）。

## prerequisites[]（前置依赖）

`id`、`name`、`when`、`payloadPath`、`installCommand`、`successCodes`（默认 `0,3010`）、`requiresRestart`。构建期转成主安装最前置的 run 动作。
- `requiresRestart`（v1.3.4 生效）：为 `true` 时即便依赖静默命令返回 0 也标记安装后需重启（编译为 run 动作的 `forceRestartOnSuccess`）。适用于 VC++/.NET Runtime 等返回 0 但要求重启的依赖；返回 `3010` 本就会标记，无需此字段。

## scripts[]（Lua 脚本）

`name`、`source`（脚本文本）。安装期由受约束引擎在钩子时机执行（沙箱 + 2s 超时护栏）；空=不启用。

## 生成与校验建议

1. `sc schema` 拿完整样例 → 在其上改字段，避免手写漏字段。
2. `sc params` 查每个动作 `params` 的字段名（唯一真源 `ActionParamSchema`）。
3. `project.validate`（CLI `sc validate`）出包前校验，按诊断修字段。
4. 旧工程缺字段由 `ProjectMigrator` 补默认值后加载，新增字段一律零回归。
