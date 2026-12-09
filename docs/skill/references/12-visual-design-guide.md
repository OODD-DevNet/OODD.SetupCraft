# 画出好看的安装界面（视觉设计实战）

> 本文只写 SetupCraft **当前真实支持**的美化能力。所有结论以源码为准；文档里出现的「12 套主题/主题编辑器/XAML 编辑/阴影/渐变/动画」多为规划或未实现，不要向用户承诺（见文末「做不到清单」）。

## 1. 先建立正确预期：好看靠什么

SetupCraft 的安装界面是 **640×440 的绝对定位画布 + 主题 preset + 控件 variant**。没有响应式布局、没有自由主题编辑、没有阴影/渐变/图标字体。因此"好看"的可靠路径只有五件事：

1. 选对主题 preset（Light / Dark / HighContrast 三选一）。
2. 用一张 ScCard 做内容底板，内部元素统一留白、对齐、成组。
3. 用 `variant=title/subtitle` 建立标题层级，用实心/描边按钮区分主次操作。
4. 用资源库的图片做品牌点缀（Logo/产品图），配色跟随主题而非乱填。
5. 逐元素只调**运行时真实消费**的样式字段（见第 5 节），调完点「预览」用真主题验收。

## 2. 主题：三套 preset 怎么选

主题是全局基调，工程里只存一个 preset 名（`theme.preset`），Studio「主题」Tab 可下拉切换并实时重建画布。

| preset | 观感 | 适用 |
|---|---|---|
| `Light` | 白底、蓝色主色 `#2F6FEB`、浅灰 alternates、圆角 6 | 默认，绝大多数商业/工具软件 |
| `Dark` | 深灰底 `#1E2229`、亮蓝主色 `#60A5FA`，字体/圆角继承 Light | 开发者工具、游戏、夜间场景 |
| `HighContrast` | 纯黑底、亮黄主色、白边、圆角 0、边框 2px | 无障碍/强对比要求，非美观首选 |

事实边界（务必记住）：
- 只有这三套；`BuiltInThemes.AllNames()` 就是 `["Light","Dark","HighContrast"]`，传未知名回退 `Light`。
- 24 个主题令牌（14 色 + 5 字体 + 5 形状/其它）是只读事实源，**用户不能编辑 token、不能新建主题、不能改 XAML**。Studio 主题 Tab 只给下拉 + 「高级 token 编辑见后续版本」提示。
- 主题 preset 会随包写进 `THEME` 区段，安装向导运行时加载；所以"设计态选的主题"就是"用户看到的主题"。

## 3. 画布与排版：640×440 的秩序感

### 3.1 画布事实

- 根容器是 **Canvas + 绝对定位**：每个元素按 `x/y/width/height` 摆放。元素类型里虽有 Grid/StackPanel 等容器名，但 `PageModel.Elements` 是**平铺列表、无 Children**，运行时不会自动排版——不要承诺响应式或自动流式布局。
- 默认设计尺寸 **640×440**；向导窗口按此尺寸 + Viewbox 等比缩放，所以设计稿在任何屏幕上比例一致。
- 超出设计页的元素会被 `sc validate` 警告。

### 3.2 一套可直接套用的坐标骨架（640×440）

这是内置模板共用的骨架，视觉稳定、留白合理，可作为新页面起点：

| 元素 | x,y,w,h | 说明 |
|---|---|---|
| 内容卡片 ScCard | 24,24,592,392 | 统一底板，四周约 24px 留白 |
| 标题 ScLabel(variant=title) | 56,76,528,48 | 左上主标题，28px Bold |
| 副标题 ScLabel(variant=subtitle) | 56,130,528,28 | 14px 次级灰字 |
| 路径输入框 ScTextBox | 56,200,400,36 | 内容区 |
| 浏览按钮 ScButton(variant=browse) | 466,200,96,36 | 与输入框同高、右对齐 |
| 上一步 ScButton(variant=back) | 400,344,96,40 | 描边次按钮 |
| 下一步/安装 ScButton(variant=next) | 508,344,96,40 | 实心主按钮 |

要点：
- **24px 外边距 + 32px 内边距**（卡片 24 起、内容 56 起）形成稳定节奏。
- **左右成对控件同高、间距一致**（输入框 400 宽 + 10 间隔 + 按钮 96）。
- **底部按钮右对齐**，主按钮在最右，次按钮在其左 108px。

### 3.3 Studio 编辑期辅助（真实存在）

- 拖动、8 个缩放手柄、框选多选、3×3 吸附（SnapTol=6）、方向键微调（1px，Ctrl 10px）。
- 8 种对齐/分布：左/水平居中/右/顶/垂直居中/底/水平分布/垂直分布（选中 ≥2 个生效）；右键菜单与 `Ctrl+Shift+L/E/R/T/M/B/H/J` 快捷键。
- **用吸附和对齐工具排版，不要靠肉眼对像素**——这是"看起来专业"和"看起来随意"的分界线。

