using System;
using System.Collections.Generic;

namespace SetupCraft.Studio.Project
{
    /// <summary>
    /// 一个安装动作参数的字段描述（Studio UI 编辑用，不进 MANIFEST）。
    /// V1 全部参数都是字符串，未来可加取值校验/下拉候选。
    /// </summary>
    public sealed class ActionParamField
    {
        public string Key { get; set; }
        public string Label { get; set; }
        public string DefaultValue { get; set; }
        public string Hint { get; set; }
        /// <summary>多行文本（如配置内容）；ActionParamsDialog 会用多行 TextBox。</summary>
        public bool Multiline { get; set; }
        /// <summary>候选值（非空时渲染下拉，仍允许留空）。</summary>
        public string[] Choices { get; set; }
        /// <summary>可留空字段：校验器不因空值报警（执行器有合理默认或该字段本身可选）。</summary>
        public bool Optional { get; set; }

        public ActionParamField(string key, string label, string defaultValue, string hint)
        {
            Key = key; Label = label; DefaultValue = defaultValue ?? string.Empty; Hint = hint ?? string.Empty;
            Multiline = false; Choices = null; Optional = false;
        }

        public ActionParamField(string key, string label, string defaultValue, string hint, string[] choices)
            : this(key, label, defaultValue, hint)
        {
            Choices = choices;
        }
    }

    /// <summary>
    /// 每种 Studio 动作类型可编辑的参数字段表。
    /// 目的：把"改注册表键名/快捷方式目标/环境变量值只能手改 setupcraft.json"这个缺口补上，
    /// 让主流打包工具都有的"动作属性可配置"在 Studio 里可视化（docs/04 功能边界对齐）。
    /// 纯数据、零 UI 依赖，便于测试。
    /// </summary>
    public static class ActionParamSchema
    {
        private static readonly ActionParamField[] CopyFilesFields = new ActionParamField[]
        {
            new ActionParamField("source", "来源目录", "", "要打包的程序目录（绝对路径，或留空在构建时从其它动作推断）"),
            new ActionParamField("target", "目标目录", "{InstallDir}", "文件安装到哪个目录，支持 {InstallDir} 等变量"),
            new ActionParamField("include", "只包含", "", "分号分隔的相对路径前缀白名单，如 docs\\；留空=全部（组件级可选目录用）") { Optional = true },
            new ActionParamField("exclude", "排除", "", "分号分隔的相对路径前缀黑名单，如 docs\\；exclude 优先于 include（组件级可选目录用）") { Optional = true },
            new ActionParamField("overwrite", "覆盖策略", "always", "always / skipIfExists / ifNewer / ifNewerVersion",
                new string[] { "always", "skipIfExists", "ifNewer", "ifNewerVersion" }) { Optional = true },
            new ActionParamField("onLocked", "占用处理", "fail", "文件被占用时：fail / retry / stopProcess / pendingReboot",
                new string[] { "fail", "retry", "stopProcess", "pendingReboot" }) { Optional = true },
            new ActionParamField("retry", "重试次数", "0", "onLocked=retry 时的重试次数") { Optional = true },
            new ActionParamField("retryIntervalMs", "重试间隔(ms)", "0", "每次重试的间隔毫秒") { Optional = true },
            new ActionParamField("stopProcess", "占用进程名", "", "onLocked=stopProcess 时要终止的进程名（不含 .exe）") { Optional = true }
        };

        private static readonly ActionParamField[] ExtractFilesFields = new ActionParamField[]
        {
            new ActionParamField("source", "载荷来源", "payload", "payload = 安装包内 PAYLOAD 区段（默认）；也可写目录"),
            new ActionParamField("target", "目标目录", "{InstallDir}", "释放到哪个目录"),
            new ActionParamField("include", "只包含", "", "分号分隔的相对路径前缀白名单，如 docs\\；留空=全部（组件级可选目录用）") { Optional = true },
            new ActionParamField("exclude", "排除", "", "分号分隔的相对路径前缀黑名单，如 docs\\；exclude 优先于 include（组件级可选目录用）") { Optional = true },
            new ActionParamField("overwrite", "覆盖策略", "always", "always / skipIfExists / ifNewer / ifNewerVersion",
                new string[] { "always", "skipIfExists", "ifNewer", "ifNewerVersion" }) { Optional = true },
            new ActionParamField("onLocked", "占用处理", "fail", "文件被占用时：fail / retry / stopProcess / pendingReboot",
                new string[] { "fail", "retry", "stopProcess", "pendingReboot" }) { Optional = true }
        };

