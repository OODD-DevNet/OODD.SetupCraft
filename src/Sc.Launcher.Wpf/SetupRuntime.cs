using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using SetupCraft.Core.Context;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Core.Serialization;
using SetupCraft.Core.Text;
using SetupCraft.Install;
using SetupCraft.UI.Abstractions.Theme;

namespace SetupCraft.Launcher.Wpf
{
    /// <summary>
    /// 安装向导编排核心（纯数据、零 WPF 依赖，可单测）。
    /// 从 bootstrap 释放的 work 目录读 MANIFEST.json / PAGES.json / bootstrap.info，
    /// 重建页面与工程上下文，管理多页导航，并在最后一页按页面写入的变量编译并执行 InstallPlan。
    /// </summary>
    public sealed class SetupRuntime
    {
        public ScPageContext Context { get; private set; }
        public List<PageModel> Pages { get; private set; }
        public ManifestDocument Document { get; private set; }
        public int CurrentPageIndex { get; private set; }
        public bool Silent { get; private set; }
        /// <summary>交互安装走后台线程（默认关闭以保持库调用/测试的同步语义）；宿主 App 在显示向导前置 true。</summary>
        public bool AsyncInstall { get; set; }
        public InstallOutcome LastOutcome { get; private set; }
        /// <summary>工程主题（来自 THEME.json 的 preset）——Wizard 与 Studio 画布共用，保证 WYSIWYG。</summary>
        public ScThemeTokens Theme { get; private set; }

        /// <summary>Issue #45：协作式取消令牌（安装中 Cancel 请求，事务在安全点检查）。</summary>
        private readonly InstallCancellationToken _cancellation = new InstallCancellationToken();
        /// <summary>是否已请求取消（供 UI 显示"正在取消…"与禁用重复点击）。</summary>
        public bool CancelRequested { get { return _cancellation.IsCancellationRequested; } }

        public event EventHandler PageChanged;
        public event EventHandler<InstallEventArgs> InstallFinished;
        /// <summary>
        /// 中途已安装完成（install variant）后，设计页 finish 按钮请求宿主直接关窗。
        /// 有订阅者时 Finish() 不再 ShowCompletion()，避免设计页 finish 与宿主完成页重复出现。
        /// 无订阅者（headless/无 UI 宿主）回落 ShowCompletion()，保持既有完成态语义可测。
        /// </summary>
        public event EventHandler CloseRequested;

        private string _workDir;
        private string _journalDir;
        /// <summary>Issue #37：跨重启稳定的 journal 路径（基于 setup.exe 路径哈希）。</summary>
        private string _journalPath;
        private string _payloadDir;
        /// <summary>setup.exe 自身路径：安装时直接从其 PAYLOAD 区段流式解压到目标目录。</summary>
        private string _packagePath;
        /// <summary>窗口/任务栏图标来源：bootstrap.info 的 packagePath（setup.exe 已写入品牌图标）。</summary>
        public string PackagePath { get { return _packagePath; } }
        /// <summary>Issue #6/S13：PAYLOAD 解压后原始大小（bootstrap.info payloadBytes），用于真实磁盘预检。</summary>
        private long _payloadBytes = -1;

        // Issue #37：中断恢复——启动检测到的未提交 journal 与续装决策。
        /// <summary>检测到的残留 journal 状态（未提交且未完成）；null=无残留/无需续装。</summary>
        public Journal.JournalState PendingResumeState { get; private set; }
        public ResumeJournalPolicy.Decision ResumeDecision { get; private set; }
        /// <summary>宿主可注入的交互询问（返回 true=续装 / false=全新安装）；null=按 ResumeDecision 自动处理（静默策略）。</summary>
        public Func<Journal.JournalState, bool> ResumePrompt { get; set; }
        private PageHookEngine _pageHooks;
        /// <summary>Lua 受约束引擎（2026-11-19）；无脚本工程为 null，零行为变化。</summary>
        private SetupCraft.Scripting.LuaEngine _lua;
        private List<SetupCraft.Core.Install.ScriptEntry> _luaScripts;
        /// <summary>U7：脚本内 OnEvent 动态订阅的事件处理器表（eventName → Lua 函数名）。</summary>
        private readonly Dictionary<string, string> _dynamicHandlers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>"我同意"勾选框所在页的索引；-1=工程没有许可页（零门槛）。</summary>
        private int _licensePageIndex = -1;
        private int _passwordPageIndex = -1;
        private string _expectedPassword = string.Empty;
        /// <summary>U32：install variant 按钮触发的「向导中途安装」进行中标志。</summary>
        private bool _installInWizard;
        /// <summary>U32：向导中途安装已成功（后续页继续，末页 Finish 只关窗不再重复安装）。</summary>
        private bool _installDoneInWizard;

        /// <summary>找到首个写入 InstallPasswordInput 的页索引（安装密码门禁的判据）。</summary>
        private static int FindPasswordGatePage(List<PageModel> pages)
        {
            for (int i = 0; i < pages.Count; i++)
            {
                PageModel page = pages[i];
                if (page == null || page.Elements == null) continue;
                foreach (PageElement e in page.Elements)
                {
                    if (e == null || e.Type != ElementTypes.PasswordBox) continue;
                    string key = (e.WriteVar ?? e.Binding ?? string.Empty).Trim().Trim('{', '}');
                    if (string.Equals(key, "InstallPasswordInput", StringComparison.OrdinalIgnoreCase)) return i;
                }
            }
            return -1;
        }