## 4. 控件与 variant：语义化外观

### 4.1 按钮 variant（决定外观 + 行为）

| variant | 外观 | 行为 |
|---|---|---|
| `next` | 实心主按钮（主题 Primary） | 翻页 / 开始安装 |
| `finish` | 实心主按钮 | 完成 |
| `browse` | 实心主按钮 | 弹目录框并回写变量（默认 InstallPath） |
| `capability:<kind>` | 实心主按钮 | 点击只登记 pending 能力，安装阶段执行 |
| `back` / `cancel` | **描边次按钮**（Surface 底 + Primary 边） | 上一步 / 取消 |
| `""`（空） | 实心主按钮，无内置命令，配事件用 | — |

设计原则：**一页最多一个实心主按钮**（next/finish/browse 之一），次操作一律 `back/cancel` 描边。多个实心按钮会失去主次。

### 4.2 文本层级

- `ScLabel` 的 `variant=title` → 28px Bold 主色；`variant=subtitle` → 14px 次级灰；其它 → 14px 常规。
- 用 "标题 + 副标题" 两级建立层级，不要靠一堆不同 fontSize 手调。

### 4.3 其它控件

- `ScComboBox` 的 `variant=language` → 语言下拉（语种来自工程 I18N），做多语言安装包时放右上角 `(470,34,130,28)`。
- `ScCheckBox` 做许可确认；`ScProgressBar` 做进度页（高 8、圆角 4、轨道 SurfaceAlt、条 Primary）。
- `Image` 元素 `Source` 支持资源库 `res:Key` / data URI / 本地文件路径，用于 Logo/产品图。
- `ScHyperlinkButton` 运行时只是普通 Button，**没有 variant 外观映射**，别指望它像超链接。

## 5. 逐元素样式：只调真实生效的字段

元素有两类样式入口，调之前确认它运行时真被消费：

### 5.1 强类型样式覆盖字段（留空=沿用主题）

`fontSize`（>0 生效）、`fontWeight`（`bold/semibold/light/normal`）、`background`、`foreground`、`borderBrush`、`borderThickness`（1/2/4 个数值）、`padding`；`cornerRadius` **仅对 Card/Border 生效**。颜色支持 `#RRGGBB` / `#AARRGGBB` / 颜色名。本地值覆盖主题色。

### 5.2 Props 属性袋里安全可用的

- 对齐/尺寸：`Margin`、`HorizontalAlignment`、`VerticalAlignment`、`HorizontalContentAlignment`、`VerticalContentAlignment`、`Min/MaxWidth/Height`。
- 字体/文本：`FontFamily`、`FontStyle`、`TextAlignment`、`TextWrapping`、`LineHeight`、`CharacterSpacing`（目标控件有对应 CLR 属性才生效）。
- `Opacity`（裁剪 0~1）、`ZIndex`、`Tag`、`AutomationId`。
- 图片：`Source` + `Stretch`（None/Fill/Uniform/UniformToFill）+ `StretchDirection`（Both/OnlyUp/OnlyDown）。

### 5.3 好看的配色原则（在主题基调内微调）

- **80/15/5**：主题底色占大面积、次级灰（TextSecondary/SurfaceAlt）占说明与次要块、主色只用于主按钮与焦点强调。
- 强调色优先沿用主题 Primary，别在一个页面混多种高饱和色。
- 文字只用三档：主文字（TextPrimary）、次级（TextSecondary）、禁用（TextDisabled）；别用纯黑纯白硬编码。
- 留白比花哨更重要：元素间距用 8 的倍数（令牌 SpacingUnit=8）。

## 6. 图标与品牌图片

- 页面控件**没有 Icon/Glyph 属性**：要图标就放 `Image` 元素，Source 用资源库 `res:Key`（推荐，随工程走），或 data URI / 文件路径。
- 资源库支持 png/jpg/jpeg/gif/bmp/ico，单文件 ≤4MB；不支持 SVG/图标字体。
- `applicationIcon`（工程设置里的安装包图标 `.ico`）是 **setup.exe 的品牌图标**，影响文件管理器/任务栏，不是页面控件——别和页面 Logo 混为一谈。
- Logo 建议放卡片左上或标题旁，尺寸控制在 48×48 内，避免挤压标题。

## 7. 一个"好看"的欢迎页 JSON 骨架

可直接复制进 `pages[].elements`（配合 `theme.preset="Light"`）：