        private static readonly ActionParamField[] EnsureDirFields = new ActionParamField[]
        {
            new ActionParamField("path", "目录路径", "{InstallDir}\\logs", "递归创建；回滚仅在空目录时删除")
        };

        private static readonly ActionParamField[] DeleteFilesFields = new ActionParamField[]
        {
            new ActionParamField("target", "要删除的文件", "", "单个文件；留空则删除本动作安装时记录的清单") { Optional = true }
        };

        private static readonly ActionParamField[] WriteConfigFields = new ActionParamField[]
        {
            new ActionParamField("target", "配置文件路径", "{InstallDir}\\config\\app.json", "支持变量占位符"),
            new ActionParamField("content", "文件内容", "", "以 UTF-8 无 BOM 写入，支持多行") { Multiline = true, Optional = true }
        };

        private static readonly ActionParamField[] RunFields = new ActionParamField[]
        {
            new ActionParamField("command", "命令行", "", "例：\"{InstallDir}\\setup.exe\" /silent"),
            new ActionParamField("workingDir", "工作目录", "", "空=继承安装器当前目录") { Optional = true },
            new ActionParamField("successCodes", "成功退出码", "0", "逗号分隔的白名单，如 0,3010；默认仅 0") { Optional = true },
            new ActionParamField("timeoutMs", "超时(ms)", "0", "0=不限；超时后终止进程并判失败") { Optional = true },
            new ActionParamField("windowStyle", "窗口样式", "hidden", "normal / hidden / minimized") { Optional = true },
            new ActionParamField("retry", "失败重试次数", "0", "非零时退出码不在白名单则重试") { Optional = true },
            new ActionParamField("retryIntervalMs", "重试间隔(ms)", "0", "每次重试间隔") { Optional = true },
            new ActionParamField("captureVar", "输出存变量", "", "把 stdout/stderr 写入该变量名供后续动作使用") { Optional = true },
            new ActionParamField("compensatingAction", "回滚动作", "", "仅 Run 等自定义动作：如 cmd /c del ...") { Optional = true },
            new ActionParamField("compensation", "回滚命令", "", "compensatingAction=Run 时执行的命令") { Optional = true }
        };

        private static readonly ActionParamField[] WriteRegistryFields = new ActionParamField[]
        {
            new ActionParamField("key", "注册表键", "HKCU\\Software\\{AppName}", "如 HKCU\\Software\\MyApp 或 HKLM\\Software\\MyApp"),
            new ActionParamField("name", "值名称", "InstallPath", "要写入的值名"),
            new ActionParamField("value", "值内容", "{InstallDir}", "值内容，类型由 valueType 决定"),
            new ActionParamField("valueType", "值类型", "string", "string / dword / qword / expandSz / multiSz",
                new string[] { "string", "dword", "qword", "expandSz", "multiSz" }) { Optional = true },
            new ActionParamField("view", "注册表视图", "default", "default / registry64 / registry32（32 位写 64 位视图用 registry64）",
                new string[] { "default", "registry64", "registry32" }) { Optional = true }
        };

        private static readonly ActionParamField[] CreateShortcutFields = new ActionParamField[]
        {
            // 与 CreateShortcutExecutor 的真实参数一致：location=Desktop/StartMenu/绝对路径，path 是引擎内部算出的事实字段。
            new ActionParamField("location", "快捷方式位置", "Desktop", "Desktop / StartMenu / 绝对路径",
                new string[] { "Desktop", "StartMenu" }),
            new ActionParamField("target", "目标文件", "{InstallDir}\\app.exe", "快捷方式指向的可执行文件"),
            new ActionParamField("name", "快捷方式名称", "", "空=取目标文件名；可写 MyApp（自动补 .lnk）") { Optional = true },
            new ActionParamField("arguments", "启动参数", "", "传给目标程序的命令行参数") { Optional = true },
            new ActionParamField("icon", "图标文件", "", "空=用目标程序图标；支持 {InstallDir}") { Optional = true },
            new ActionParamField("workingDir", "工作目录", "", "空=目标文件所在目录") { Optional = true },
            new ActionParamField("description", "备注", "", "快捷方式注释") { Optional = true }
        };