        /// <summary>找到首个包含写入 LicenseAccepted 勾选框的页索引（许可门禁的判据）。</summary>
        private static int FindLicenseGatePage(List<PageModel> pages)
        {
            for (int i = 0; i < pages.Count; i++)
            {
                PageModel page = pages[i];
                if (page == null) continue;
                foreach (PageElement e in page.Elements)
                {
                    if (e == null || e.Type != ElementTypes.CheckBox) continue;
                    string key = (e.Binding ?? e.WriteVar ?? string.Empty).Trim().Trim('{', '}');
                    if (string.Equals(key, "LicenseAccepted", StringComparison.OrdinalIgnoreCase)) return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// 是否因未勾选许可而阻止前进（供命令 canExecute 与宿主按钮共用）。
        /// 仅在到达许可页"之后"才生效——欢迎页在许可页之前，用户还没看到协议，不能提前拦。
        /// </summary>
        public bool LicenseGateBlocking
        {
            get { return _licensePageIndex >= 0 && CurrentPageIndex >= _licensePageIndex && !Context.LicenseAccepted; }
        }

        /// <summary>
        /// 安装密码门禁：工程变量 InstallPassword 非空且页面含 InstallPasswordInput 输入框时，
        /// 到达该页之后必须输入正确密码才能前进。静默安装放行（企业无人值守）。
        /// 注意这是防误装的轻量门禁，非安全认证——密码明文存于工程/MANIFEST。
        /// </summary>
        public bool PasswordGateBlocking
        {
            get
            {
                if (Silent || string.IsNullOrEmpty(_expectedPassword) || _passwordPageIndex < 0) return false;
                if (CurrentPageIndex < _passwordPageIndex) return false;
                object input = Context.GetVariable("InstallPasswordInput");
                return !string.Equals(input == null ? string.Empty : input.ToString(), _expectedPassword, StringComparison.Ordinal);
            }
        }

        public SetupRuntime()
        {
            Pages = new List<PageModel>();
            Context = new ScPageContext();
            CurrentPageIndex = 0;
            // 默认用真实命令执行器；测试/宿主可经 SetHookExecutor 注入替身。
            // U15：Lua 页面钩子走同一个 LuaEngine（Execute 执行脚本体），失败按 ContinueOnError 决定导航。
            _pageHooks = new PageHookEngine(new RunHookExecutor(), ExecuteLuaHook);
            // U10：无 UI 路径也有本地化/状态/数据交互能力；WizardWindow 会在此基础上叠加控件操作。
            EventBindingsConfigurator = ConfigureDefaultApiBindings;
        }

        /// <summary>注入页面钩子执行器（null=跳过页面钩子，只记日志）。</summary>
        public void SetHookExecutor(IHookExecutor executor)
        {
            _pageHooks = new PageHookEngine(executor, ExecuteLuaHook);
        }

        /// <summary>U15：执行 Lua 页面钩子的源码（出包时由 ScriptRef 展开到 Command）。</summary>
        private SetupCraft.Core.Plan.HookResult ExecuteLuaHook(SetupCraft.Core.Plan.PlanHook hook, InstallContext ctx)
        {
            if (_lua == null) return new SetupCraft.Core.Plan.HookResult(false, "Lua 引擎未初始化（工程无脚本）");
            if (string.IsNullOrEmpty(hook == null ? null : hook.Command))
                return new SetupCraft.Core.Plan.HookResult(false, "Lua 钩子源码为空：" + (hook == null ? "" : hook.Id));
            try
            {
                SetupCraft.Scripting.LuaRunResult r = _lua.Execute(hook.Command, hook.TimeoutMs, 0);
                return new SetupCraft.Core.Plan.HookResult(r.Success, r.Success ? "Lua 钩子执行完成" : (r.Error ?? "Lua 钩子失败"));
            }
            catch (Exception ex) { return new SetupCraft.Core.Plan.HookResult(false, "Lua 钩子异常：" + ex.Message); }
        }

        /// <summary>从 work 目录加载工程数据（MANIFEST/PAGES/bootstrap.info）。</summary>
        public static SetupRuntime Load(string workDir)
        {
            if (string.IsNullOrEmpty(workDir) || !Directory.Exists(workDir))
                throw new DirectoryNotFoundException("bootstrap 工作目录不存在：" + workDir);

            SetupRuntime rt = new SetupRuntime();
            rt._workDir = workDir;
            rt.Theme = BuiltInThemes.Light(); // 缺省主题，随后用 THEME.json 覆盖

            // bootstrap.info（静默 / 目录覆盖 / 日志）
            string infoPath = Path.Combine(workDir, "bootstrap.info");
            string dirOverride = string.Empty;
            string language = string.Empty;
            System.Collections.Generic.List<string> varOverrides = new System.Collections.Generic.List<string>();
            if (File.Exists(infoPath))
            {
                foreach (string line in File.ReadAllLines(infoPath))
                {
                    // Issue #34：setvar:NAME=VALUE 行（先于普通 k=v 处理，避免 NAME 被当键）
                    if (line.StartsWith("setvar:", StringComparison.OrdinalIgnoreCase))
                    {
                        varOverrides.Add(line.Substring(7));
                        continue;
                    }
                    int i = line.IndexOf('=');
                    if (i < 0) continue;
                    string k = line.Substring(0, i).Trim();
                    string v = line.Substring(i + 1).Trim();
                    if (k == "silent") rt.Silent = string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
                    else if (k == "dirOverride") dirOverride = v;
                    else if (k == "payloadDir") rt._payloadDir = v;
                    else if (k == "packagePath") rt._packagePath = v;
                    else if (k == "payloadBytes")
                    {
                        long pb;
                        if (long.TryParse(v, out pb) && pb > 0) rt._payloadBytes = pb;
                    }
                    else if (k == "language") language = v;
                }
            }
            // bootstrap 未写 payloadDir 时按约定回退到 work/payload（与 Sc.Bootstrap 释放位置一致）
            if (string.IsNullOrEmpty(rt._payloadDir))
                rt._payloadDir = Path.Combine(workDir, "payload");

            // MANIFEST（项目元数据 + 可执行动作清单）
            string manifestPath = Path.Combine(workDir, "MANIFEST.json");
            rt.Document = File.Exists(manifestPath)
                ? ManifestSerializer.Deserialize(File.ReadAllText(manifestPath, Encoding.UTF8))
                : new ManifestDocument();

            // THEME（工程主题预设）——与 Studio 画布/预览同源，保证向导与所见一致
            string themePath = Path.Combine(workDir, "THEME.json");
            if (File.Exists(themePath))
            {
                try
                {
                    JsonValue themeRoot = JsonParser.Parse(File.ReadAllText(themePath, Encoding.UTF8));
                    string preset = themeRoot == null ? null : themeRoot.GetString("preset", null);
                    if (!string.IsNullOrEmpty(preset)) rt.Theme = BuiltInThemes.ByName(preset);
                }
                catch (Exception)
                {
                    // 主题文件损坏时维持缺省 Light，不阻断安装
                }
            }

            // I18N（可选）：设计页"整句映射"翻译表；损坏/缺失时内置词表与原文照常工作。
            string i18nPath = Path.Combine(workDir, "I18N.json");
            if (File.Exists(i18nPath))
            {
                try { ScLocalization.LoadProjectTable(File.ReadAllText(i18nPath, Encoding.UTF8)); }
                catch (Exception) { }
            }
            // Issue #29：首次启动按 OS/用户 UI 语言自动匹配；用户偏好与 /LANG= 依次覆盖（优先级递增）。
            ScLocalization.AutoDetectFromCurrentUICulture();
            ScLocalization.LoadUserPreference();
            if (!string.IsNullOrEmpty(language)) ScLocalization.SetLanguage(language);

            // PAGES（逐页 JSON 数组）
            string pagesPath = Path.Combine(workDir, "PAGES.json");
            rt.LoadPages(File.Exists(pagesPath) ? File.ReadAllText(pagesPath, Encoding.UTF8) : "{\"pages\":[]}");

            // 构造页面上下文（真实元数据）
            ScPageContext ctx = rt.Context;
            ctx.AppName = rt.Document.AppName;
            ctx.AppVersion = rt.Document.AppVersion;
            ctx.Publisher = rt.Document.Publisher;
            ctx.InstallPath = string.IsNullOrEmpty(dirOverride)
                ? DefaultInstallPath(rt.Document)
                : dirOverride;

            // Issue #38：系统要求预检（最低 OS 版本 + 架构白名单）。不满足则拒绝安装。
            string minOs, archSpec;
            rt.Document.Manifest.Variables.TryGetValue("__minOsVersion", out minOs);
            rt.Document.Manifest.Variables.TryGetValue("__architectures", out archSpec);
            if (!string.IsNullOrEmpty(minOs) || !string.IsNullOrEmpty(archSpec))
            {
                SystemFacts facts = SystemFacts.Detect();
                string curOs = facts.OSVersionString;
                string curArch = facts.Get("arch");
                List<string> archList = string.IsNullOrEmpty(archSpec)
                    ? null : new List<string>(archSpec.Split(';'));
                if (!SystemRequirementPolicy.IsOsAtLeast(curOs, minOs) ||
                    !SystemRequirementPolicy.IsArchAllowed(curArch, archList))
                {
                    string req = (string.IsNullOrEmpty(minOs) ? "" : "Windows " + minOs + " 或更高")
                        + (string.IsNullOrEmpty(archSpec) ? "" : (string.IsNullOrEmpty(minOs) ? "" : "、") + "架构 " + archSpec);
                    string cur = "当前：Windows " + curOs + " / " + curArch;
                    // 抛异常 → 宿主 App 显示友好拒绝页，不执行任何安装动作；静默模式由宿主映射为约定退出码。
                    throw new InvalidOperationException("SYSTEM_REQUIREMENT_FAIL: 系统不满足最低要求。需要 "
                        + req + "；" + cur);
                }
            }

            // 工程变量灌入页面上下文：让页面文本中的 {Var}（如 {SupportSite}/{InstallDir}）可展开。
            // 与 BuildInstallContext 同源——页面显示与安装执行取同一份变量集，避免"显示占位符"。
            foreach (KeyValuePair<string, string> kv in rt.Document.Manifest.Variables)
                if (!string.IsNullOrEmpty(kv.Key)) ctx.SetVariable(kv.Key, kv.Value);
            // Issue #34：命令行 /Set:NAME=VALUE 覆盖（优先级最高，在变量展开前生效）。
            // InstallDir 覆盖时同步 InstallPath，保证目录类变量一致。
            foreach (string spec in varOverrides)
            {
                int eq = spec.IndexOf('=');
                if (eq <= 0) continue;
                string name = spec.Substring(0, eq).Trim();
                string value = spec.Substring(eq + 1);
                if (string.IsNullOrEmpty(name)) continue;
                ctx.SetVariable(name, value);
                if (string.Equals(name, "InstallDir", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(value))
                    ctx.InstallPath = value;
            }
            // 目录浏览按钮按“父目录 + 工程默认目录名”生成最终安装路径；
            // installDirHint 在 MANIFEST.project 中，显式注入上下文供 Builder 读取。
            string installDirHint = rt.Document.InstallDirHint;
            if (string.IsNullOrEmpty(installDirHint)) installDirHint = rt.Document.AppName;
            if (string.IsNullOrEmpty(installDirHint)) installDirHint = "SetupCraftApp";
            ctx.SetVariable("__installDirHint", installDirHint);
            // 「选择父目录后自动追加默认目录名」开关（MANIFEST.project.appendDirNameOnBrowse）。
            ctx.SetVariable("__appendDirNameOnBrowse", rt.Document.AppendDirNameOnBrowse);
            ctx.SetVariable("InstallPath", ctx.InstallPath);
            ctx.SetVariable("InstallDir", ctx.InstallPath);
            ctx.SetVariable("AppName", ctx.AppName);
            ctx.SetVariable("AppVersion", ctx.AppVersion);
            ctx.SetVariable("Publisher", ctx.Publisher);

            // 组件默认选择：MANIFEST 里 SelectedComponents 已含全量（出包时写入）
            foreach (string c in rt.Document.Manifest.SelectedComponents)
                if (!ctx.SelectedComponents.Contains(c)) ctx.SelectedComponents.Add(c);

            // 许可门禁：页面含"我同意"勾选框时，未勾选前禁止前进/安装（canExecute 让按钮变灰）
            rt._licensePageIndex = FindLicenseGatePage(rt.Pages);
            ctx.LicenseAccepted = false; // 许可默认未接受，必须用户显式勾选

            // 安装密码门禁：工程变量 InstallPassword 非空 + 页面含 InstallPasswordInput 时启用
            rt._passwordPageIndex = FindPasswordGatePage(rt.Pages);
            object expected = ctx.GetVariable("InstallPassword");
            rt._expectedPassword = expected == null ? string.Empty : expected.ToString();

            // 命令绑定：Next 前进/触发安装，Back 后退，Cancel 结束
            ScDelegateCommand next = new ScDelegateCommand(
                delegate(object p) { rt.OnNext(); },
                delegate(object p) { return !rt.LicenseGateBlocking && !rt.PasswordGateBlocking; });
            ctx.NextCommand = next;
            ctx.BackCommand = new ScDelegateCommand(delegate(object p) { rt.Back(); });
            ctx.CancelCommand = new ScDelegateCommand(delegate(object p) { rt.Cancel(); });
            // 完成按钮真正关闭安装器（旧版误绑 Cancel：非 Wizard 阶段 Cancel 直接 return，点不动）。
            ctx.FinishCommand = new ScDelegateCommand(delegate(object p) { rt.Finish(); });
            // U32：install variant 按钮——在当前页立即触发安装，装完继续走后续自定义页。
            ScDelegateCommand install = new ScDelegateCommand(
                delegate(object p) { rt.TriggerInstallInWizard(); },
                delegate(object p) { return rt._installInWizard == false && !rt.LicenseGateBlocking && !rt.PasswordGateBlocking; });
            ctx.InstallCommand = install;
            // 勾选许可后刷新 Next/Install 的可用态：任何变量变化都重新查询 CanExecute（幂等、开销极小）
            ctx.VariableChanged += delegate(object s, EventArgs e) { next.RaiseCanExecuteChanged(); install.RaiseCanExecuteChanged(); };

            rt._journalDir = workDir;
            rt.InitResumeState();
            rt.InitLua(workDir);
            return rt;
        }

        /// <summary>
        /// 初始化 Lua 脚本引擎（2026-11-19）：读 work/SCRIPTS.json，建白名单 API 桥，
        /// 由 SetupRuntime 在 on_load / on_before_install 等钩子时机调用（沙箱+超时护栏）。
        /// </summary>
        private void InitLua(string workDir)
        {
            try
            {
                string path = Path.Combine(workDir, "SCRIPTS.json");
                if (!File.Exists(path)) return;
                JsonValue root = JsonParser.Parse(File.ReadAllText(path, Encoding.UTF8));
                JsonValue arr = root == null ? null : root.Get("scripts");
                if (arr == null || arr.Kind != JsonValue.JsonKind.Array || arr.ArrayValue.Count == 0) return;

                _luaScripts = new List<SetupCraft.Core.Install.ScriptEntry>();
                foreach (JsonValue sj in arr.ArrayValue)
                    _luaScripts.Add(new SetupCraft.Core.Install.ScriptEntry
                    {
                        Name = sj.GetString("name", string.Empty),
                        Source = sj.GetString("source", string.Empty),
                        TimeoutMs = (int)sj.GetNumber("timeoutMs", 0),
                        MaxMemoryMb = (int)sj.GetNumber("maxMemoryMb", 0)
                    });

                SetupCraft.Scripting.LuaHostApi api = new SetupCraft.Scripting.LuaHostApi();
                api.Log = delegate(string m) { LuaLog("Lua: " + m); };
                api.GetVar = delegate(string n) { object v = Context.GetVariable(n); return v == null ? string.Empty : v.ToString(); };
                api.SetVar = delegate(string n, string v) { Context.SetVariable(n, v); };
                // Lua 导航能力：向导状态机由宿主控制，脚本只记意图，不越权跳转（安全边界）。
                api.Navigate = delegate(string pageId) { LuaLog("Lua 导航请求：" + (pageId ?? "")); };
                api.UiText = delegate(string k) { return SetupCraft.Core.Text.ScLocalization.T(k); };
                api.Capability = delegate(string kind, string pars)
                {
                    // 只写 pending 队列（O41 显示≠安装）：真正执行在安装阶段 CapabilityQueue 统一并入计划。
                    Context.SetVariable(SetupCraft.Core.Install.CapabilityCatalog.PendingVarPrefix + kind,
                        string.IsNullOrEmpty(pars) ? "{}" : pars);
                    return SetupCraft.Core.Install.CapabilityCatalog.Find(kind) != null;
                };
                // v1.3.4 检测语义：只读存在性探测。只回 bool（不回内容/不枚举路径），
                // 探测结果由脚本 SetVar 写变量，供 prerequisite 的 when 在运行期 Compile 时消费。
                api.FileExists = delegate(string probePath)
                {
                    try { return !string.IsNullOrWhiteSpace(probePath) && (File.Exists(probePath) || Directory.Exists(probePath)); }
                    catch (Exception) { return false; }
                };
                api.RegExists = delegate(string keyPath, string valueName)
                {
                    try
                    {
                        string p = (keyPath ?? string.Empty).Trim();
                        Microsoft.Win32.RegistryKey regRoot = null;
                        string sub = string.Empty;
                        if (p.StartsWith("HKLM\\", StringComparison.OrdinalIgnoreCase) ||
                            p.StartsWith("HKEY_LOCAL_MACHINE\\", StringComparison.OrdinalIgnoreCase))
                        {
                            regRoot = Microsoft.Win32.Registry.LocalMachine;
                            sub = p.Substring(p.IndexOf('\\') + 1);
                        }
                        else if (p.StartsWith("HKCU\\", StringComparison.OrdinalIgnoreCase) ||
                                 p.StartsWith("HKEY_CURRENT_USER\\", StringComparison.OrdinalIgnoreCase))
                        {
                            regRoot = Microsoft.Win32.Registry.CurrentUser;
                            sub = p.Substring(p.IndexOf('\\') + 1);
                        }
                        if (regRoot == null) return false;
                        using (Microsoft.Win32.RegistryKey k = regRoot.OpenSubKey(sub))
                        {
                            if (k == null) return false;
                            if (string.IsNullOrWhiteSpace(valueName)) return true;
                            return k.GetValue(valueName) != null;
                        }
                    }
                    catch (Exception) { return false; }
                };
                _lua = new SetupCraft.Scripting.LuaEngine(api);

                // on_load：加载脚本并调用一次（如初始化变量）。
                foreach (SetupCraft.Core.Install.ScriptEntry s in _luaScripts)
                {
                    if (s == null || string.IsNullOrWhiteSpace(s.Source)) continue;
                    SetupCraft.Scripting.LuaRunResult loaded = _lua.Load(s.Source, s.TimeoutMs, s.MaxMemoryMb);
                    if (!loaded.Success)
                        LuaLog("Lua 脚本加载失败（" + (s.Name ?? "") + "）：" + loaded.Error);
                }
                CallLuaHook(SetupCraft.Core.Install.ScriptHooks.OnLoad, null);
            }
            catch (Exception ex)
            {
                LuaLog("Lua 初始化失败（已跳过脚本，不影响安装）：" + ex.Message);
                _lua = null;
            }
        }

        private void LuaLog(string line)
        {
            Context.Log = string.IsNullOrEmpty(Context.Log) ? line : Context.Log + Environment.NewLine + line;
        }

        /// <summary>
        /// U7/U10：宿主注入脚本能力。构造时已预置默认（本地化/状态/数据交互），
        /// WizardWindow 先叠加 UI 控件操作再注入；每次事件派发都基于当前 EventContext 调用。
        /// </summary>
        public Action<SetupCraft.Scripting.LuaApiBindings> EventBindingsConfigurator { get; set; }

        /// <summary>
        /// U10：安装包场景的默认脚本宿主语义——UiText 走工程本地化；GetState 补
        /// progress/licenseAccepted/installDir/currentPage（null 交回内建 event/scope/phase/pageId）；
        /// ReadTag/WriteTag 无 PLC 点位概念，明确等价于工程变量读写。
        /// </summary>
        public void ConfigureDefaultApiBindings(SetupCraft.Scripting.LuaApiBindings b)
        {
            if (b == null) return;
            b.UiTextHandler = delegate(string key)
            {
                string v = SetupCraft.Core.Text.ScLocalization.T(key);
                return string.IsNullOrEmpty(v) ? (key ?? string.Empty) : v;
            };
            b.StateReader = delegate(string key)
            {
                if (string.Equals(key, "progress", StringComparison.OrdinalIgnoreCase))
                    return Context.Progress.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (string.Equals(key, "licenseAccepted", StringComparison.OrdinalIgnoreCase))
                    return Context.LicenseAccepted ? "true" : "false";
                if (string.Equals(key, "installDir", StringComparison.OrdinalIgnoreCase))
                    return Context.InstallPath ?? string.Empty;
                if (string.Equals(key, "currentPage", StringComparison.OrdinalIgnoreCase))
                    return CurrentPage == null ? string.Empty : (CurrentPage.Id ?? string.Empty);
                return null; // 交回 LuaApiBindings 内建的 event/scope/phase/pageId
            };
            b.TagReader = delegate(string name)
            {
                object v = Context.GetVariable(name);
                return v == null ? string.Empty : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
            };
            b.TagWriter = delegate(string name, string value)
            {
                if (!string.IsNullOrEmpty(name)) Context.SetVariable(name, value);
            };
        }

        /// <summary>
        /// U6/U7：构造统一事件动作派发器（cmd/powershell/lua 三执行器齐备），供 UI 生命周期与钩子共用。
        /// </summary>
        public SetupCraft.Install.EventActionDispatcher CreateEventDispatcher()
        {
            SetupCraft.Install.EventActionDispatcher d = new SetupCraft.Install.EventActionDispatcher();
            SetupCraft.Scripting.LuaActionExecutor lua = new SetupCraft.Scripting.LuaActionExecutor();
            lua.BindingConfigurator = EventBindingsConfigurator;
            d.Register(lua);
            return d;
        }

        /// <summary>
        /// U6/U9：把 PageElement 的事件绑定转成 EventContext 并派发（供 ScBuilder.LifecycleEventHook 注入）。
        /// 结果写入 Context.Log（结构化日志），fail-soft 不影响 UI。
        /// </summary>
        public void DispatchElementEvent(string evt, SetupCraft.Core.Model.PageElement element,
            System.Collections.Generic.Dictionary<string, string> args)
        {
            if (element == null || element.Events == null) return;
            foreach (SetupCraft.Core.Events.EventBinding b in element.Events)
                if (b != null && string.Equals(b.Event, evt, StringComparison.OrdinalIgnoreCase))
                    DispatchOneBinding(evt, b, "component", element.Id, element.Type,
                        CurrentPage == null ? string.Empty : CurrentPage.Id, args, "事件");
            FireDynamicHandler(evt, element == null ? string.Empty : element.Id);
        }

        /// <summary>
        /// U9：页面级事件（pageEntered/pageLeft）派发——Scope=page、PageId=页面 Id，
        /// 与组件事件共用执行器/变量回写/结构化日志/fail-soft 语义。
        /// </summary>
        public void DispatchPageEvent(string evt, SetupCraft.Core.Model.PageModel page)
        {
            if (page == null || page.Events == null) return;
            System.Collections.Generic.Dictionary<string, string> args =
                new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            args["pageId"] = page.Id ?? string.Empty;
            args["pageTitle"] = page.Title ?? string.Empty;
            foreach (SetupCraft.Core.Events.EventBinding b in page.Events)
                if (b != null && string.Equals(b.Event, evt, StringComparison.OrdinalIgnoreCase))
                    DispatchOneBinding(evt, b, "page", string.Empty, "page", page.Id, args, "页面事件");
            FireDynamicHandler(evt, page.Id ?? string.Empty);
        }

        /// <summary>单个事件绑定的统一派发内核：构造上下文 → 执行动作 → 回写变量 → 结构化日志。</summary>
        private void DispatchOneBinding(string evt, SetupCraft.Core.Events.EventBinding b, string scope,
            string componentId, string componentType, string pageId,
            System.Collections.Generic.Dictionary<string, string> args, string logPrefix)
        {
            if (b == null || b.Actions == null || b.Actions.Count == 0) return;
            try
            {
                SetupCraft.Core.Install.InstallContext installCtx = BuildInstallContext();
                SetupCraft.Core.Events.EventContext c = new SetupCraft.Core.Events.EventContext();
                foreach (System.Collections.Generic.KeyValuePair<string, string> kv in installCtx.SnapshotValues())
                    c.Variables[kv.Key] = kv.Value;
                c.Event = evt;
                c.Scope = scope;
                c.ComponentId = componentId ?? string.Empty;
                c.ComponentType = componentType ?? string.Empty;
                c.Phase = "wizard";
                c.PageId = pageId ?? string.Empty;
                if (args != null)
                    foreach (System.Collections.Generic.KeyValuePair<string, string> kv in args) c.Args[kv.Key] = kv.Value;
                SetupCraft.Core.Events.EventDispatchResult r = CreateEventDispatcher().Dispatch(b.Actions, c);
                foreach (string line in r.Log) LuaLog("[" + logPrefix + " " + evt + "] " + line);
                foreach (System.Collections.Generic.KeyValuePair<string, string> kv in c.Variables)
                    Context.SetVariable(kv.Key, kv.Value);
            }
            catch (Exception ex) { LuaLog("[" + logPrefix + " " + evt + "] 派发异常（已忽略）：" + ex.Message); }
        }

        private void FireDynamicHandler(string evt, string sourceId)
        {
            string handler;
            if (_dynamicHandlers.TryGetValue(evt, out handler))
                CallLuaHook(handler, new string[] { evt, sourceId });
        }

        /// <summary>U7：脚本内 OnEvent 注册处理器（由 Lua bindings 回调），失败只记日志。</summary>
        public void RegisterDynamicHandler(string eventName, string handlerName)
        {
            if (string.IsNullOrEmpty(eventName) || string.IsNullOrEmpty(handlerName)) return;
            _dynamicHandlers[eventName] = handlerName;
            LuaLog("[事件注册] " + eventName + " → " + handlerName);
        }

        /// <summary>
        /// U7：按页 Id 导航（Lua Navigate 的目标）。复用离开/进入钩子与失败回退语义，
        /// 不走 Next（末页 Next 会触发安装，按 Id 跳转绝不能误触发安装）。
        /// </summary>
        public bool NavigateTo(string pageId)
        {
            if (string.IsNullOrEmpty(pageId)) return false;
            int target = -1;
            for (int i = 0; i < Pages.Count; i++)
                if (Pages[i] != null && string.Equals(Pages[i].Id, pageId, StringComparison.OrdinalIgnoreCase))
                { target = i; break; }
            if (target < 0) return false;
            if (target == CurrentPageIndex) return true;
            int from = CurrentPageIndex;
            PageModel leaving = CurrentPage;
            if (!FireLeaving()) return false;
            DispatchPageEvent(SetupCraft.Core.Events.ComponentLifecycle.PageLeft, leaving);
            CurrentPageIndex = target;
            if (!FireEntering())
            {
                CurrentPageIndex = from;
                DispatchPageEvent(SetupCraft.Core.Events.ComponentLifecycle.PageEntered, leaving);
                if (PageChanged != null) PageChanged(this, EventArgs.Empty);
                return false;
            }
            DispatchPageEvent(SetupCraft.Core.Events.ComponentLifecycle.PageEntered, CurrentPage);
            if (PageChanged != null) PageChanged(this, EventArgs.Empty);
            return true;
        }

        /// <summary>U9：向导首次渲染后通知首屏 pageEntered（由 WizardWindow 构造末尾调用一次）。</summary>
        public void NotifyFirstPageEntered()
        {
            DispatchPageEvent(SetupCraft.Core.Events.ComponentLifecycle.PageEntered, CurrentPage);
        }

        /// <summary>在钩子时机调用脚本导出的同名函数；脚本跑飞只记日志，绝不中断安装主流程。</summary>
        private void CallLuaHook(string hook, string[] args)
        {
            if (_lua == null) return;
            try
            {
                SetupCraft.Scripting.LuaRunResult r = _lua.CallHook(hook, args);
                if (!r.Success) LuaLog("Lua 钩子 " + hook + " 失败" + (r.LimitHit ? "（超时已中断）" : "") + "：" + r.Error);
            }
            catch (Exception ex)
            {
                LuaLog("Lua 钩子 " + hook + " 异常：" + ex.Message);
            }
        }

        private void LoadPages(string pagesJson)
        {
            Pages.Clear();
            JsonValue root = JsonParser.Parse(pagesJson);
            if (root == null || root.Kind != JsonValue.JsonKind.Object) return;
            JsonValue arr = root.Get("pages");
            if (arr == null || arr.Kind != JsonValue.JsonKind.Array) return;
            foreach (JsonValue j in arr.ArrayValue)
                Pages.Add(PageModelSerializer.Deserialize(JsonWriter.ToJson(j)));
        }

        private static string DefaultInstallPath(ManifestDocument doc)
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (string.IsNullOrEmpty(pf)) pf = "C:\\Program Files";
            string name = string.IsNullOrEmpty(doc.InstallDirHint) ? doc.AppName : doc.InstallDirHint;
            if (string.IsNullOrEmpty(name)) name = "SetupCraftApp";
            return Path.Combine(pf, name);
        }

        public PageModel CurrentPage
        {
            get
            {
                if (Pages.Count == 0) return null;
                int i = Math.Max(0, Math.Min(CurrentPageIndex, Pages.Count - 1));
                return Pages[i];
            }
        }

        public bool IsLastPage { get { return Pages.Count == 0 || CurrentPageIndex >= Pages.Count - 1; } }

        /// <summary>把钩子日志并入页面上下文（供输出/完成页展示）。</summary>
        private void AppendHookLog(PageHookFireResult r)
        {
            if (r == null || r.Log.Count == 0) return;
            string extra = string.Join(Environment.NewLine, r.Log.ToArray());
            Context.Log = string.IsNullOrEmpty(Context.Log) ? extra : Context.Log + Environment.NewLine + extra;
        }

        private bool FireLeaving()
        {
            PageHookFireResult r = _pageHooks.Leaving(CurrentPage, BuildInstallContext());
            AppendHookLog(r);
            return r.CanContinue;
        }

        private bool FireEntering()
        {
            PageHookFireResult r = _pageHooks.Entering(CurrentPage, BuildInstallContext());
            AppendHookLog(r);
            return r.CanContinue;
        }

        private void OnNext()
        {
            // 门禁兜底：命令 canExecute 之外的第二道闸（防止事件时序/直接调用绕过）
            if (LicenseGateBlocking || PasswordGateBlocking) return;
            // 最后一页的离开钩子在 StartInstall 内触发（避免重复）
            if (IsLastPage)
            {
                // U32：向导中途已装过（install variant），末页 Next 只展示完成，不重复安装
                if (_installDoneInWizard) { ShowCompletion(); return; }
                if (AsyncInstall && !Silent) StartInstallAsync();
                else StartInstall();
                return;
            }
            AdvancePage();
        }

        /// <summary>前进一页（含离开/进入钩子与事件派发）。U32：从 OnNext 抽出，供安装成功后继续向导复用。</summary>
        private void AdvancePage()
        {
            PageModel leaving = CurrentPage;
            if (!FireLeaving()) return;             // beforeLeave 失败：停在原页
            DispatchPageEvent(SetupCraft.Core.Events.ComponentLifecycle.PageLeft, leaving);
            CurrentPageIndex++;
            if (!FireEntering())
            {
                CurrentPageIndex--;                 // beforeEnter 失败：回退到原页
                DispatchPageEvent(SetupCraft.Core.Events.ComponentLifecycle.PageEntered, leaving);
                if (PageChanged != null) PageChanged(this, EventArgs.Empty);
                return;
            }
            DispatchPageEvent(SetupCraft.Core.Events.ComponentLifecycle.PageEntered, CurrentPage);
            CallLuaHook(SetupCraft.Core.Install.ScriptHooks.OnPage,
                new string[] { CurrentPage == null ? string.Empty : CurrentPage.Id });
            if (PageChanged != null) PageChanged(this, EventArgs.Empty);
        }

        /// <summary>
        /// U32：install variant 按钮——在任意页立即开始安装（不判断是否末页）。
        /// 安装成功后若后面还有页，回 Wizard 继续走；最后一页才进入宿主完成页。
        /// </summary>
        public void TriggerInstallInWizard()
        {
            if (_installInWizard || _installDoneInWizard) return;
            if (LicenseGateBlocking || PasswordGateBlocking) return;
            _installInWizard = true;
            if (AsyncInstall && !Silent) StartInstallAsync();
            else StartInstall();
        }

        /// <summary>U32：向导中途安装已完成后，末页只展示完成态（不再重复安装）。</summary>
        private void ShowCompletion()
        {
            Context.SetPhase(InstallPhase.Succeeded);
            if (InstallFinished != null)
                InstallFinished(this, new InstallEventArgs(true, ScLocalization.T("event.end"), LastOutcome));
        }

        public void Back()
        {
            if (CurrentPageIndex <= 0) return;
            PageModel leaving = CurrentPage;
            if (!FireLeaving()) return;
            DispatchPageEvent(SetupCraft.Core.Events.ComponentLifecycle.PageLeft, leaving);
            CurrentPageIndex--;
            if (!FireEntering())
            {
                CurrentPageIndex++;
                DispatchPageEvent(SetupCraft.Core.Events.ComponentLifecycle.PageEntered, leaving);
                if (PageChanged != null) PageChanged(this, EventArgs.Empty);
                return;
            }
            DispatchPageEvent(SetupCraft.Core.Events.ComponentLifecycle.PageEntered, CurrentPage);
            if (PageChanged != null) PageChanged(this, EventArgs.Empty);
        }

        public void Cancel()
        {
            // Issue #45：安装中请求协作式取消（当前动作完成后停止并回滚；令牌幂等防重复点击）。
            if (Context.Phase == InstallPhase.Installing)
            {
                _cancellation.RequestCancel();
                return;
            }
            // 完成页的"完成"按钮走 Finish()，不再误报"用户取消安装"
            if (Context.Phase != InstallPhase.Wizard) return;
            // 取消也走离开钩子，但即使失败也允许退出（取消是强制动作）
            FireLeaving();
            if (InstallFinished != null) InstallFinished(this, new InstallEventArgs(false, ScLocalization.T("event.cancel"), null));
        }

        /// <summary>
        /// 完成页按钮（variant=finish）的处理。
        /// U31：兼容「最后一页只放 finishBtn」的老模板（含内置 Standard/Enterprise）——
        /// 这类模板里 confirm 页的 next 因不是末页只翻页，走到 finish 页后从未触发安装（Phase 仍是 Wizard），
        /// 点完成原本直接 return，表现为「没进度页、点完成没反应」。这里在 Wizard 阶段且处于末页时补触发安装。
        /// 安装成功后 Phase=Succeeded，再点完成走原逻辑关窗；静默安装不调本方法，零影响。
        /// </summary>
        public void Finish()
        {
            InstallPhase phase = Context.Phase;
            if (phase != InstallPhase.Succeeded && phase != InstallPhase.Failed)
            {
                if (phase == InstallPhase.Wizard && IsLastPage && !Silent)
                {
                    // U32：中途已通过 install variant 装过 → 设计页 finish 只关窗，绝不重复安装、
                    // 也不再 ShowCompletion() 弹第二个宿主完成页（设计页自己就是完成页）。
                    if (_installDoneInWizard)
                    {
                        EventHandler close = CloseRequested;
                        if (close != null) close(this, EventArgs.Empty);
                        else ShowCompletion(); // 无 UI 宿主回落：保持 headless 完成态语义
                    }
                    else { if (AsyncInstall) StartInstallAsync(); else StartInstall(); }
                }
                return;
            }
            if (InstallFinished != null) InstallFinished(this, new InstallEventArgs(true, ScLocalization.T("event.end"), LastOutcome));
        }

        /// <summary>把页面上下文写入安装上下文（页面变量 → InstallContext）。</summary>
        private InstallContext BuildInstallContext()
        {
            InstallContext ctx = new InstallContext();
            ctx.Set("InstallDir", Context.InstallPath);
            ctx.Set("InstallPath", Context.InstallPath);
            ctx.Set("AppName", Context.AppName);
            ctx.Set("AppVersion", Context.AppVersion);
            ctx.Set("Publisher", Context.Publisher);
            ctx.Set("LicenseAccepted", Context.LicenseAccepted ? "true" : "false");
            foreach (KeyValuePair<string, object> kv in Context.SnapshotVariables())
                ctx.Set(kv.Key, kv.Value == null ? string.Empty : kv.Value.ToString());
            // payloadDir 是 bootstrap 权威路径，置于页面变量之后防止被同名变量覆盖
            ctx.Set("payloadDir", _payloadDir ?? string.Empty);
            ctx.Set("payloadPackage", _packagePath ?? string.Empty);
            return ctx;
        }

        /// <summary>按页面实际选择重建 Manifest（组件裁剪）并同步编译执行（静默/库调用路径）。</summary>
        public InstallOutcome StartInstall()
        {
            InstallPlan plan;
            InstallContext ctx;
            if (!PrepareInstall(out plan, out ctx)) return LastOutcome;
            Context.SetPhase(InstallPhase.Installing);
            InstallOutcome outcome = RunCore(plan, ctx);
            CompleteInstall(outcome, null);
            return outcome;
        }

        /// <summary>
        /// 交互路径：安装执行放后台线程，UI 线程立即可继续绘制进度条/阶段文案。
        /// 进度在 worker 上写 Context，WizardWindow 的 ProgressChanged/PhaseChanged 处理器封送回 UI 线程。
        /// </summary>
        public void StartInstallAsync()
        {
            InstallPlan plan;
            InstallContext ctx;
            if (!PrepareInstall(out plan, out ctx)) return;
            Context.SetPhase(InstallPhase.Installing);
            SynchronizationContext ui = SynchronizationContext.Current;
            ThreadPool.QueueUserWorkItem(delegate(object ignored)
            {
                InstallOutcome outcome;
                try { outcome = RunCore(plan, ctx); }
                catch (Exception ex)
                {
                    outcome = new InstallOutcome();
                    outcome.Success = false;
                    outcome.State = "Failed";
                    outcome.Error = ex.Message;
                    outcome.ErrorCode = InstallErrorCodes.StartupException;
                }
                CompleteInstall(outcome, ui);
            });
        }

        /// <summary>门禁 + 离开钩子 + 组件裁剪 + 计划编译，全部在调用线程（UI）同步完成，无副作用。</summary>
        private bool PrepareInstall(out InstallPlan plan, out InstallContext ctx)
        {
            plan = null;
            ctx = null;
            // 许可门禁：未勾选"我同意"时绝不安装（静默安装由 Silent 放行，企业无人值守场景）
            if (!Silent && LicenseGateBlocking)
            {
                FailBeforeInstall(ScLocalization.T("error.license"), InstallErrorCodes.LicenseNotAccepted);
                return false;
            }
            // 最后一页离开钩子：失败且不可忽略 => 阻止安装（无副作用发生）
            if (!FireLeaving())
            {
                FailBeforeInstall(ScLocalization.T("error.hook"), InstallErrorCodes.LeaveHookBlocked);
                return false;
            }
            ManifestInput m = Document.Manifest;
            if (m.ApplyFeatureFilter)
            {
                // Issue #42：先把组件选择页勾选结果（component:<id> 变量为 true/false）写回 SelectedComponents，
                // 再按结果裁剪 Plan。未勾选=false 的组件被剔除；未声明该变量的组件保持默认（加载时已初始化）。
                System.Collections.Generic.KeyValuePair<string, object>[] snap = Context.SnapshotVariables();
                List<string> selected = new List<string>();
                foreach (string c in Context.SelectedComponents) selected.Add(c);
                foreach (KeyValuePair<string, object> kv in snap)
                {
                    if (kv.Key == null || !kv.Key.StartsWith("component:", StringComparison.OrdinalIgnoreCase)) continue;
                    string cid = kv.Key.Substring("component:".Length);
                    bool on = IsTruthyValue(kv.Value);
                    if (on && !selected.Contains(cid)) selected.Add(cid);
                    if (!on && selected.Contains(cid)) selected.Remove(cid);
                }
                Context.SelectedComponents.Clear();
                foreach (string c in selected) Context.SelectedComponents.Add(c);
                m.SelectedComponents.Clear();
                foreach (string c in Context.SelectedComponents) m.SelectedComponents.Add(c);
            }
            ctx = BuildInstallContext();

            // Issue #6：磁盘空间预检（载荷包大小 × 安全系数 vs 目标盘可用），不足则阻止安装。
            try
            {
                // Issue #6/S13：优先用 bootstrap 写入的 PAYLOAD 解压后原始大小（真实需求），
                // 仅在旧 stub 未写该字段时回退包文件大小（×2 会严重低估压缩载荷）。
                long payloadBytes = _payloadBytes > 0 ? _payloadBytes : 0;
                if (payloadBytes <= 0 && !string.IsNullOrEmpty(_packagePath) && File.Exists(_packagePath))
                    payloadBytes = new FileInfo(_packagePath).Length;
                if (payloadBytes > 0)
                {
                    long available = DiskSpacePolicy.AvailableFreeBytes(Context.InstallPath);
                    // S13 真机验证钩子：%TEMP%\sc-test-freebytes.txt 存在且含整数时覆盖"可用空间"
                    // 读数，使"磁盘不足→FailBeforeInstall→1603"端到端可在无小容量卷环境构造。
                    // 用信号文件而非环境变量：bootstrap→launcher 两跳进程链的环境变量继承在
                    // 某些 shell 下不可靠（实测 PowerShell Start-Process 后 launcher 收到 null），
                    // 文件是全局的、零继承依赖。默认文件不存在走真实磁盘（零行为变化）。
                    try
                    {
                        string probeFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sc-test-freebytes.txt");
                        if (System.IO.File.Exists(probeFile))
                        {
                            long mockFree;
                            if (long.TryParse(System.IO.File.ReadAllText(probeFile).Trim(), out mockFree))
                                available = mockFree;
                        }
                    }
                    catch (Exception) { }
                    if (available >= 0) // -1 = 无法判定则宽容放行
                    {
                        DiskSpacePolicy.CheckResult disk = DiskSpacePolicy.Check(payloadBytes, available);
                        if (!disk.Enough) { FailBeforeInstall(disk.Message, InstallErrorCodes.InsufficientDisk); return false; }
                    }
                }
            }
            catch (Exception) { /* 预检异常不阻断安装（fail-open，避免误拦） */ }

            // v1.3.1：已装版本检测 + 升级策略门禁。仅 Block 阻断；其余动作记入 ctx 供日志/后续使用。
            // 检测失败（坏清单/无注册表项）视为未安装，放行（fail-open，避免误拦）。
            try
            {
                string policy;
                Document.Manifest.Variables.TryGetValue("__upgradePolicy", out policy);
                string arpKey = (string.IsNullOrEmpty(Context.Publisher) ? "" : Context.Publisher + "\\") + Context.AppName;
                SetupCraft.Core.Install.InstalledAppInfo installed =
                    SetupCraft.Core.Install.InstalledVersionDetector.Detect(Context.InstallPath, ReadArpVersion, arpKey);
                if (installed != null && !string.IsNullOrEmpty(installed.Version))
                {
                    SetupCraft.Core.Install.InstallVersionAction action =
                        SetupCraft.Core.Install.InstallVersionPolicy.Evaluate(policy, installed.Version, Context.AppVersion);
                    ctx.Set("__versionAction", action.ToString());
                    ctx.Set("__installedVersion", installed.Version);
                    // E12：升级卸载动作的 when="__oldVersionDetected == true" 此前无人设置，永不触发。
                    // 安装前版本探测成功后设置该变量（老版本存在且版本与当前不同即为"需先卸载旧版"）。
                    bool differentVersion = !string.Equals(installed.Version, Context.AppVersion, StringComparison.OrdinalIgnoreCase);
                    ctx.Set("__oldVersionDetected", differentVersion ? "true" : "false");

                    // v1.3.3：同版本 Repair 的形态决策。此处先按"无未完成 journal"做初步决策
                    // 并写入 __installMode 供日志/诊断；真正的快照接线在 RunCore 前会结合
                    // InitResumeState 的 ResumeDecision 复核（续装与修复都改目录，不能并发）。
                    if (action == SetupCraft.Core.Install.InstallVersionAction.Repair)
                    {
                        bool fromManifest = string.Equals(installed.Source, "uninstallManifest", StringComparison.OrdinalIgnoreCase);
                        bool staleBackup = SetupCraft.Core.Install.UpgradeSnapshot.HasBackup(
                            string.IsNullOrEmpty(installed.InstallDir) ? Context.InstallPath : installed.InstallDir);
                        // v1.3.4 务实版 Modify：__requestModify 由维护入口/组件选择页/命令行
                        // /Set:__requestModify=true 或 Lua SetVar 写入；未写时 false=完整重装零回归。
                        // v2.0：工程设置"启用组件级增量维护"（__enableComponentModify=true，由 StudioBuildService
                        // 注入 manifest）时，同版本重装自动请求 Modify——用户重跑 setup.exe 即在组件页
                        // 勾选所需组件后走增量差异，无需手工敲命令行。命令行 /Set 仍可显式覆盖（含 false）。
                        bool modifyRequested = IsTruthyValue(ctx.Get("__requestModify", null))
                            || IsTruthyValue(ctx.Get("__enableComponentModify", null));
                        SetupCraft.Core.Install.RepairPlanner.Mode repairMode =
                            SetupCraft.Core.Install.RepairPlanner.Decide(action, fromManifest, staleBackup, false, modifyRequested);
                        ctx.Set("__installMode", repairMode.ToString());
                        // Context.Log 是页面/向导日志（Lua、钩子同用）；outcome.Log 由 TransactionRunner
                        // 按 action 逐条填充，二者不同源。这里写页面日志供向导/诊断查看，
                        // 机器可读的形态判定以 ctx["__installMode"] 为准。
                        Context.Log = string.IsNullOrEmpty(Context.Log) ? "" : Context.Log + Environment.NewLine;
                        Context.Log += SetupCraft.Core.Install.RepairPlanner.Describe(repairMode);
                    }

                    if (action == SetupCraft.Core.Install.InstallVersionAction.Block)
                    {
                        string msg = "已安装版本 " + installed.Version + "，当前策略不允许安装 " +
                                     Context.AppVersion + "（升级策略：" +
                                     SetupCraft.Core.Install.InstallVersionStrategies.Normalize(policy) + "）。";
                        FailBeforeInstall(msg, InstallErrorCodes.VersionBlocked);
                        return false;
                    }
                }
            }
            catch (Exception) { /* 版本检测异常不阻断安装（fail-open） */ }

            // Lua on_before_install：脚本可在安装前最后写变量/请求能力（受沙箱+超时护栏约束）。
            CallLuaHook(SetupCraft.Core.Install.ScriptHooks.OnBeforeInstall, null);

            // 按钮能力库：把页面按钮点击时写入的 pending 能力（__capability:*）并入安装计划。
            // 只接受白名单 17 项、参数纯字符串解析；设计态点击零副作用，真正执行在此统一发生（O41）。
            Dictionary<string, string> vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, object> kv in Context.SnapshotVariables())
                vars[kv.Key] = kv.Value == null ? string.Empty : kv.Value.ToString();
            CapabilityQueueResult caps = CapabilityQueue.Consume(vars);
            foreach (string warn in caps.Warnings)
                Context.Log = string.IsNullOrEmpty(Context.Log) ? "能力库警告：" + warn : Context.Log + Environment.NewLine + "能力库警告：" + warn;
            foreach (ActionInput capAction in caps.Actions) m.Actions.Add(capAction);

            // v1.3.4 检测语义：on_before_install 脚本（FileExists/RegExists + SetVar）与页面脚本
            // 在运行期写的探测变量此时已在宿主 Context，但 ctx 是更早的快照——不并入则 when
            // 读到的是旧值（断链）。只合并最新变量、不重建 ctx，以保留版本检测写入的
            // __versionAction/__installMode 等 ctx 专有变量（它们不在宿主 Context 中）。
            foreach (KeyValuePair<string, object> kv in Context.SnapshotVariables())
                ctx.Set(kv.Key, kv.Value == null ? string.Empty : kv.Value.ToString());

            plan = new PlanCompiler().Compile(m, ctx);
            return true;
        }

        /// <summary>
        /// v1.3.1：读注册表 ARP 的版本与安装目录，供 InstalledVersionDetector 注入使用。
        /// 返回 "DisplayVersion|InstallLocation"；读不到返回 null。失败不抛（fail-open）。
        /// </summary>
        private static string ReadArpVersion(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            Microsoft.Win32.RegistryKey[] roots = new Microsoft.Win32.RegistryKey[]
            {
                Microsoft.Win32.Registry.LocalMachine,
                Microsoft.Win32.Registry.CurrentUser
            };
            string[] subkeys = new string[]
            {
                "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\" + key,
                "SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\" + key
            };
            foreach (Microsoft.Win32.RegistryKey root in roots)
            {
                foreach (string sub in subkeys)
                {
                    try
                    {
                        using (Microsoft.Win32.RegistryKey k = root.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            string ver = k.GetValue("DisplayVersion") as string;
                            string dir = k.GetValue("InstallLocation") as string;
                            if (!string.IsNullOrEmpty(ver))
                                return ver + "|" + (dir ?? string.Empty);
                        }
                    }
                    catch { /* 注册表访问失败：试下一个 */ }
                }
            }
            return null;
        }

        private void FailBeforeInstall(string reason, int errorCode = InstallErrorCodes.None)
        {
            LastOutcome = new InstallOutcome();
            LastOutcome.Success = false;
            LastOutcome.State = "Failed";
            LastOutcome.Error = reason;
            LastOutcome.ErrorCode = errorCode;
            Context.SetPhase(InstallPhase.Failed);
            if (InstallFinished != null)
                InstallFinished(this, new InstallEventArgs(false, reason, LastOutcome));
        }

        /// <summary>Issue #37：解析稳定 journal 路径并检测残留状态（篡改按 Fresh 安全重来）。</summary>
        private void InitResumeState()
        {
            string productKey = string.IsNullOrEmpty(_packagePath) ? _workDir : _packagePath;
            string baseDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) ?? Path.GetTempPath(),
                ResumeJournalPolicy.AppDataSubDir);
            _journalPath = ResumeJournalPolicy.ResolvePath(productKey, baseDir);
            PendingResumeState = null;
            ResumeDecision = ResumeJournalPolicy.Decision.Fresh;
            try
            {
                Journal.JournalState st = Journal.Inspect(_journalPath);
                ResumeDecision = ResumeJournalPolicy.Decide(st);
                if (ResumeDecision == ResumeJournalPolicy.Decision.Resume)
                    PendingResumeState = st;
            }
            catch (Exception)
            {
                // 篡改/损坏（JournalTamperException 等）：安全重来，绝不带着脏链续装。
                ResumeDecision = ResumeJournalPolicy.Decision.Fresh;
                PendingResumeState = null;
            }
        }

