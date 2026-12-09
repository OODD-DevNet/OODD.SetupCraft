using System;
using System.IO;
using Microsoft.Win32;
using SetupCraft.Core.Install;
using SetupCraft.Core.Plan;

namespace SetupCraft.Install
{
    /// <summary>
    /// 平台动作执行器（net40，Windows）。
    /// O41：注册表写入只能由 actions[] 清单驱动 —— 本类每个写操作都来自 PlanAction.Args，
    /// 没有"无条件写注册表"的隐藏路径。非 Windows 平台安全降级为 Ok（不产生副作用）。
    /// </summary>
    internal static class Platform
    {
        public static bool IsWindows { get { return Environment.OSVersion.Platform == PlatformID.Win32NT; } }
        public static ActionResult Skip(string action) { return ActionResult.Ok("非 Windows 平台，已跳过 " + action); }
    }

    public sealed class WriteRegistryExecutor : IActionExecutor
    {
        public string ActionId { get { return ActionIds.WriteRegistry; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            if (!Platform.IsWindows) return Platform.Skip("WriteRegistry");
            string key = action.Arg("key", null);
            string name = action.Arg("name", null);
            string value = action.Arg("value", string.Empty);
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(name))
                return ActionResult.Fail("WriteRegistry 缺少 key/name 参数");
            try
            {
                RegistryView view = RegistryNode.ParseView(action.Arg("view", "default"));
                using (RegistryNode node = RegistryNode.OpenOrCreate(key, view))
                {
                    object old = node.GetValue(name);
                    // 逆动作恢复旧值（含"原本不存在"的情况）
                    ctx.Set("__reg_old_" + Hash(action.IdempotencyKey), RegistryValueCodec.Serialize(old));
                    // Issue #44：记录 view 供回滚在同一视图恢复
                    ctx.Set("__reg_view_" + Hash(action.IdempotencyKey), action.Arg("view", "default"));
                    RegistryValueCodec.Set(node, name, value, action.Arg("valueType", "string"));
                }
                return ActionResult.Ok("注册表已写入：" + key + "\\" + name);
            }
            catch (Exception ex) { return ActionResult.Fail("写注册表失败：" + ex.Message); }
        }

        private static string Hash(string text)
        {
            // 简单稳定的字符串哈希（仅用于 ctx 键，非安全用途）
            unchecked
            {
                int h = 17;
                foreach (char c in text) h = h * 31 + c;
                return ((uint)h).ToString("x8");
            }
        }

        internal static void Restore(string key, string name, string recorded, string view)
        {
            using (RegistryNode node = RegistryNode.OpenOrCreate(key, RegistryNode.ParseView(view)))
                RegistryValueCodec.Restore(node, name, recorded);
        }
    }

    public sealed class DeleteRegistryValueExecutor : IActionExecutor
    {
        public string ActionId { get { return ActionIds.DeleteRegistryValue; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            if (!Platform.IsWindows) return Platform.Skip("DeleteRegistryValue");
            string key = action.Arg("key", null);
            string name = action.Arg("name", null);
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(name)) return ActionResult.Ok("无注册表项需恢复");
            try
            {
                string srcKey = action.IdempotencyKey.Replace("rb:", string.Empty);
                // 复算与 WriteRegistry 相同的哈希键
                int h = 17;
                foreach (char c in srcKey) unchecked { h = h * 31 + c; }
                string recorded = ctx.Get("__reg_old_" + ((uint)h).ToString("x8"), null);
                string view = ctx.Get("__reg_view_" + ((uint)h).ToString("x8"), "default");
                if (recorded != null) WriteRegistryExecutor.Restore(key, name, recorded, view);
                else
                {
                    using (RegistryNode node = RegistryNode.OpenOrCreate(key, RegistryNode.ParseView(view)))
                        node.DeleteValue(name, false);
                }
                return ActionResult.Ok("注册表已恢复：" + key + "\\" + name);
            }
            catch (Exception ex) { return ActionResult.Fail("恢复注册表失败：" + ex.Message); }
        }
    }

    /// <summary>RegistryKey 的薄封装（避免在系统 Registry 类上直接 using 的歧义）。</summary>
    internal sealed class RegistryNode : IDisposable
    {
        private readonly RegistryKey _key;
        private RegistryNode(RegistryKey key) { _key = key; }

        public static RegistryNode OpenOrCreate(string path)
        {
            return OpenOrCreate(path, RegistryView.Default);
        }