        private static readonly ActionParamField[] SetEnvVarFields = new ActionParamField[]
        {
            new ActionParamField("name", "变量名", "MYAPP_HOME", "要设置的环境变量名"),
            new ActionParamField("value", "变量值", "{InstallDir}", "变量内容，支持变量展开"),
            new ActionParamField("machine", "系统级", "false", "true=系统变量(需提权)，false=当前用户变量",
                new string[] { "false", "true" }) { Optional = true },
            new ActionParamField("mode", "写入模式", "set", "set=覆盖 / append=追加 / prepend=前插",
                new string[] { "set", "append", "prepend" }) { Optional = true },
            new ActionParamField("separator", "分隔符", ";", "append/prepend 时的分隔符，如 PATH 用 ;") { Optional = true },
            new ActionParamField("dedupe", "去重", "true", "追加时是否去除重复条目") { Optional = true }
        };

        private static readonly ActionParamField[] RegisterServiceFields = new ActionParamField[]
        {
            new ActionParamField("name", "服务名", "MyAppSvc", "sc.exe create 使用的服务名"),
            new ActionParamField("imagePath", "可执行路径", "{InstallDir}\\svc.exe", "服务启动的二进制路径"),
            new ActionParamField("displayName", "显示名称", "", "空=同服务名") { Optional = true },
            new ActionParamField("description", "描述", "", "服务描述") { Optional = true },
            new ActionParamField("startType", "启动类型", "auto", "auto / demand / disabled",
                new string[] { "auto", "demand", "disabled" }) { Optional = true },
            new ActionParamField("dependencies", "依赖服务", "", "分号分隔的服务名") { Optional = true },
            new ActionParamField("failureActions", "失败动作", "", "崩溃后动作，如 restart/restart/none（用 / 分隔，可插毫秒数）") { Optional = true },
            new ActionParamField("failureResetSec", "失败重置周期(秒)", "0", "超过该秒数无失败则重置计数，0=不重置") { Optional = true },
            new ActionParamField("failureRestartMs", "重启延迟(ms)", "0", "restart 动作的默认延迟") { Optional = true },
            new ActionParamField("obj", "服务账户", "", "空=LocalSystem；可写 NT AUTHORITY\\NetworkService") { Optional = true },
            new ActionParamField("password", "服务账户密码", "", "配合 obj 使用") { Optional = true }
        };

        private static readonly ActionParamField[] FileAssociationFields = new ActionParamField[]
        {
            new ActionParamField("ext", "扩展名", ".myapp", "要关联的扩展名（含点）"),
            new ActionParamField("progId", "程序标识", "MyApp.File", "关联的 ProgID"),
            new ActionParamField("command", "打开命令", "", "空=默认 \"progId\" \"%1\"；可写 \"{InstallDir}\\app.exe\" \"%1\"") { Optional = true }
        };

        private static readonly ActionParamField[] RegisterUninstallFields = new ActionParamField[]
        {
            new ActionParamField("id", "卸载项 Id", "{AppName}", "卸载注册表子键名"),
            new ActionParamField("name", "显示名称", "{AppName} {AppVersion}", "控制面板“程序和功能”里显示的名字"),
            new ActionParamField("uninstaller", "卸载命令", "{InstallDir}\\uninstall.exe", "卸载程序路径"),
            new ActionParamField("quietUninstaller", "静默卸载命令", "", "空=卸载命令 + /S") { Optional = true },
            new ActionParamField("publisher", "发布者", "{Publisher}", "Publisher 元数据") { Optional = true },
            new ActionParamField("displayVersion", "显示版本", "{AppVersion}", "DisplayVersion 元数据") { Optional = true },
            new ActionParamField("displayIcon", "显示图标", "", "空=用卸载程序图标") { Optional = true },
            new ActionParamField("installLocation", "安装位置", "{InstallDir}", "InstallLocation 元数据") { Optional = true },
            new ActionParamField("estimatedSize", "估算大小(KB)", "", "空=不写 EstimatedSize") { Optional = true },
            new ActionParamField("modifyable", "允许更改/修复", "false", "true=控制面板显示\"更改/修复\"（写 NoModify=0/NoRepair=0 + ModifyPath）") { Optional = true },
            new ActionParamField("confirmOnUninstall", "卸载前确认", "true", "true=非静默卸载弹确认框；/S 显式静默不受影响") { Optional = true }
        };

        private static readonly ActionParamField[] DeleteRegistryValueFields = new ActionParamField[]
        {
            new ActionParamField("key", "注册表键", "HKCU\\Software\\{AppName}", "要删除值所在的键"),
            new ActionParamField("name", "值名称", "", "要删除的值名")
        };

        private static readonly ActionParamField[] DeleteShortcutFields = new ActionParamField[]
        {
            new ActionParamField("path", "快捷方式路径", "", "完整 .lnk 路径；留空则由回滚记录恢复") { Optional = true }
        };