        /// <summary>Issue #37：计算本次实际续装决策（宿主询问优先，否则按启动检测自动处理）。</summary>
        private bool ShouldResumeNow()
        {
            if (PendingResumeState == null) return false;
            if (ResumePrompt != null) return ResumePrompt(PendingResumeState);
            return ResumeDecision == ResumeJournalPolicy.Decision.Resume;
        }

        /// <summary>
        /// v1.1 S09：把 ctx 中的重启标记统一映射到 outcome（供完成页提示 + 退出码 3010）。
        /// 来源：① run 动作返回 3010 → ctx["__restartRequired"]；② onLocked=pendingReboot → ctx["__pendingRebootFiles"]。
        /// 公开为 static 纯逻辑便于单测（此前两类标记都只登记不消费）。
        /// </summary>
        public static void ApplyRestartRequirement(InstallOutcome outcome, InstallContext ctx)
        {
            if (outcome == null || !outcome.Success) return;
            string[] pending = SetupCraft.Install.LockedFilePolicy.GetPendingReboot(ctx);
            bool runRestart = ctx != null &&
                string.Equals(ctx.Get("__restartRequired", null), "true", StringComparison.OrdinalIgnoreCase);
            int runCount = 0;
            string reasons = null;
            if (ctx != null)
            {
                int.TryParse(ctx.Get("__restartCount", "0"), out runCount);
                reasons = ctx.Get("__restartReasons", null);
            }
            if (!runRestart && (pending == null || pending.Length == 0)) return;

            outcome.RestartRequired = true;
            outcome.RestartCount = runCount;
            if (runCount > 0 && !string.IsNullOrEmpty(reasons))
                foreach (string id in reasons.Split(';'))
                    if (!string.IsNullOrEmpty(id)) outcome.RestartReasons.Add(id);
            if (pending != null && pending.Length > 0)
                outcome.Log.Add("[需重启] " + pending.Length + " 个被占用文件将在重启后替换");
            if (runRestart && (pending == null || pending.Length == 0))
                outcome.Log.Add("[需重启] 安装动作返回 3010，需重启完成配置");
            // v1.3.4：多依赖各自要求重启时补一条汇总日志，避免只见单一 bool 不知来源数量。
            if (runCount > 1)
                outcome.Log.Add("[需重启] " + runCount + " 个安装动作分别要求重启（已合并为一次）：" + (reasons ?? string.Empty));
        }

