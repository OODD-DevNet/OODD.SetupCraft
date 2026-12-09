# AI 生成 SetupCraft 工程的强制模板契约

> 目标：其他 AI 不再自由发挥 `setupcraft.json`，一律从本契约和 `assets/ai-safe-project-template/` 复制生成。
> 真源：`src/Sc.Studio/Project/StudioProject.cs`、`ProjectSerializer.cs`、`ProjectValidator.cs`、`StudioBuildService.cs`。

## 1. 一句话铁律

`pages[]` 只管显示，`actions[]` 只管安装。安装包里有没有文件，只看顶层 `actions[]` 和 `payloadSources`，不看页面按钮、不看页面文案、不看 `_build` 快照。

## 2. AI 必须照抄的骨架

起点固定为：

- `docs/skill/assets/ai-safe-project-template/setupcraft.json`
- `docs/skill/assets/ai-safe-project-template/payload/README.txt`

禁止从以下位置抄模板：

- `dist/*/_build/setupcraft.json`：出包快照，不是源模板。
- `build/_e2e*/_build/setupcraft.json`：测试产物，不是源模板。
- `build/_unlua_work/setupcraft.json`：历史上含 `controls`、`asInvoker` 等错误字段，是反面样例。

## 3. 占位符替换表

| 占位符 | 必须替换成 | 规则 |
|---|---|---|
| `{{APP_NAME}}` | 产品名 | 不含路径、不含引号 |
| `{{APP_VERSION}}` | 版本号 | 形如 `1.0.0` |
| `{{PUBLISHER}}` | 发布者 | 公司或组织名 |
| `{{INSTALL_DIR_HINT}}` | 默认安装子目录名 | 不要写完整路径 |
| `{{PAYLOAD_FILE_OR_DIR_ABSOLUTE}}` | 载荷绝对路径 | 必须真实存在；文件或目录均可 |

`payloadSources` 的语义：

- 写单个文件绝对路径：该文件进入 PAYLOAD 包根（安装后在 `{InstallDir}\文件名`）。
- 写目录绝对路径：**该目录自身作为一层子目录进入包根**（安装后在 `{InstallDir}\目录名\文件`）。
  - ⚠️ 极易踩坑：若源是 `E:\build\staging`，文件会落在 `{InstallDir}\staging\MyApp.exe`，
    而不是 `{InstallDir}\MyApp.exe`。此时快捷方式/`registerService.imagePath` 若指向
    `{InstallDir}\MyApp.exe` 就会失效、服务起不来。
  - 想让文件直接落在 `{InstallDir}` 根：**把要安装的文件/子目录逐个写成 `payloadSources` 条目**，
    不要图省事把整个上层目录填一项；或保持快捷方式/服务路径带 `staging\` 前缀。
  - 不要把整个「安装源根目录」直接填进来，先展开到它的下一级。
- 不要写相对路径，不要写 `payload\*`，不要写 `PAYLOAD/`。
- 真正安装动作里 `params.source` 固定写 `payload`，不要写源路径。

## 4. 交付文件最小集

```text
<工程目录>\
  setupcraft.json
  payload\
    README.txt
    <其他需要安装的文件>
```

## 5. 十不准

1. 不准把安装动作写进 `pages[].elements[].events[]`；事件只做 UI/脚本。
2. 不准省略顶层 `actions[]`；没有动作只会得到空壳包。
3. 不准把 `copyFiles.params.source` 写成绝对路径；固定为 `payload`。
4. 不准使用 `controls`、`isEnabled`、`isVisible`、`Pages`、`Actions`、`CopyFiles` 等非真源字段。
5. 不准无意义声明 `features`；没有组件勾选需求就保留空数组，避免组件裁剪把动作裁掉。
6. 不准手写 `_build` 快照或从 `_build` 反向改工程。
7. 不准把 `scriptRef` 塞进安装动作；`scriptRef` 只属于页面事件动作和页面钩子。
8. 不准只写 `scriptRef` 不写 `content`；双写可跨入口工作，Studio/CLI 出包都会展开脚本引用。
9. 不准在顶层 `hooks[]` 写 `kind` / `scriptRef`；顶层钩子只有 `id/point/command/when/continueOnError/actionFilter/timeoutMs`。页面钩子才有 `kind` / `scriptRef`。
10. 不准用 `sc build --force` 掩盖校验错误；先把 `sc validate` 修到 0 Error。

## 6. 标准生成流程

1. 复制 `assets/ai-safe-project-template/` 到目标工程目录。
2. 替换 5 个占位符。
3. 把待安装文件放入 `payload\`。
4. 运行：

```bat
set SC=g:\OpenSoft\OODD.SetupCraft\src\Sc.Cli\bin\Release\net48\sc.exe
%SC% validate <工程目录>\setupcraft.json
%SC% status
%SC% build <工程目录>\setupcraft.json -o <输出目录>
%SC% inspect <输出目录>\setup.exe
%SC% verify <输出目录>\setup.exe
```

5. `validate` 有 Error 不得出包；出现 `setup.pkg` 说明依赖缺失或产物类型选错，不是可运行安装包。

## 7. “文件解析不出来”时的定位顺序

1. 看 `payloadSources`：是否绝对路径？是否真实存在？是否指向文件而不是不存在的父目录？
2. 看 `actions[]`：是否有 `copyFiles`？`kind` 是否全小写驼峰？`source` 是否固定 `payload`？
3. 看 `features`：非空时动作是否被错误裁剪？不需要组件就清空 `features`。
4. 看字段拼写：页面元素是否写成 `enabled/visible`？是否误写 `controls`？
5. 看构建日志：是否有静默跳过载荷路径的警告；不要只看“构建成功”。
6. 看 `sc inspect` / 安装日志：PAYLOAD 是否真的包含目标文件。
7. 装完快捷方式点不开 / 服务起不来：十有八九是目录型 `payloadSources` 套了一层子目录名，
   导致文件在 `{InstallDir}\staging\` 而快捷方式/`imagePath` 指向根——详见 `08-troubleshooting-playbook.md` #17。
   空串参数（`machine:""`/`dedupe:""`/`timeoutMs:""`）静默降级为 false/0 也在 #17。

## 8. 给其他 AI 的强制提示词模板

```text
你是 SetupCraft 工程生成器。必须严格执行：
1. 只从 docs/skill/assets/ai-safe-project-template/setupcraft.json 复制骨架，不自由设计字段。
2. 严格替换 {{APP_NAME}}、{{APP_VERSION}}、{{PUBLISHER}}、{{INSTALL_DIR_HINT}}、{{PAYLOAD_FILE_OR_DIR_ABSOLUTE}}。
3. pages[] 只写界面；真实安装文件必须写顶层 actions[] 的 copyFiles。
4. payloadSources 使用真实存在的绝对路径；copyFiles.params.source 固定写 payload。
4b. payloadSources 填目录时会多套一层目录名，想让文件直接落在安装根目录就逐个列文件，
    别填整个上级目录；快捷方式/服务 imagePath 的路径必须与之一致。
4c. 布尔/超时参数（machine/dedupe/timeoutMs）不要填空串，按需要显式填 true/false 或毫秒数。
5. 不写 features、不写 scriptRef、不写顶层 hooks，除非用户明确提出对应需求。
6. 输出后用 sc validate 校验；有 Error 不得声称完成。
```