        /// <summary>
        /// Issue #44：按 view 打开注册表基键（registry64/registry32/default），
        /// 解决 32 位安装器写 HKLM 被静默重定向到 WOW6432Node 的问题。
        /// </summary>
        public static RegistryNode OpenOrCreate(string path, RegistryView view)
        {
            RegistryHive hive;
            string rest;
            if (path.StartsWith("HKLM\\", StringComparison.OrdinalIgnoreCase) || path.StartsWith("HKEY_LOCAL_MACHINE\\", StringComparison.OrdinalIgnoreCase))
            { hive = RegistryHive.LocalMachine; rest = path.Substring(path.IndexOf('\\') + 1); }
            else if (path.StartsWith("HKCU\\", StringComparison.OrdinalIgnoreCase) || path.StartsWith("HKEY_CURRENT_USER\\", StringComparison.OrdinalIgnoreCase))
            { hive = RegistryHive.CurrentUser; rest = path.Substring(path.IndexOf('\\') + 1); }
            else { hive = RegistryHive.CurrentUser; rest = path; }
            RegistryKey root = RegistryKey.OpenBaseKey(hive, view);
            try { return new RegistryNode(root.CreateSubKey(rest)); }
            finally { root.Close(); }
        }

        /// <summary>把动作参数 view（default/registry64/registry32）解析为 RegistryView。</summary>
        public static RegistryView ParseView(string view)
        {
            if (string.Equals(view, "registry64", StringComparison.OrdinalIgnoreCase)) return RegistryView.Registry64;
            if (string.Equals(view, "registry32", StringComparison.OrdinalIgnoreCase)) return RegistryView.Registry32;
            return RegistryView.Default;
        }

        public object GetValue(string name) { return _key.GetValue(name, null); }
        public void SetValue(string name, string value) { _key.SetValue(name, value); }
        public void SetValue(string name, object value, RegistryValueKind kind) { _key.SetValue(name, value, kind); }
        public void DeleteValue(string name, bool throwOnMissing) { _key.DeleteValue(name, throwOnMissing); }
        public void Dispose() { if (_key != null) _key.Close(); }
    }

    /// <summary>注册表值类型转换：Studio 的 valueType=string/dword/qword/expandSz/multiSz。</summary>
    internal static class RegistryValueCodec
    {
        public static void Set(RegistryNode node, string name, string text, string type)
        {
            string t = string.IsNullOrEmpty(type) ? "string" : type.ToLowerInvariant();
            if (t == "dword")
            {
                uint v;
                if (!uint.TryParse(text, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out v))
                    throw new FormatException("dword 值不是有效无符号整数：" + text);
                node.SetValue(name, v, RegistryValueKind.DWord);
            }
            else if (t == "qword")
            {
                long v;
                if (!long.TryParse(text, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out v))
                    throw new FormatException("qword 值不是有效整数：" + text);
                node.SetValue(name, v, RegistryValueKind.QWord);
            }
            else if (t == "multisz")
                node.SetValue(name, string.IsNullOrEmpty(text) ? new string[0] : text.Split('|'),
                    RegistryValueKind.MultiString);
            else if (t == "expandsz")
                node.SetValue(name, text, RegistryValueKind.ExpandString);
            else
                node.SetValue(name, text, RegistryValueKind.String);
        }

        // 回滚记录带类型标签：d=DWord q=QWord m=MultiString b=Binary s=String/ExpandString。
        // MultiString 用 U+0001 作元素分隔（值本身可能含 '|'，不能用 '|'）。
        private const string Absent = "\0<absent>";
        private const char MultiSep = '\u0001';

        public static string Serialize(object old)
        {
            if (old == null) return Absent;
            if (old is int) return "d:" + ((int)old).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (old is long) return "q:" + ((long)old).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string[] arr = old as string[];
            if (arr != null) return "m:" + string.Join(MultiSep.ToString(), arr);
            byte[] bytes = old as byte[];
            if (bytes != null) return "b:" + Convert.ToBase64String(bytes);
            return "s:" + old.ToString();
        }