        /// <summary>
        /// 真正的执行：动作边界进度 + 文件级细粒度进度合成到同一个 ratio。
        /// current 从 1 开始表示"正在执行第 current 个动作"，sub 为该动作内已完成文件比例。
        /// </summary>
        private InstallOutcome RunCore(InstallPlan plan, InstallContext ctx)
        {
            TransactionRunner runner = new TransactionRunner();
            ExecutorRegistry.RegisterAll(runner);
            // Issue #45：重置并注入取消令牌，事务在每个动作边界轮询（静默模式无人点击，永不触发）。
            _cancellation.Reset();
            runner.AttachCancellation(_cancellation);
            int current = 1, total = plan.Actions.Count;
            double sub = 0;
            string actionId = string.Empty;
            string label = string.Empty;

            Action publish = delegate
            {
                if (total <= 0) { Context.SetProgress(0, actionId, label); return; }
                double done = current - 1 + sub;
                if (done < 0) done = 0;
                double ratio = done / total;
                if (ratio > 1) ratio = 1;
                Context.SetProgress(ratio, actionId, label);
            };
            // S07 真机验证钩子：静默 /S 无 UI 取消按钮，%TEMP%\sc-test-cancel.signal
            // 文件存在时立即请求协作式取消——TransactionRunner 在第一个动作前的安全点
            // 即检测到→回滚（0 个动作完成）→Cancelled=true→1602。用固定路径信号文件而非
            // 环境变量（两跳进程链继承不可靠，实测 launcher 收到 null）。默认文件不存在零行为变化。
            try
            {
                if (File.Exists(Path.Combine(Path.GetTempPath(), "sc-test-cancel.signal")))
                    _cancellation.RequestCancel();
            }
            catch (Exception) { }
            runner.OnProgress(delegate(InstallProgress p)
            {
                current = p.Current;
                total = p.Total;
                sub = 0;
                actionId = p.ActionId ?? string.Empty;
                label = p.Phase ?? string.Empty;
                publish();
            });
            CopyFilesExecutor.Progress = delegate(int doneFiles, int totalFiles, string file)
            {
                sub = totalFiles > 0 ? ((double)doneFiles / totalFiles) : 0;
                label = file ?? string.Empty;
                publish();
            };
            CopyFilesExecutor.ByteProgress = delegate(double ratio, string file)
            {
                sub = ratio < 0 ? 0 : (ratio > 1 ? 1 : ratio);
                label = file ?? string.Empty;
                publish();
            };
            string installDir = Context.InstallPath;
            bool snapshotTaken = false;          // 目录级快照（SnapshotRepair）：Directory.Move 整目录
            bool inPlaceTaken = false;           // 原地文件级快照（ComponentModify）：只备份被改文件
            InPlaceSnapshot inPlaceSnap = null;  // 原地快照实例（Commit 用）
            IList<string> modifyTargets = null;  // 本次目标组件集（ComponentModify）
            ComponentModifyBuild modifyBuild = null;
            List<string> snapLog = new List<string>();
            try
            {
                // L3：把工作目录 SCRIPTS.json 传给 InstallSession，提交时复制到安装目录供卸载期 Lua 钩子读取。
                InstallSession session = new InstallSession(runner, installDir, null,
                    Path.Combine(_workDir, "SCRIPTS.json"));
                // Issue #37：稳定 journal 路径（跨重启保留）；按启动决策全新或断点续装。
                bool resume = ShouldResumeNow();

                // 快照式 repair 接线。不变量：备份存在 ⟺ 该次修复/修改从未 Commit。
                // ① 续装（resume）与快照互斥：带着未提交 journal 时绝不动目录，保持原样续装。
                // ② 崩溃残留（备份在、非续装）：先 Rollback 还原旧版，再干净安装，绝不带着半装目录装。
                // ③ 形态分流：
                //    - ComponentModify → 原地文件级快照（InPlaceSnapshot），只备份被改文件 + 组件增量 plan；
                //    - SnapshotRepair  → 目录级快照（UpgradeSnapshot），整目录挪走后完整重装。
                if (!resume)
                {
                    // 崩溃残留恢复：两种快照都可能是上次未提交的现场，先各自还原。
                    if (UpgradeSnapshot.HasBackup(installDir))
                    {
                        UpgradeSnapshot.Result rb = UpgradeSnapshot.Rollback(installDir);
                        snapLog.Add("[快照] 目录快照崩溃残留恢复：" + rb.Status +
                            (rb.Status == UpgradeSnapshot.Outcome.Failed ? " " + rb.Detail : ""));
                    }
                    if (InPlaceSnapshot.HasBackup(installDir))
                    {
                        int n = InPlaceSnapshot.Rollback(installDir);
                        snapLog.Add("[快照] 原地快照崩溃残留恢复：文件数=" + n +
                            (n < 0 ? "（回滚失败，备份保留待人工处理）" : ""));
                    }

                    string mode = ctx.Get("__installMode", "");
                    RepairPlanner.Mode parsedMode;
                    bool isModify = System.Enum.TryParse<RepairPlanner.Mode>(mode, true, out parsedMode)
                                    && parsedMode == RepairPlanner.Mode.ComponentModify;

                    if (isModify)
                    {
                        // v2.0 完整版 Modify：组件级增量 + 原地文件级快照（不搬空目录）。
                        ComponentState installed = ComponentState.LoadFrom(installDir);
                        modifyTargets = new List<string>();
                        if (Context.SelectedComponents != null)
                            foreach (string c in Context.SelectedComponents)
                                if (!string.IsNullOrEmpty(c)) modifyTargets.Add(c);
                        modifyBuild = ComponentModifyCoordinator.Build(modifyTargets, installed, plan, installDir);
                        ComponentDiff d = modifyBuild.Diff;
                        snapLog.Add("[组件修改] 新增=" + d.Added.Count + " 删除=" + d.Removed.Count +
                            " 修复=" + d.Repaired.Count + " 不变=" + d.Unchanged.Count +
                            " 待执行动作=" + modifyBuild.IncrementalPlan.Actions.Count);

                        inPlaceSnap = InPlaceSnapshot.Begin(installDir);
                        FileOverwriteGuard.BeforeWrite = inPlaceSnap.RecordOriginal;
                        inPlaceTaken = true;
                        snapLog.Add("[快照] 原地快照已建立（只备份被改文件）");
                    }
                    else
                    {
                        bool useSnapshot = System.Enum.TryParse<RepairPlanner.Mode>(mode, true, out parsedMode)
                                           && parsedMode == RepairPlanner.Mode.SnapshotRepair;
                        if (useSnapshot)
                        {
                            UpgradeSnapshot.Result cr = UpgradeSnapshot.Create(installDir);
                            if (cr.Status == UpgradeSnapshot.Outcome.Created)
                            {
                                snapshotTaken = true;
                                snapLog.Add("[快照] 旧目录已备份：" + cr.BackupPath);
                            }
                            else if (cr.Status == UpgradeSnapshot.Outcome.Failed)
                            {
                                // Create 失败=旧目录没能安全挪走，裸装会破坏可回滚性，中止安装。
                                InstallOutcome blocked = new InstallOutcome();
                                blocked.Success = false;
                                blocked.State = "Failed";
                                blocked.Error = "修复安装无法创建旧目录快照：" + cr.Detail;
                                blocked.ErrorCode = InstallErrorCodes.SnapshotFailed;
                                foreach (string l in snapLog) blocked.Log.Add(l);
                                return blocked;
                            }
                        }
                    }
                }

                Journal.JournalState state = resume ? PendingResumeState : null;
                // ComponentModify 执行增量 plan，但卸载清单必须用完整 plan（未变组件也要能被卸载）。
                InstallPlan execPlan = inPlaceTaken && modifyBuild != null ? modifyBuild.IncrementalPlan : plan;
                InstallOutcome outcome = session.Run(execPlan, ctx, Context, _journalPath, state,
                    inPlaceTaken ? plan : null);

                // 快照收尾：成功 Commit（原地模式还要写组件状态）；失败 Rollback 还原（动作级回滚之外的保险）。
                if (inPlaceTaken)
                {
                    FileOverwriteGuard.BeforeWrite = null; // 先摘钩子，状态文件写入不经过执行器
                    if (outcome.Success)
                    {
                        try
                        {
                            ComponentState oldState = ComponentState.LoadFrom(installDir);
                            ComponentState next = ComponentModifyCoordinator.BuildNextState(
                                modifyTargets, oldState, plan, modifyBuild.Diff, ctx,
                                Context.AppName, Context.AppVersion, installDir);
                            next.SaveTo(installDir);
                            snapLog.Add("[组件修改] 状态已保存：组件数=" + next.InstalledFeatures.Count);
                        }
                        catch (Exception ex)
                        {
                            // 状态写失败不能让已成功的安装"回滚"，但要显式记日志（下次按未装全量重装，安全侧）。
                            snapLog.Add("[组件修改] 状态保存失败：" + ex.Message);
                        }
                        inPlaceSnap.Commit();
                        snapLog.Add("[快照] 原地快照已提交");
                    }
                    else
                    {
                        int n = InPlaceSnapshot.Rollback(installDir);
                        snapLog.Add("[快照] 安装失败，原地回滚：文件数=" + n +
                            (n < 0 ? "（回滚失败，备份保留待人工处理）" : ""));
                    }
                    inPlaceTaken = false; // 已收尾，异常兜底不再重复
                }
                else if (snapshotTaken)
                {
                    if (outcome.Success)
                    {
                        UpgradeSnapshot.Result cm = UpgradeSnapshot.Commit(installDir);
                        snapLog.Add("[快照] 安装成功，提交：" + cm.Status);
                    }
                    else
                    {
                        UpgradeSnapshot.Result rb = UpgradeSnapshot.Rollback(installDir);
                        snapLog.Add("[快照] 安装失败，回滚：" + rb.Status +
                            (rb.Status == UpgradeSnapshot.Outcome.Failed ? " " + rb.Detail : ""));
                        snapshotTaken = false; // 已回滚，异常兜底不再重复
                    }
                }
                // 非增量路径（全新安装/普通覆盖/快照修复）成功后也要写组件状态文件——
                // 否则第一次同版本 Modify 读不到状态会把所有组件当新增（退化成全量重装）。
                // 有组件定义才写（BuildFullState 内部判定），无组件工程零回归。
                if (outcome.Success)
                {
                    try
                    {
                        IList<string> features = new List<string>();
                        if (Context.SelectedComponents != null)
                            foreach (string c in Context.SelectedComponents)
                                if (!string.IsNullOrEmpty(c)) features.Add(c);
                        ComponentState full = ComponentModifyCoordinator.BuildFullState(
                            features, plan, ctx, Context.AppName, Context.AppVersion, installDir);
                        if (full != null)
                        {
                            full.SaveTo(installDir);
                            snapLog.Add("[组件状态] 已保存（组件数=" + full.InstalledFeatures.Count + "）");
                        }
                    }
                    catch (Exception ex)
                    {
                        snapLog.Add("[组件状态] 保存失败：" + ex.Message);
                    }
                }

                foreach (string l in snapLog) outcome.Log.Insert(0, l);

                // v1.3.1/v1.3.3：把版本决策落进 outcome.Log（setup-install.log 的数据源），
                // 否则 PrepareInstall 里的判定真机完全不可见、无从验证 repair 是否触发。
                string verAction = ctx.Get("__versionAction", "");
                if (!string.IsNullOrEmpty(verAction))
                {
                    string installedVer = ctx.Get("__installedVersion", "");
                    string installMode = ctx.Get("__installMode", "");
                    outcome.Log.Insert(0, "[版本] 已装=" + installedVer + " 决策=" + verAction +
                        (string.IsNullOrEmpty(installMode) ? "" : " 形态=" + installMode));
                }
                ApplyRestartRequirement(outcome, ctx);
                return outcome;
            }
            catch
            {
                // 执行器抛异常绕过 session.Run 正常返回时，两种快照都需回滚，避免留下半装现场。
                FileOverwriteGuard.BeforeWrite = null;
                if (inPlaceTaken)
                {
                    InPlaceSnapshot.Rollback(installDir);
                    inPlaceTaken = false;
                }
                if (snapshotTaken)
                {
                    UpgradeSnapshot.Rollback(installDir);
                    snapshotTaken = false;
                }
                throw;
            }
            finally
            {
                FileOverwriteGuard.BeforeWrite = null;
                CopyFilesExecutor.Progress = null;
                CopyFilesExecutor.ByteProgress = null;
            }
        }

