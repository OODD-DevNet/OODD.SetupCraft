using System;
using System.Collections.Generic;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;

namespace SetupCraft.Studio.Project
{
    /// <summary>
    /// Studio 工程模型（setupcraft.json 的内存表示）。
    ///
    /// 核心纪律（docs/02 §24.2）：显示 ≠ 安装 ——
    ///   Pages  = 视觉（PAGES 区段），只描述"长什么样"，绝不描述"装什么"；
    ///   Actions = 安装（MANIFEST 区段），只描述"做什么动作"，绝不描述"控件/坐标/颜色"。
    /// 两者是两个独立的列表，UI 上是左栏两棵不同的树，中间无交叉。
    /// </summary>
    public sealed class StudioProject
    {
        public int SchemaVersion { get; set; }
        public string AppName { get; set; }
        public string AppVersion { get; set; }
        public string Publisher { get; set; }
        public string ThemeName { get; set; }
        public string InstallDirHint { get; set; }

        /// <summary>
        /// 目录浏览时用户选的是父目录，是否自动追加 InstallDirHint（默认目录名）作为最终安装目录。
        /// 默认 true 保持既有行为；关闭后浏览选到的目录原样作为安装目录（不再追加子目录名）。
        /// 追加内容即 InstallDirHint，用户可在 Studio 工程设置「默认目录名」自由配置。
        /// </summary>
        public bool AppendDirNameOnBrowse { get; set; }
        public bool CreateShortcut { get; set; }
        public bool CreateUninstaller { get; set; }

        /// <summary>
        /// v1.3.1：升级策略。upgrade（默认，升级允许/同版本 repair/降级阻止）、
        /// force（允许降级）、coexist（已装建议共存）、block（已装即阻止）。
        /// 安装器在 PrepareInstall 前读已装版本并按此决策。旧工程缺省 upgrade（零迁移）。
        /// </summary>
        public string UpgradePolicy { get; set; }

        /// <summary>
        /// v2.0 组件级增量维护：开启后同版本已装时自动按组件差异增量安装（v1.3.4 Modify 的完整版）。
        /// 关（默认）=旧行为零回归——同版本重装走快照式完整修复；开=走 setupcraft-components.json 状态差异。
        /// 需要工程定义了 Features 才有意义（无组件时差异为空，等同无操作）。
        /// </summary>
        public bool EnableComponentModify { get; set; }

        /// <summary>
        /// 控制面板「程序和功能」选中产品时底部显示的元数据链接（ARP 注册表值）。空=不写该项（零回归）。
        /// SupportUrl → URLInfoAbout（支持链接）、HelpUrl → HelpLink（帮助链接）、UpdateUrl → URLUpdateInfo（更新信息）。
        /// </summary>
        public string SupportUrl { get; set; }
        public string HelpUrl { get; set; }
        public string UpdateUrl { get; set; }

        /// <summary>
        /// v2.0：控制面板"更改"入口。开启后 ARP 卸载项写 NoModify=0 + ModifyPath（带 __requestModify 的 setup.exe），
        /// 用户可从控制面板"程序和功能→更改"直接触发组件级增量维护；默认 false 保持 NoModify=1 零回归。
        /// </summary>
        public bool ShowModifyInControlPanel { get; set; }

        /// <summary>
        /// v2.0：卸载前确认。默认 true——控制面板"卸载"/双击 uninstall.exe 先弹确认框（默认按钮=否，防误点），
        /// 用户确认后才真正卸载。关掉后恢复旧行为（控制面板走 /S 静默卸载，零回归于既有脚本化场景）。
        /// 注意：显式 /S 命令行卸载始终静默，不受此开关影响（企业分发/自动化仍需静默通道）。
        /// </summary>
        public bool ConfirmOnUninstall { get; set; }

        /// <summary>
        /// v2.1：卸载导引页面开关。默认 true——卸载时显示与安装类似的向导（确认/选项/进度/完成）。
        /// 关掉后回退到旧 MessageBox 确认（与 ConfirmOnUninstall 的旧语义一致）。
        /// 显式命令行 /S 始终静默，不受此开关影响。
        /// </summary>
        public bool EnableUninstallWizard { get; set; }

        /// <summary>
        /// v2.1：自定义卸载页面集合（与 Pages 同构）。空=使用内置默认卸载向导页；
        /// 非空=出包时写入卸载清单，由卸载器数据驱动渲染。可在 Studio 页面编辑器中选择"卸载页"集合编辑。
        /// </summary>
        public List<PageModel> UninstallPages { get; set; }

        /// <summary>
        /// Issue #1：提权策略。asInvoker / highestAvailable / requireAdministrator（默认，零回归）。
        /// 写入 manifest 供构建报告与 stub 决策；stub 形态下真正降权需重新生成 bootstrap（V2）。
        /// </summary>
        public string ElevationMode { get; set; }
        /// <summary>Issue #11：产物文件名模板（可含 {AppName}/{AppVersion}；空=setup.exe）。</summary>
        public string OutputFileName { get; set; }
        /// <summary>Issue #11：应用图标文件路径（pfx/ico；空=stub 默认图标）。</summary>
        public string ApplicationIcon { get; set; }
        /// <summary>Issue #11：PE 版本信息-公司名（空=用 Publisher）。</summary>
        public string VersionCompany { get; set; }