```json
{
  "id": "welcome", "title": "欢迎安装", "designWidth": 640, "designHeight": 440, "hooks": [],
  "elements": [
    { "id": "card", "type": "ScCard", "variant": "", "text": "", "x": 24, "y": 24, "width": 592, "height": 392, "binding": "", "writeVar": "", "toolTip": "", "enabled": true, "visible": true },
    { "id": "logo", "type": "Image", "variant": "", "text": "", "x": 56, "y": 44, "width": 48, "height": 48, "binding": "", "writeVar": "", "toolTip": "", "enabled": true, "visible": true, "Props": { "Source": "res:logo", "Stretch": "Uniform" } },
    { "id": "headline", "type": "ScLabel", "variant": "title", "text": "欢迎安装 我的应用", "x": 116, "y": 52, "width": 468, "height": 40, "binding": "", "writeVar": "", "toolTip": "", "enabled": true, "visible": true },
    { "id": "subtitle", "type": "ScLabel", "variant": "subtitle", "text": "v{AppVersion} · {Publisher}", "x": 116, "y": 96, "width": 468, "height": 28, "binding": "", "writeVar": "", "toolTip": "", "enabled": true, "visible": true },
    { "id": "pathLabel", "type": "ScLabel", "variant": "", "text": "安装目录", "x": 56, "y": 176, "width": 96, "height": 30, "binding": "", "writeVar": "", "toolTip": "", "enabled": true, "visible": true },
    { "id": "pathBox", "type": "ScTextBox", "variant": "", "text": "C:\\Program Files\\我的应用", "x": 56, "y": 208, "width": 400, "height": 36, "binding": "InstallPath", "writeVar": "InstallPath", "toolTip": "", "enabled": true, "visible": true },
    { "id": "browseBtn", "type": "ScButton", "variant": "browse", "text": "浏览…", "x": 466, "y": 208, "width": 96, "height": 36, "binding": "", "writeVar": "", "toolTip": "", "enabled": true, "visible": true },
    { "id": "hint", "type": "ScLabel", "variant": "subtitle", "text": "✓ 快速安装  ✓ 无捆绑  ✓ 可卸载", "x": 56, "y": 272, "width": 506, "height": 28, "binding": "", "writeVar": "", "toolTip": "", "enabled": true, "visible": true },
    { "id": "backBtn", "type": "ScButton", "variant": "back", "text": "上一步", "x": 400, "y": 344, "width": 96, "height": 40, "binding": "", "writeVar": "", "toolTip": "", "enabled": true, "visible": true },
    { "id": "nextBtn", "type": "ScButton", "variant": "next", "text": "下一步", "x": 508, "y": 344, "width": 96, "height": 40, "binding": "", "writeVar": "", "toolTip": "", "enabled": true, "visible": true }
  ]
}
```

说明：`logo` 的 `res:logo` 需先在「资源库」导入图片并设 Key；不想要 Logo 就删掉该元素，把标题 x 改回 56。

## 8. 做不到清单（别踩坑）

1. **不能编辑主题 token / 写自定义主题 / 编辑 XAML**——只有 Light/Dark/HighContrast 三套 preset。
2. **没有阴影属性**：ScCard 阴影是样式硬编码（Black/5% 透明/Blur 24），工程改不了；「边框与阴影」分组里其实只有 Opacity。
3. **没有渐变**：源码无 LinearGradientBrush 相关样式或属性。
4. **没有动画**：`MotionEasing` 只注入资源字典，未被样式/构建器消费。
5. **Card 圆角固定 4**：主题 CornerRadius=6 对 Card 不生效；强类型 `cornerRadius` 也只对 Card/Border 中的 Border 路径生效，别指望随意改卡片圆角。
6. `HoverBackground/HoverForeground` **不是 hover 色**，只是静态兜底背景/前景；按钮 hover/pressed 色来自主题 token，改不了单按钮。
7. `Interval` 只对 Slider 有效；反射类属性（LineHeight/CharacterSpacing/SelectionBrush 等）目标控件没有就静默忽略。
8. 布局是绝对定位，**没有 Grid/StackPanel 自动排版、没有响应式**；对齐/吸附只是编辑期工具。
9. 没有 Icon/Glyph 属性、没有图标字体、不支持 SVG；图标只能靠 Image + 位图资源。

## 9. AI 出界面时的自检清单

给用户设计/改造安装界面后，逐条自查：

- [ ] 主题 preset 明确（默认 Light；深色/无障碍场景才换）。
- [ ] 每张内容页有一张 ScCard 底板，元素在 24/56 的留白体系内。
- [ ] 标题用 `variant=title`、副标题用 `variant=subtitle`，不靠乱调 fontSize。
- [ ] 一页只有一个实心主按钮，次操作用 `back/cancel` 描边。
- [ ] 成对控件同高、间距 8 的倍数；用对齐/吸附工具排过。
- [ ] 品牌图片走资源库 `res:Key`，尺寸克制；没在页面放 SVG/图标字体。
- [ ] 只用了第 5 节真实生效的样式字段，没向用户承诺阴影/渐变/自定义主题/动画。
- [ ] 在 Studio 点「预览」，用工程真实主题看过一眼；必要时 `sc validate` 确认无越界警告。