        public static void Restore(RegistryNode node, string name, string recorded)
        {
            if (recorded == Absent) { node.DeleteValue(name, false); return; }
            if (string.IsNullOrEmpty(recorded)) { node.SetValue(name, string.Empty, RegistryValueKind.String); return; }
            RegistryValueRecord rec = RegistryValueRecord.Decode(recorded);
            string tag = rec.Kind;
            string payload = rec.Payload;
            try
            {
                switch (tag)
                {
                    case "d":
                        uint d;
                        if (uint.TryParse(payload, System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out d))
                            node.SetValue(name, d, RegistryValueKind.DWord);
                        else node.SetValue(name, payload, RegistryValueKind.String);
                        break;
                    case "q":
                        long q;
                        if (long.TryParse(payload, System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out q))
                            node.SetValue(name, q, RegistryValueKind.QWord);
                        else node.SetValue(name, payload, RegistryValueKind.String);
                        break;
                    case "m":
                        node.SetValue(name, string.IsNullOrEmpty(payload) ? new string[0] : payload.Split(MultiSep),
                            RegistryValueKind.MultiString);
                        break;
                    case "b":
                        node.SetValue(name, Convert.FromBase64String(payload), RegistryValueKind.Binary);
                        break;
                    default:
                        node.SetValue(name, payload, RegistryValueKind.String);
                        break;
                }
            }
            catch (FormatException) { node.SetValue(name, payload, RegistryValueKind.String); }
        }
    }

    /// <summary>回滚值的纯数据解码结果（供单测断言类型标签与载荷，不触碰真实注册表）。</summary>
    internal sealed class RegistryValueRecord
    {
        public string Kind { get; private set; }
        public string Payload { get; private set; }

        private RegistryValueRecord(string kind, string payload) { Kind = kind; Payload = payload; }

        public static RegistryValueRecord Decode(string encoded)
        {
            if (string.IsNullOrEmpty(encoded) || encoded.Length < 2) return new RegistryValueRecord("s", string.Empty);
            return new RegistryValueRecord(encoded.Substring(0, 1), encoded.Substring(2));
        }
    }

    public sealed class CreateShortcutExecutor : IActionExecutor
    {
        public string ActionId { get { return ActionIds.CreateShortcut; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            if (!Platform.IsWindows) return Platform.Skip("CreateShortcut");
            string target = action.Arg("target", null);
            string location = action.Arg("location", "Desktop");
            if (string.IsNullOrEmpty(target)) return ActionResult.Fail("CreateShortcut 缺少 target 参数");
            try
            {
                string folder = ResolveLocation(location);
                if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                string configured = action.Arg("name", string.Empty);
                if (string.IsNullOrEmpty(configured)) configured = Path.GetFileNameWithoutExtension(target);
                if (configured.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                    configured = configured.Substring(0, configured.Length - 4);
                string path = Path.Combine(folder, configured + ".lnk");
                object wsh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                object sc = wsh.GetType().InvokeMember("CreateShortcut",
                    System.Reflection.BindingFlags.InvokeMethod, null, wsh, new object[] { path });
                SetComProperty(sc, "TargetPath", target);
                SetComProperty(sc, "Arguments", action.Arg("arguments", string.Empty));
                string icon = action.Arg("icon", string.Empty);
                if (!string.IsNullOrEmpty(icon)) SetComProperty(sc, "IconLocation", icon);
                string workingDir = action.Arg("workingDir", string.Empty);
                if (string.IsNullOrEmpty(workingDir))
                {
                    try { workingDir = Path.GetDirectoryName(target); }
                    catch (ArgumentException) { workingDir = string.Empty; }
                }
                if (!string.IsNullOrEmpty(workingDir)) SetComProperty(sc, "WorkingDirectory", workingDir);
                SetComProperty(sc, "Description", action.Arg("description", string.Empty));
                sc.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
                ctx.Set("__shortcut_" + action.IdempotencyKey, path);
                return ActionResult.Ok("快捷方式已创建：" + path);
            }
            catch (Exception ex) { return ActionResult.Fail("创建快捷方式失败：" + ex.Message); }
        }

        private static void SetComProperty(object com, string name, string value)
        {
            if (com == null) return;
            try
            {
                com.GetType().InvokeMember(name, System.Reflection.BindingFlags.SetProperty,
                    null, com, new object[] { value ?? string.Empty });
            }
            catch (MissingMemberException) { /* 老版 WScript.Shell 无此属性时安全跳过 */ }
            catch (System.Reflection.TargetInvocationException) { /* 属性不被当前 shell 接受时不影响其余字段 */ }
        }

        private static string ResolveLocation(string location)
        {
            if (string.Equals(location, "Desktop", StringComparison.OrdinalIgnoreCase))
                return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.Equals(location, "StartMenu", StringComparison.OrdinalIgnoreCase))
                return Environment.GetFolderPath(Environment.SpecialFolder.StartMenu);
            return location; // 允许绝对路径
        }
    }

