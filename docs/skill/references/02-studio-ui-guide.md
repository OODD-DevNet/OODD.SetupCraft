# Studio 界面完全指南

## 1. 顶部七个 Tab

`常规 / 多语言 / 资源库 / Lua 脚本 / 打包文件 / 工程变量 / 工程设置`，共用同一份 `StudioProject`。

### 常规

左侧五个子栏：**页面流、安装动作、组件、生命周期、页面钩子**。

- 中间是 640×440 默认尺寸的页面画布，绝对定位控件。
- 右侧属性面板分「属性 / 事件」两个子 Tab：
  - 属性：按控件类型过滤；只显示当前控件真实支持且 ScBuilder 真实消费的字段，不再把图片控件显示成文本框属性。
  - 事件：组件事件绑定列表；新增/编辑弹窗里事件下拉显示「事件名 — 中文含义」，动作可按 Lua/cmd/powershell 配置。
- 控件箱约 37 个控件，包括 `ScFolderPicker`。
- 按钮 `variant`：
  - `back/next/finish`：真实导航（点击会翻页）。
  - `capability:<kind>`：只登记 pending 能力，安装阶段才执行。
- 安装动作参数：执行阶段 `prepare/install/finalize`、`when`、`requiresElevation`、按类型变化的Params。
- 组件通过 `component:<id>` 变量参与计划裁剪。
- 生命周期脚本钩子：`on_load / on_page / on_before_install / on_after_install`。
- 页面钩子处理 `beforeEnter/afterEnter/beforeLeave/afterLeave`；支持 cmd 与 lua。

### 多语言

`zh-CN/en` 翻译表。页面文本可填词条 key，运行时按系统语言检测。`sc i18n.check` 校验各语言缺失，缺失按英文/原文回退，不显示空白。语种列表可新增，也可选中后点 `✕` 删除当前语种（整张译文表一起移除）；删空后工程不写 I18N 区段。

### 资源库

导入 png/jpg/jpeg/gif/bmp/ico 图片，以及 txt/md/json/xml/csv/html/lic/ini 等文本/静态资源（单文件 ≤4 MB），以 data URI 随 `setupcraft.json` 保存；可改 Key/名称、复制 `res:Key` 引用。文本资源在详情区以只读框预览正文，可供脚本/许可协议按 `res:Key` 读取。图片控件在「图片来源」点 `▾ 资源` 选择，出包时 `res:Key` 展开为内嵌 data URI，不会释放到目标安装目录。图片控件属性只有 Source/Stretch/StretchDirection + 布局项，不显示文本框属性。

### Lua 脚本

- 脚本增删改、行号编辑、规整缩进、试运行。
- 右侧常驻**API 速查**：按分类列出 18 个 API 的签名、说明、示例，文本从 `LuaApiRegistry.All()` 生成，可复制。
- 新建脚本模板注释也由注册表生成真实签名（如 `UiSetProp(componentId, prop, value)`）。
- MoonSharp；独立线程；默认 2 秒超时；脚写入 `SCRIPTS` 区段。
- 事件/页面钩子可用「引用脚本」下拉引用这里写好的脚本，避免重复粘贴；出包时按名字展开源码。

### 打包文件

主列表构建为 `PAYLOAD`；单个 `+ 添加文件/文件夹` 按钮用系统对话框一次混选多个文件与目录，也可把多个文件/文件夹从资源管理器直接拖进列表（支持混合），路径自动归一化、去重、过滤不存在的源。新建向导第 3 步同款交互。底部分架构区可为 `x64/x86/arm64` 指定源目录（多个用分号分隔）；未命中时用通用 `payloadSources`。

### 工程变量

`{变量名}` 的来源。内置可读 `{AppName}/{AppVersion}/{Publisher}/{InstallDir}`；`{LicenseText}` 在工程设置维护。变量名优先于点名绑定。

### 工程设置

产品信息、快捷方式/卸载项开关、许可文本、完成后运行程序、Authenticode 签名配置。升级/维护相关：`EnableComponentModify`、`ShowModifyInControlPanel`、`ConfirmOnUninstall`、`EnableUninstallWizard`、`UpgradePolicy`、`ElevationMode`、`OutputFileName`。