        /// <summary>Issue #42：组件勾选值判真（bool / "true" / 非零数字）。</summary>
        private static bool IsTruthyValue(object v)
        {
            if (v == null) return false;
            if (v is bool) return (bool)v;
            string s = v.ToString().Trim();
            if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
            double d;
            if (double.TryParse(s, out d)) return d != 0;
            return false;
        }

        /// <summary>Issue #5：成功后按工程配置启动程序。变量展开失败/启动失败只记日志，不影响安装结果。</summary>
        private void RunAfterFinishIfConfigured()
        {
            string path;
            if (Document == null || !Document.Manifest.Variables.TryGetValue("__runAfterFinishPath", out path)
                || string.IsNullOrEmpty(path)) return;
            string args, workDir;
            Document.Manifest.Variables.TryGetValue("__runAfterFinishArgs", out args);
            Document.Manifest.Variables.TryGetValue("__runAfterFinishWorkDir", out workDir);
            try
            {
                InstallContext expander = BuildInstallContext();
                bool resolved;
                string realPath = expander.Expand(path, out resolved);
                string realArgs = expander.Expand(args ?? string.Empty, out resolved);
                string realWorkDir = expander.Expand(workDir ?? string.Empty, out resolved);
                if (!File.Exists(realPath)) return; // 目标不存在静默跳过（不弹错）
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(realPath, realArgs);
                psi.UseShellExecute = true;
                if (!string.IsNullOrEmpty(realWorkDir)) psi.WorkingDirectory = realWorkDir;
                System.Diagnostics.Process.Start(psi);
            }
            catch (Exception) { /* 启动失败不影响已完成的安装 */ }
        }