    public sealed class DeleteShortcutExecutor : IActionExecutor
    {
        public string ActionId { get { return ActionIds.DeleteShortcut; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            if (!Platform.IsWindows) return Platform.Skip("DeleteShortcut");
            string path = action.Arg("path", null);
            if (string.IsNullOrEmpty(path))
            {
                string srcKey = action.IdempotencyKey.Replace("rb:", string.Empty);
                path = ctx.Get("__shortcut_" + srcKey, null);
            }
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) { File.Delete(path); return ActionResult.Ok("快捷方式已删除：" + path); }
                return ActionResult.Ok("无需删除快捷方式");
            }
            catch (Exception ex) { return ActionResult.Fail("删除快捷方式失败：" + ex.Message); }
        }
    }

    public sealed class SetEnvVarExecutor : IActionExecutor
    {
        public string ActionId { get { return ActionIds.SetEnvVar; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            string name = action.Arg("name", null);
            string value = action.Arg("value", string.Empty);
            if (string.IsNullOrEmpty(name)) return ActionResult.Fail("SetEnvVar 缺少 name 参数");
            try
            {
                EnvironmentVariableTarget scope = action.Arg("machine", "false") == "true"
                    ? EnvironmentVariableTarget.Machine : EnvironmentVariableTarget.User;
                string old = Environment.GetEnvironmentVariable(name, scope);
                ctx.Set("__env_old_" + name, old ?? EnvVarPolicy.AbsentMarker);
                // Issue #9：mode=append/prepend + 分隔符去重（默认 set 保持整体覆盖语义）。
                string finalValue = EnvVarPolicy.Combine(old, value,
                    action.Arg("mode", EnvVarPolicy.ModeSet),
                    action.Arg("separator", ";"),
                    action.Arg("dedupe", "true") == "true");
                Environment.SetEnvironmentVariable(name, finalValue, scope);
                return ActionResult.Ok("环境变量已设置：" + name);
            }
            catch (Exception ex) { return ActionResult.Fail("设置环境变量失败：" + ex.Message); }
        }
    }

    public sealed class RestoreEnvVarExecutor : IActionExecutor
    {
        public string ActionId { get { return ActionIds.RestoreEnvVar; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            string name = action.Arg("name", null);
            if (string.IsNullOrEmpty(name)) return ActionResult.Ok("无环境变量需恢复");
            try
            {
                string old = ctx.Get("__env_old_" + name, null);
                EnvironmentVariableTarget scope = action.Arg("machine", "false") == "true"
                    ? EnvironmentVariableTarget.Machine : EnvironmentVariableTarget.User;
                Environment.SetEnvironmentVariable(name, old == "\0<absent>" ? null : old, scope);
                return ActionResult.Ok("环境变量已恢复：" + name);
            }
            catch (Exception ex) { return ActionResult.Fail("恢复环境变量失败：" + ex.Message); }
        }
    }