        /// <summary>Authenticode 签名证书（pfx 路径；空=不签，开发期合法）。</summary>
        public string SignCertPath { get; set; }
        /// <summary>证书密码（明文存工程文件，仅本地开发；正式发布建议 CLI 传参覆盖）。</summary>
        public string SignPassword { get; set; }
        /// <summary>RFC3161 时间戳 URL（空=不加时间戳）。</summary>
        public string SignTimestampUrl { get; set; }
        /// <summary>v1.2.5：双签名（SHA1 主签 + SHA256 /as 追加），兼容旧系统与新系统。默认关（零回归）。</summary>
        public bool SignDualSign { get; set; }
        /// <summary>v1.2.5：签名后自动 verify /pa 完整性自检，验签失败即构建失败。默认开（安全默认）。</summary>
        public bool SignVerifyAfter { get; set; }

        /// <summary>视觉页面（PAGES）。</summary>
        public List<PageModel> Pages { get; set; }
        /// <summary>安装动作（MANIFEST）。</summary>
        public List<InstallAction> Actions { get; set; }
        /// <summary>组件/Feature 定义（MANIFEST）。</summary>
        public List<FeatureModel> Features { get; set; }
        /// <summary>生命周期钩子（安装前/后、每步前后、失败、回滚等时机）。</summary>
        public List<HookDef> Hooks { get; set; }
        /// <summary>变量默认值（MANIFEST）。</summary>
        public Dictionary<string, string> Variables { get; set; }
        /// <summary>
        /// 工程级多语言整句翻译表：语种码 → (中文原文 → 译文)。
        /// 随 setupcraft.json 往返，构建时直接写入 setup.exe 的 I18N 区段——
        /// 不依赖任何外部 i18n.json 附件，最终交付只有一个安装文件。
        /// </summary>
        public Dictionary<string, Dictionary<string, string>> I18n { get; set; }
        /// <summary>待打包的程序文件/目录（构建时物化为 payload，装到目标机）。
        /// 每项是一绝对路径（文件或目录）；目录递归打包，文件放包根。空=仅出空壳安装包。</summary>
        public List<string> PayloadSources { get; set; }
        /// <summary>
        /// Issue #33：载荷 glob 过滤规则（作用于所有 PayloadSources 的相对路径，正斜杠归一化）。
        /// include 为空=全收；exclude 命中任一=剔除（exclude 优先）。例：exclude=["*.pdb","*.log","**/obj/**"]。
        /// 空列表=零回归（产物与旧版逐字节一致）。
        /// </summary>
        public List<string> PayloadInclude { get; set; }
        public List<string> PayloadExclude { get; set; }
        /// <summary>Issue #41：卸载时保留的文件 glob 清单（相对 InstallDir），如 config/*.json、data/**。</summary>
        public List<string> UninstallExclude { get; set; }
        /// <summary>Issue #38：最低系统要求声明。MinOsVersion 形如 "10.0"；Architectures 形如 ["x64"]。</summary>
        public string MinOsVersion { get; set; }
        public List<string> Architectures { get; set; }
        /// <summary>Issue #7：升级安装——先卸载旧版再安装的卸载命令（空=不启用升级流程）。</summary>
        public string UpgradeUninstallCommand { get; set; }
        /// <summary>Issue #8：卸载时"保留用户数据"交互提示文案（空=用默认）。</summary>
        public string UninstallKeepDataText { get; set; }
        /// <summary>Issue #39：外部依赖链（VC++ Redist 等），构建期转为主安装前的 run 动作。</summary>
        public List<Prerequisite> Prerequisites { get; set; }
        /// <summary>Issue #5：完成后运行程序。Path 为空=不启用。</summary>
        public string RunAfterFinishPath { get; set; }
        public string RunAfterFinishArgs { get; set; }
        public string RunAfterFinishWorkDir { get; set; }
        /// <summary>Issue #32：按架构选择 payload 源（键=x64/x86，值=目录）。非空时覆盖 PayloadSources。</summary>
        public Dictionary<string, string> PayloadByArch { get; set; }
        /// <summary>Lua 脚本（2026-11-19 引入）：随 setupcraft.json 往返、随包嵌入 SCRIPTS 区段，
        /// 安装期由受约束引擎在钩子时机执行（沙箱+超时护栏）。空=不启用脚本，零行为变化。</summary>
        public List<SetupCraft.Core.Install.ScriptEntry> Scripts { get; set; }
        /// <summary>
        /// 工程资源库（图片等静态资源）。data URI 自包含随 setupcraft.json 往返；
        /// 页面元素用 Props["Source"]="res:&lt;key&gt;" 引用，出包时展开为 data URI。
        /// </summary>
        public List<ResourceEntry> Resources { get; set; }