        private void CompleteInstall(InstallOutcome outcome, SynchronizationContext ui)
        {
            LastOutcome = outcome;
            // Lua on_after_install：安装结果出来后通知脚本（如写标记/记录），跑飞只记日志不影响结果。
            CallLuaHook(SetupCraft.Core.Install.ScriptHooks.OnAfterInstall,
                new string[] { outcome.Success ? "success" : "failed", outcome.Error ?? string.Empty });
            if (outcome.Success) Context.SetProgress(1, string.Empty, ScLocalization.T("install.success"));

            // U32：向导中途 install variant 触发的安装——成功后不进宿主完成页，回 Wizard 继续走后续页。
            bool continueWizard = _installInWizard && outcome.Success && CurrentPageIndex < Pages.Count - 1;
            if (continueWizard)
            {
                _installInWizard = false;
                _installDoneInWizard = true;
                Action backToWizard = delegate
                {
                    // 回到 Wizard 触发宿主 ApplyPhase 恢复设计页渲染；随后前进到配置页。
                    Context.SetPhase(InstallPhase.Wizard);
                    AdvancePage();
                };
                if (ui == null) backToWizard();
                else ui.Post(delegate(object ignored) { backToWizard(); }, null);
                return; // 中途安装不广播 InstallFinished、不进完成页、不启动外部程序
            }
            _installInWizard = false;

            Context.SetPhase(outcome.Success ? InstallPhase.Succeeded : InstallPhase.Failed);
            // Issue #5：完成后运行安装好的程序（工程配置 __runAfterFinishPath，默认空=不启用）。
            if (outcome.Success) RunAfterFinishIfConfigured();

            SendOrPostCallback notify = delegate(object ignored)
            {
                if (InstallFinished != null)
                    InstallFinished(this, new InstallEventArgs(outcome.Success, outcome.Error, outcome));
            };
            if (ui == null) notify(null);
            else ui.Post(notify, null);
        }
    }

    public sealed class InstallEventArgs : EventArgs
    {
        public bool Success { get; private set; }
        public string Message { get; private set; }
        public InstallOutcome Outcome { get; private set; }
        public InstallEventArgs(bool success, string message, InstallOutcome outcome)
        {
            Success = success; Message = message ?? string.Empty; Outcome = outcome;
        }
    }
}