    public sealed class RegisterUninstallExecutor : IActionExecutor
    {
        public string ActionId { get { return ActionIds.RegisterUninstall; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            if (!Platform.IsWindows) return Platform.Skip("RegisterUninstall");
            string id = action.Arg("id", "SetupCraftApp");
            string name = action.Arg("name", "Application");
            string uninstaller = action.Arg("uninstaller", "");
            string quiet = BuildQuietUninstallString(uninstaller,
                action.Arg("quietUninstaller", ""), action.Arg("confirmOnUninstall", "true"));
            try
            {
                using (RegistryNode node = RegistryNode.OpenOrCreate(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + id))
                {
                    node.SetValue("DisplayName", name);
                    node.SetValue("UninstallString", uninstaller);
                    if (!string.IsNullOrEmpty(quiet)) node.SetValue("QuietUninstallString", quiet);
                    RegistryWriteHelper.WriteIfSet(node, "Publisher", action.Arg("publisher", string.Empty));
                    RegistryWriteHelper.WriteIfSet(node, "DisplayVersion", action.Arg("displayVersion", string.Empty));
                    RegistryWriteHelper.WriteIfSet(node, "DisplayIcon", action.Arg("displayIcon", string.Empty));
                    RegistryWriteHelper.WriteIfSet(node, "InstallLocation", action.Arg("installLocation", string.Empty));
                    // 控制面板「程序和功能」底部展示的元数据链接（空=不写，零回归）。
                    RegistryWriteHelper.WriteIfSet(node, "URLInfoAbout", action.Arg("urlInfoAbout", string.Empty));
                    RegistryWriteHelper.WriteIfSet(node, "HelpLink", action.Arg("helpLink", string.Empty));
                    RegistryWriteHelper.WriteIfSet(node, "URLUpdateInfo", action.Arg("urlUpdateInfo", string.Empty));
                    string size = action.Arg("estimatedSize", string.Empty);
                    // Control Panel "Size" column comes from EstimatedSize (KB). When the
                    // project didn't declare one, derive it from the already-installed files
                    // (registerUninstall normally runs after copyFiles) so the column isn't blank.
                    if (string.IsNullOrEmpty(size))
                        size = ComputeEstimatedSizeKb(action.Arg("installLocation", string.Empty), uninstaller);
                    uint kb;
                    if (uint.TryParse(size, System.Globalization.NumberStyles.Integer,
                            System.Globalization.CultureInfo.InvariantCulture, out kb))
                        node.SetValue("EstimatedSize", kb, RegistryValueKind.DWord);
                    // v2.0：控制面板更改入口。modifyable=true 时写 NoModify=0 + ModifyPath
                    // （指向 setup.exe 带 /Set:__requestModify=true），让用户从"程序和功能→更改"
                    // 直接触发组件级增量维护；缺省仍 NoModify=1（零回归）。
                    bool modifyable = string.Equals(action.Arg("modifyable", "false"), "true", StringComparison.OrdinalIgnoreCase);
                    if (modifyable)
                    {
                        node.SetValue("NoModify", 0U, RegistryValueKind.DWord);
                        // 控制面板「修复」入口：modifyable 开启时一并显示修复。
                        // Windows 原生「修复」按钮调用的就是 ModifyPath（无独立 RepairPath），
                        // 指向安装目录内持久 setup.exe —— 用户删掉下载包后修复仍可用。
                        node.SetValue("NoRepair", 0U, RegistryValueKind.DWord);
                        string setup = ResolveModifyPath(action, ctx, uninstaller);
                        if (!string.IsNullOrEmpty(setup))
                            node.SetValue("ModifyPath", BuildModifyCommand(setup, action.Arg("installLocation", null)));
                    }
                    else
                    {
                        node.SetValue("NoModify", 1U, RegistryValueKind.DWord);
                        node.SetValue("NoRepair", 1U, RegistryValueKind.DWord);
                    }
                }
                return ActionResult.Ok("卸载信息已注册：" + id);
            }
            catch (Exception ex) { return ActionResult.Fail("注册卸载信息失败：" + ex.Message); }
        }

        /// <summary>
        /// 构造控制面板「更改/修复」入口的 ModifyPath 命令行。
        /// /D="installDir" 让 bootstrap 把原安装目录作为 dirOverride 写入 bootstrap.info，
        /// launcher 据此预填欢迎页 InstallPath —— 用户不必再手动选回原路径。
        /// /Set:__requestModify=true 请求组件级增量维护。installDir 为空时只带 /Set（向后兼容）。
        /// </summary>
        internal static string BuildModifyCommand(string setup, string installDir)
        {
            string cmd = "\"" + (setup ?? string.Empty).Trim().Trim('"') + "\"";
            if (!string.IsNullOrEmpty(installDir) && installDir.IndexOf('{') < 0)
                cmd += " /D=\"" + installDir.Trim().Trim('"') + "\"";
            return cmd + " /Set:__requestModify=true";
        }

        /// <summary>
        /// 解析控制面板「更改」入口的 ModifyPath。
        /// 关键：用户装完通常删掉下载的 setup.exe，故不能把 ModifyPath 指向原始包（payloadPackage）。
        /// 这里把原始完整包复制一份到安装目录根 setup.exe 作为持久修改载体（bootstrap 自包含，
        /// 从任意位置启动都能重新解压自己的 overlay），ModifyPath 指向这个副本 + /Set:__requestModify=true。
        /// 显式 modifyPath 参数优先级最高；复制失败时回退到「安装目录已有 setup.exe」→「原始包」，不中断安装。
        /// </summary>
        internal static string ResolveModifyPath(PlanAction action, InstallContext ctx, string uninstaller)
        {
            string explicitPath = action.Arg("modifyPath", null);
            if (!string.IsNullOrEmpty(explicitPath)) return explicitPath;

            string dir = null;
            string installLocation = action.Arg("installLocation", null);
            if (!string.IsNullOrEmpty(installLocation) && installLocation.IndexOf('{') < 0)
                dir = installLocation;
            if (string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(uninstaller))
                dir = Path.GetDirectoryName(uninstaller.Trim().Trim('"'));

            string package = ctx == null ? null : ctx.Get("payloadPackage", null);
            if (!string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(package) && File.Exists(package))
            {
                try
                {
                    string durable = Path.Combine(dir, "setup.exe");
                    // 幂等：副本已存在则直接用（升级重装时覆盖为最新包）。
                    File.Copy(package, durable, true);
                    return durable;
                }
                catch { /* 复制失败不中断安装，继续尝试已有副本 */ }
            }
            if (!string.IsNullOrEmpty(dir))
            {
                string existing = Path.Combine(dir, "setup.exe");
                if (File.Exists(existing)) return existing;
            }
            return string.IsNullOrEmpty(package) ? null : package;
        }

        /// <summary>
        /// 未提供 estimatedSize 时按已安装目录实际大小估算 KB（控制面板「大小」列）。
        /// 优先用 installLocation 目录，其次卸载程序所在目录；都不可用返回空串（不写该值）。
        /// 只读、不抛；目录不存在返回空串。
        /// </summary>
        internal static string ComputeEstimatedSizeKb(string installLocation, string uninstaller)
        {
            string dir = null;
            if (!string.IsNullOrEmpty(installLocation) && installLocation.IndexOf('{') < 0 && System.IO.Directory.Exists(installLocation))
                dir = installLocation;
            if (dir == null && !string.IsNullOrEmpty(uninstaller))
            {
                string clean = uninstaller.Trim().Trim('"');
                string parent = System.IO.Path.GetDirectoryName(clean);
                if (!string.IsNullOrEmpty(parent) && System.IO.Directory.Exists(parent)) dir = parent;
            }
            if (dir == null) return string.Empty;
            try
            {
                long bytes = 0;
                foreach (string f in System.IO.Directory.GetFiles(dir, "*", System.IO.SearchOption.AllDirectories))
                {
                    try { bytes += new System.IO.FileInfo(f).Length; }
                    catch { }
                }
                if (bytes <= 0) return string.Empty;
                return ((bytes + 1023) / 1024).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            catch { return string.Empty; }
        }

        /// <summary>
        /// 计算 QuietUninstallString。纯函数便于单测。
        ///  - quietArg 显式指定：原样用（调用方自主，如自定义静默命令）。
        ///  - 否则 confirmOnUninstall=true（安全默认）→ 不带 /S：控制面板/设置应用点卸载走确认框；
        ///    =false → 带 /S 静默（旧行为）。命令行显式 /S 始终静默，不受此值影响。
        /// </summary>
        internal static string BuildQuietUninstallString(string uninstaller, string quietArg, string confirmArg)
        {
            if (!string.IsNullOrEmpty(quietArg)) return quietArg;
            if (string.IsNullOrEmpty(uninstaller)) return string.Empty;
            bool confirm = !string.Equals(confirmArg, "false", StringComparison.OrdinalIgnoreCase);
            return confirm ? uninstaller : uninstaller + " /S";
        }
    }

    internal static class RegistryWriteHelper
    {
        public static void WriteIfSet(RegistryNode node, string name, string value)
        {
            if (!string.IsNullOrEmpty(value)) node.SetValue(name, value);
        }
    }

    public sealed class UnregisterUninstallExecutor : IActionExecutor
    {
        public string ActionId { get { return ActionIds.UnregisterUninstall; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            if (!Platform.IsWindows) return Platform.Skip("UnregisterUninstall");
            string id = action.Arg("id", "SetupCraftApp");
            try
            {
                using (RegistryNode node = RegistryNode.OpenOrCreate(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + id))
                {
                    // 删除整个子键需要原始 RegistryKey；清空全部元数据值即可达到"卸载项消失"效果
                    string[] values = { "DisplayName", "UninstallString", "QuietUninstallString", "Publisher",
                        "DisplayVersion", "DisplayIcon", "InstallLocation", "EstimatedSize", "NoModify", "NoRepair", "ModifyPath",
                        "URLInfoAbout", "HelpLink", "URLUpdateInfo" };
                    foreach (string v in values) node.DeleteValue(v, false);
                }
                return ActionResult.Ok("卸载信息已注销：" + id);
            }
            catch (Exception ex) { return ActionResult.Fail("注销卸载信息失败：" + ex.Message); }
        }
    }

    /// <summary>
    /// 服务注册做实：调用 sc.exe create（binPath= / start= auto）。
    /// 通过 IActionEnvironment 注入进程调用，测试可用 Fake 验证命令而不真改系统。
    /// 回滚动作 UnregisterService 调用 sc.exe delete。
    /// </summary>
    public sealed class RegisterServiceExecutor : IActionExecutor
    {
        private readonly IActionEnvironment _env;
        public RegisterServiceExecutor() : this(new SystemActionEnvironment()) { }
        public RegisterServiceExecutor(IActionEnvironment env) { _env = env; }

        public string ActionId { get { return ActionIds.RegisterService; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            if (!Platform.IsWindows) return Platform.Skip("RegisterService");
            string name = action.Arg("name", null);
            string imagePath = action.Arg("imagePath", null);
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(imagePath))
                return ActionResult.Fail("RegisterService 缺少 name/imagePath 参数");
            string startType = action.Arg("startType", "auto");
            if (string.IsNullOrEmpty(startType)) startType = "auto";
            if (!string.Equals(startType, "auto", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(startType, "demand", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(startType, "disabled", StringComparison.OrdinalIgnoreCase))
                return ActionResult.Fail("服务启动类型无效（auto/demand/disabled）：" + startType);
            // Issue #4：binPath 规范化（{InstallDir} 解析 + 绝对路径 + 空格加引号）。
            string normalizedBinPath = ServiceCommandBuilder.NormalizeBinPath(
                imagePath, ctx == null ? null : ctx.Get("InstallDir", null));
            string arguments = "create \"" + name + "\" binPath= " + normalizedBinPath + " start= " + startType;
            string displayName = action.Arg("displayName", string.Empty);
            if (!string.IsNullOrEmpty(displayName)) arguments += " displayName= \"" + displayName + "\"";
            string dependencies = action.Arg("dependencies", string.Empty);
            if (!string.IsNullOrEmpty(dependencies))
                arguments += " depend= " + dependencies.Replace(';', '/');
            // Issue #4：服务账户（obj=/password=）。
            string obj = action.Arg("obj", string.Empty);
            if (!string.IsNullOrEmpty(obj)) arguments += " obj= \"" + obj + "\"";
            string password = action.Arg("password", string.Empty);
            if (!string.IsNullOrEmpty(password)) arguments += " password= \"" + password + "\"";
            try
            {
                ProcessRunResult r = _env.RunProcess("sc.exe", arguments, null);
                if (r.ExitCode != 0) return ActionResult.Fail("服务注册失败(sc.exe)：" + r.Output.Trim());
                string description = action.Arg("description", string.Empty);
                if (!string.IsNullOrEmpty(description))
                {
                    ProcessRunResult d = _env.RunProcess("sc.exe",
                        "description \"" + name + "\" \"" + description + "\"", null);
                    if (d.ExitCode != 0) return ActionResult.Fail("服务描述设置失败(sc.exe)：" + d.Output.Trim());
                }
                // Issue #4：failure actions（崩溃后自动重启等）。
                int resetSec, restartMs;
                int.TryParse(action.Arg("failureResetSec", "0"), out resetSec);
                int.TryParse(action.Arg("failureRestartMs", "0"), out restartMs);
                string failureArgs = ServiceCommandBuilder.BuildFailureArguments(
                    name, action.Arg("failureActions", string.Empty), resetSec, restartMs);
                if (failureArgs != null)
                {
                    ProcessRunResult f = _env.RunProcess("sc.exe", failureArgs, null);
                    if (f.ExitCode != 0) return ActionResult.Fail("服务 failure 配置失败(sc.exe)：" + f.Output.Trim());
                }
                ctx.Set("__service_" + action.IdempotencyKey, name);
                return ActionResult.Ok("服务已注册：" + name);
            }
            catch (Exception ex) { return ActionResult.Fail("服务注册异常：" + ex.Message); }
        }
    }

    public sealed class UnregisterServiceExecutor : IActionExecutor
    {
        private readonly IActionEnvironment _env;
        public UnregisterServiceExecutor() : this(new SystemActionEnvironment()) { }
        public UnregisterServiceExecutor(IActionEnvironment env) { _env = env; }

        public string ActionId { get { return ActionIds.UnregisterService; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            if (!Platform.IsWindows) return Platform.Skip("UnregisterService");
            string name = action.Arg("name", null);
            if (string.IsNullOrEmpty(name))
            {
                string src = action.IdempotencyKey.Replace("rb:", string.Empty);
                name = ctx.Get("__service_" + src, null);
            }
            if (string.IsNullOrEmpty(name)) return ActionResult.Ok("无服务需注销");
            try
            {
                ProcessRunResult r = _env.RunProcess("sc.exe", "delete \"" + name + "\"", null);
                if (r.ExitCode != 0) return ActionResult.Fail("服务注销失败(sc.exe)：" + r.Output.Trim());
                return ActionResult.Ok("服务已注销：" + name);
            }
            catch (Exception ex) { return ActionResult.Fail("服务注销异常：" + ex.Message); }
        }
    }

    /// <summary>
    /// 文件关联做实：写 HKCR 等价的 HKCU\Software\Classes\&lt;ext&gt; 默认值为 ProgID，
    /// 并创建 &lt;ProgID&gt;\shell\open\command 指向打开命令。回滚删除这两个键。
    /// </summary>
    public sealed class FileAssociationExecutor : IActionExecutor
    {
        private readonly IActionEnvironment _env;
        public FileAssociationExecutor() : this(new SystemActionEnvironment()) { }
        public FileAssociationExecutor(IActionEnvironment env) { _env = env; }

        public string ActionId { get { return ActionIds.FileAssociation; } }

        public static string ClassesKey(string ext)
        {
            if (string.IsNullOrEmpty(ext)) return string.Empty;
            string e = ext.StartsWith(".", StringComparison.Ordinal) ? ext : "." + ext;
            return @"HKCU\Software\Classes\" + e;
        }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            if (!Platform.IsWindows) return Platform.Skip("FileAssociation");
            string ext = action.Arg("ext", null);
            string progId = action.Arg("progId", null);
            if (string.IsNullOrEmpty(ext) || string.IsNullOrEmpty(progId))
                return ActionResult.Fail("FileAssociation 缺少 ext/progId 参数");
            string command = action.Arg("command", "\"" + progId + "\" \"%1\"");
            try
            {
                _env.SetRegistryValue(ClassesKey(ext), "", progId);
                _env.SetRegistryValue(@"HKCU\Software\Classes\" + progId + @"\shell\open\command", "", command);
                ctx.Set("__fileassoc_ext_" + action.IdempotencyKey, ext);
                ctx.Set("__fileassoc_prog_" + action.IdempotencyKey, progId);
                return ActionResult.Ok("文件关联已注册：" + ext + " → " + progId);
            }
            catch (Exception ex) { return ActionResult.Fail("文件关联注册失败：" + ex.Message); }
        }
    }

    public sealed class RemoveFileAssociationExecutor : IActionExecutor
    {
        private readonly IActionEnvironment _env;
        public RemoveFileAssociationExecutor() : this(new SystemActionEnvironment()) { }
        public RemoveFileAssociationExecutor(IActionEnvironment env) { _env = env; }

        public string ActionId { get { return ActionIds.RemoveFileAssociation; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            if (!Platform.IsWindows) return Platform.Skip("RemoveFileAssociation");
            string ext = action.Arg("ext", null);
            string progId = action.Arg("progId", null);
            if (string.IsNullOrEmpty(ext))
            {
                string src = action.IdempotencyKey.Replace("rb:", string.Empty);
                ext = ctx.Get("__fileassoc_ext_" + src, null);
                progId = ctx.Get("__fileassoc_prog_" + src, null);
            }
            if (string.IsNullOrEmpty(ext)) return ActionResult.Ok("无文件关联需移除");
            try
            {
                _env.DeleteRegistryKey(FileAssociationExecutor.ClassesKey(ext));
                if (!string.IsNullOrEmpty(progId))
                    _env.DeleteRegistryKey(@"HKCU\Software\Classes\" + progId);
                return ActionResult.Ok("文件关联已移除：" + ext);
            }
            catch (Exception ex) { return ActionResult.Fail("文件关联移除失败：" + ex.Message); }
        }
    }
}