        public StudioProject()
        {
            SchemaVersion = 1;
            AppName = "我的应用";
            AppVersion = "1.0.0";
            Publisher = "我的公司";
            ThemeName = "Light";
            InstallDirHint = "程序文件";
            AppendDirNameOnBrowse = true;
            CreateShortcut = true;
            CreateUninstaller = true;
            UpgradePolicy = SetupCraft.Core.Install.InstallVersionStrategies.Upgrade;
            EnableComponentModify = false;
            SupportUrl = string.Empty;
            HelpUrl = string.Empty;
            UpdateUrl = string.Empty;
            ShowModifyInControlPanel = false;
            ConfirmOnUninstall = true; // 安全默认：卸载先确认
            EnableUninstallWizard = true; // v2.1：默认带卸载导引页
            ElevationMode = "requireAdministrator";
            OutputFileName = string.Empty;
            ApplicationIcon = string.Empty;
            VersionCompany = string.Empty;
            SignCertPath = string.Empty;
            SignPassword = string.Empty;
            SignTimestampUrl = string.Empty;
            SignDualSign = false;
            SignVerifyAfter = true;
            Pages = new List<PageModel>();
            UninstallPages = new List<PageModel>();
            Actions = new List<InstallAction>();
            Features = new List<FeatureModel>();
            Hooks = new List<HookDef>();
            Variables = new Dictionary<string, string>(StringComparer.Ordinal);
            I18n = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            PayloadSources = new List<string>();
            PayloadInclude = new List<string>();
            PayloadExclude = new List<string>();
            UninstallExclude = new List<string>();
            MinOsVersion = string.Empty;
            Architectures = new List<string>();
            UpgradeUninstallCommand = string.Empty;
            UninstallKeepDataText = string.Empty;
            Prerequisites = new List<Prerequisite>();
            RunAfterFinishPath = string.Empty;
            RunAfterFinishArgs = string.Empty;
            RunAfterFinishWorkDir = string.Empty;
            PayloadByArch = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Scripts = new List<SetupCraft.Core.Install.ScriptEntry>();
            Resources = new List<ResourceEntry>();
        }
    }

    /// <summary>
    /// 安装动作（MANIFEST / plan[]）—— 只描述"做什么"，不含任何视觉属性。
    /// Kind 取值见 ActionKinds。Params 为键值参数（路径/注册表键/快捷方式目标等）。
    /// </summary>
    public sealed class InstallAction
    {
        public string Id { get; set; }
        public string Kind { get; set; }
        /// <summary>执行条件（PlanCondition 表达式）；空=总是执行。例如 "InstallDir != ''"。</summary>
        public string When { get; set; }
        /// <summary>此动作是否需要管理员权限（Plan.NeedsElevation 的来源之一）。</summary>
        public bool RequiresElevation { get; set; }
        /// <summary>所属组件 Id；空=总是安装。</summary>
        public string Feature { get; set; }
        /// <summary>Issue #2：执行阶段 prepare/install/finalize（默认 install）。编译期按此顺序稳定排序。</summary>
        public string Phase { get; set; }
        public Dictionary<string, string> Params { get; set; }

        public InstallAction()
        {
            Id = string.Empty;
            Kind = ActionKinds.CopyFiles;
            When = string.Empty;
            RequiresElevation = false;
            Feature = string.Empty;
            Phase = PhasePolicy.Install;
            Params = new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    /// <summary>安装动作类型白名单（V1 覆盖 docs 功能边界 13 项中的核心几项）。</summary>
    public static class ActionKinds
    {
        public const string CopyFiles = "copyFiles";
        public const string WriteRegistry = "writeRegistry";
        public const string CreateShortcut = "createShortcut";
        public const string SetEnvVar = "setEnvVar";
        public const string RegisterService = "registerService";
        public const string FileAssociation = "fileAssociation";
        public const string RegisterUninstall = "registerUninstall";
        public const string EnsureDir = "ensureDir";
        public const string ExtractFiles = "extractFiles";
        public const string DeleteFiles = "deleteFiles";
        public const string WriteConfig = "writeConfig";
        public const string Run = "run";

        // 删除/注销类动作：执行器早已实现（原本仅作回滚逆动作），现在显式开放给用户编排。
        public const string DeleteRegistryValue = "deleteRegistryValue";
        public const string DeleteShortcut = "deleteShortcut";
        public const string RestoreEnvVar = "restoreEnvVar";
        public const string UnregisterService = "unregisterService";
        public const string UnregisterUninstall = "unregisterUninstall";

        public static string[] All()
        {
            return new string[]
            {
                CopyFiles, ExtractFiles, EnsureDir, WriteConfig, DeleteFiles,
                WriteRegistry, CreateShortcut, SetEnvVar, FileAssociation,
                RegisterService, RegisterUninstall, Run,
                DeleteRegistryValue, DeleteShortcut, RestoreEnvVar,
                UnregisterService, UnregisterUninstall
            };
        }

        public static bool IsAllowed(string kind)
        {
            foreach (string k in All()) if (string.Equals(k, kind, StringComparison.Ordinal)) return true;
            return false;
        }
    }
}