## 2. 构建按钮与产物类型

工具栏「⬡ 构建出包」旁有**产物类型**下拉：

| 选项 | 输出 | 说明 |
|---|---|---|
| 安装包 setup.exe（默认） | `setup.exe` | 可双击安装，需要 stub+runtime |
| 数据容器 setup.pkg（不可安装） | `setup.pkg` | 调试/二次制包中间产物 |
| 安装包 setup.exe + setup.msi | `setup.exe` + `setup.msi` | MSI 需要本机 WiX v4 `wix` CLI |

目录选择框提示与所选类型一致；选可运行包但依赖缺失时输出区强告警，不再静默只给 pkg。构建在后台线程执行，完成后可一键打开产物/目录。

## 3. 属性面板交互约束

- 选中画布控件后，右侧属性/事件面板同步显示当前元素；画布中右键可先命中选中再弹出菜单（复制/粘贴/删除/全选/撤销重做/对齐/层级）。
- 拖元素 8 个角/边手柄缩放时先按手柄几何命中并立即捕获鼠标，焦点不会跳到底层 Card；元素内部仍可正常点选。
- 颜色属性（背景色/文字色/边框色及高级颜色项）输入框后有色块按钮：实心色块显示当前色（空值显示「默认」占位），点击调颜色选择器，右键清空并沿用主题色。
- 固定枚举属性（对齐、字体样式、文本换行、图片拉伸、拉伸方向等）用下拉框直接选；bool 属性（只读/参与 Tab/允许多行/默认勾选）用勾选框，不再手输 true/false。按钮动作/组合框用途用语义下拉（中文标签），不再是裸「变体」文本框。
- 绑定变量/回写变量、事件条件 `when`/回滚/脚本命令、动作条件 `when`、含“变量/占位符”提示的动作参数输入框带 `▾ 变量` 按钮，可从内建变量 + 工程变量中插入，不必盲输。
- 路径类字段（图标、证书、运行程序、工作目录、动作 source/target/path/icon 等）带 `浏览…/选择…` 按钮；目录多选支持一次勾选多个文件夹，也可把文件/文件夹混合拖进载荷列表。
- 滚动属性列表时鼠标划过数字框/下拉框不会误改值：
  - `NumberBox` 只在获得键盘焦点后响应滚轮；未聚焦滚轮交回列表滚动。
  - 属性 ScrollViewer 在隧道阶段拦截未聚焦 `ComboBox` 的滚轮，改为滚动列表；已聚焦时保留原生切换。
- 想用滚轮调数字/切下拉项：先点一下该控件。
- 焦点在属性面板任意输入框（文本/数字/下拉/多行）时，`Delete/Back/方向键/Ctrl+A/C/V/Z/Y` 等全局快捷键一律让位给文本框原生编辑语义，不会误删画布控件或清空选中；打字期间画布重绘也不会把焦点抢回画布。

## 4. 事件编辑弹窗动态布局

- 无动作：只显示引导语，折叠整个动作编辑区。
- Lua 动作：显示「引用脚本」；内联/引用切换提示；引用时源码只读预览。
- cmd / PowerShell：隐藏「引用脚本」，标签改为「命令行 / PowerShell 脚本」，提示明确不支持引用；从 Lua 切过去会清掉残留 ScriptRef。
- 回滚输入框仅在勾选「失败时回滚」或已有回滚内容时显示。

## 5. Studio 修改的验证顺序

1. 编译：`dotnet build src/Sc.Studio/Sc.Studio.csproj -v q`。
2. 单测：`dotnet test tests/Sc.Tests/Sc.Tests.csproj --no-restore`（用单条 `&& echo PASS || echo FAIL` 判定，不要用链式 `%ERRORLEVEL%`）。
3. Release：`dotnet build src/Sc.Studio/Sc.Studio.csproj -c Release -v q`。
4. 同步：`powershell -NoProfile -ExecutionPolicy Bypass -File build\_sync_studio.ps1`。
5. 若改了出包逻辑或运行时，再用 CLI/Studio 重出包并真机验证。