        private static readonly ActionParamField[] RestoreEnvVarFields = new ActionParamField[]
        {
            new ActionParamField("name", "变量名", "", "要恢复/删除的环境变量名"),
            new ActionParamField("machine", "系统级", "false", "true=系统变量，false=用户变量",
                new string[] { "false", "true" }) { Optional = true }
        };

        private static readonly ActionParamField[] UnregisterServiceFields = new ActionParamField[]
        {
            new ActionParamField("name", "服务名", "", "要注销的服务名（sc.exe delete）")
        };

        private static readonly ActionParamField[] UnregisterUninstallFields = new ActionParamField[]
        {
            new ActionParamField("id", "卸载项 Id", "{AppName}", "要注销的卸载注册表子键名")
        };

        /// <summary>取某动作类型的可编辑字段（返回新数组，防止调用方改动共享缓存）。</summary>
        public static ActionParamField[] FieldsFor(string kind)
        {
            ActionParamField[] src;
            if (string.Equals(kind, ActionKinds.CopyFiles, StringComparison.OrdinalIgnoreCase)) src = CopyFilesFields;
            else if (string.Equals(kind, ActionKinds.ExtractFiles, StringComparison.OrdinalIgnoreCase)) src = ExtractFilesFields;
            else if (string.Equals(kind, ActionKinds.EnsureDir, StringComparison.OrdinalIgnoreCase)) src = EnsureDirFields;
            else if (string.Equals(kind, ActionKinds.DeleteFiles, StringComparison.OrdinalIgnoreCase)) src = DeleteFilesFields;
            else if (string.Equals(kind, ActionKinds.WriteConfig, StringComparison.OrdinalIgnoreCase)) src = WriteConfigFields;
            else if (string.Equals(kind, ActionKinds.Run, StringComparison.OrdinalIgnoreCase)) src = RunFields;
            else if (string.Equals(kind, ActionKinds.WriteRegistry, StringComparison.OrdinalIgnoreCase)) src = WriteRegistryFields;
            else if (string.Equals(kind, ActionKinds.CreateShortcut, StringComparison.OrdinalIgnoreCase)) src = CreateShortcutFields;
            else if (string.Equals(kind, ActionKinds.SetEnvVar, StringComparison.OrdinalIgnoreCase)) src = SetEnvVarFields;
            else if (string.Equals(kind, ActionKinds.RegisterService, StringComparison.OrdinalIgnoreCase)) src = RegisterServiceFields;
            else if (string.Equals(kind, ActionKinds.FileAssociation, StringComparison.OrdinalIgnoreCase)) src = FileAssociationFields;
            else if (string.Equals(kind, ActionKinds.RegisterUninstall, StringComparison.OrdinalIgnoreCase)) src = RegisterUninstallFields;
            else if (string.Equals(kind, ActionKinds.DeleteRegistryValue, StringComparison.OrdinalIgnoreCase)) src = DeleteRegistryValueFields;
            else if (string.Equals(kind, ActionKinds.DeleteShortcut, StringComparison.OrdinalIgnoreCase)) src = DeleteShortcutFields;
            else if (string.Equals(kind, ActionKinds.RestoreEnvVar, StringComparison.OrdinalIgnoreCase)) src = RestoreEnvVarFields;
            else if (string.Equals(kind, ActionKinds.UnregisterService, StringComparison.OrdinalIgnoreCase)) src = UnregisterServiceFields;
            else if (string.Equals(kind, ActionKinds.UnregisterUninstall, StringComparison.OrdinalIgnoreCase)) src = UnregisterUninstallFields;
            else src = new ActionParamField[0];

            ActionParamField[] copy = new ActionParamField[src.Length];
            Array.Copy(src, copy, src.Length);
            return copy;
        }

        /// <summary>用字段默认值初始化一个动作的 Params（新增动作时调用）。</summary>
        public static void ApplyDefaults(InstallAction action)
        {
            if (action == null) return;
            foreach (ActionParamField f in FieldsFor(action.Kind))
                if (!action.Params.ContainsKey(f.Key)) action.Params[f.Key] = f.DefaultValue;
        }

        /// <summary>动作列表里显示的简短摘要（取第一个有值的字段）。</summary>
        public static string Summary(InstallAction action)
        {
            if (action == null) return string.Empty;
            ActionParamField[] fields = FieldsFor(action.Kind);
            foreach (ActionParamField f in fields)
            {
                string v;
                if (action.Params.TryGetValue(f.Key, out v) && !string.IsNullOrEmpty(v)) return f.Label + "=" + v;
            }
            return "（未配置参数，双击编辑）";
        }
    }
}
