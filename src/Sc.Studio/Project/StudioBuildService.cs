using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Core.Serialization;
using SetupCraft.Pack;

namespace SetupCraft.Studio.Project
{
    /// <summary>
    /// 工程保存 / 加载 / 构建出包。
    /// 构建走完整链路（docs/02 §1.4 / W10）：
    ///   StudioProject → MANIFEST/PAGES/THEME JSON → PlanCompiler → InstallPlan（dry-run）
    ///   → Sc.Pack 单文件容器（setup.pkg）→ ContainerReader 校验
    /// 产物含 setupcraft.json（可读工程）、setup.pkg（容器）、build-report.txt（审计）。
    /// </summary>
    public sealed class StudioBuildService
    {
        /// <summary>
        /// uninstall.exe 启动时必须与其同目录的运行时依赖（Sc.Install 引用 Sc.Pack）。
        /// 缺任一会在干净目标目录触发 0xE0434352（FileNotFoundException，崩在 try 之前、无卸载日志）。
        /// </summary>
        public static readonly string[] UninstallerDependencyDlls =
            new string[] { "Sc.Core.dll", "Sc.Install.dll", "Sc.Pack.dll", "Sc.UI.Wpf.dll", "Sc.UI.Abstractions.dll",
                // L3：卸载期 Lua 钩子所需（卸载器新增 Sc.Scripting 引用，MoonSharp 为其依赖）。
                "Sc.Scripting.dll", "MoonSharp.Interpreter.dll" };

        /// <summary>
        /// 纯函数：检查 payload 根目录里 uninstall.exe 的依赖是否齐全。
        /// 根目录无 uninstall.exe 时返回空列表（未启用卸载器，不算缺失）。
        /// </summary>
        public static IList<string> FindMissingUninstallerDeps(string payloadRootDir)
        {
            List<string> missing = new List<string>();
            if (string.IsNullOrEmpty(payloadRootDir) || !Directory.Exists(payloadRootDir)) return missing;
            if (!File.Exists(Path.Combine(payloadRootDir, "uninstall.exe"))) return missing;
            foreach (string dll in UninstallerDependencyDlls)
                if (!File.Exists(Path.Combine(payloadRootDir, dll))) missing.Add(dll);
            return missing;
        }

        public sealed class Result
        {
            public bool Ok { get; set; }
            public string Message { get; set; }
            public string OutputPath { get; set; }
            /// <summary>产物是否为可运行 setup.exe（false=仅容器包占位，必须让用户知道）。</summary>
            public bool Runnable { get; set; }
            public readonly List<string> Warnings = new List<string>();
        }

        /// <summary>U17：用户在 Studio 出包时可选的包类型。pkg 只作调试/二次制包中间产物，不可双击安装。</summary>
        public enum BuildArtifactKind
        {
            RunnableExe = 0,
            DataPkg = 1,
            RunnableExeWithMsi = 2
        }

        /// <summary>U17：包类型显示名（工具栏下拉直接显示）。</summary>
        public static string ArtifactLabel(BuildArtifactKind kind)
        {
            switch (kind)
            {
                case BuildArtifactKind.DataPkg: return "数据容器 setup.pkg（不可安装）";
                case BuildArtifactKind.RunnableExeWithMsi: return "安装包 setup.exe + setup.msi";
                default: return "安装包 setup.exe（默认）";
            }
        }

        /// <summary>U17：目录选择框提示随包类型变化，避免"说好 exe、实际出 pkg"的错配。</summary>
        public static string ArtifactFolderHint(BuildArtifactKind kind)
        {
            switch (kind)
            {
                case BuildArtifactKind.DataPkg: return "选择数据容器输出目录（目录内将生成 setup.pkg，不能双击安装）";
                case BuildArtifactKind.RunnableExeWithMsi: return "选择安装包输出目录（目录内将生成 setup.exe 与 setup.msi）";
                default: return "选择安装包输出目录（目录内将生成 setup.exe）";
            }
        }

        /// <summary>
        /// U30：产物降级为 setup.pkg 时的「说人话」提示（纯函数、可单测）。
        /// 旧提示只写「补齐 bootstrap/runtime」，用户根本不知道那是什么。这里解释成大白话并给出可操作步骤。
        /// missingStub / missingRuntime 分别标记缺哪一样，文案会点名具体缺的东西。
        /// </summary>
        public static string DegradedBuildHint(bool missingStub, bool missingRuntime, string studioBaseDir)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine("！本次只生成了 setup.pkg —— 它只是安装包的数据文件，不能双击安装。");
            sb.AppendLine("要生成可双击安装的 setup.exe，还缺以下组件：");
            if (missingStub) sb.AppendLine("  · 启动引导程序（SetupCraft.Bootstrap.exe）—— 双击 setup.exe 时负责启动安装的壳");
            if (missingRuntime) sb.AppendLine("  · 安装器程序（runtime 文件夹，内含 SetupCraft.exe）—— 真正显示安装向导的程序");
            sb.AppendLine("怎么办（二选一）：");
            sb.AppendLine("  1) 如果你是从安装包装的 Studio：重新用完整安装包安装 Studio，");
            sb.AppendLine("     安装目录下的 SetupCraft.Bootstrap.exe 和 runtime 文件夹会自动就位，再构建即可。");
            sb.AppendLine("  2) 如果你是开发者/绿色版：先用 Visual Studio 编译 Sc.Bootstrap 和 Sc.Launcher.Wpf 两个工程，");
            sb.AppendLine("     再把它们的产物（SetupCraft.Bootstrap.exe 与含 SetupCraft.exe 的 runtime 目录）");
            sb.AppendLine("     放到 Studio 主程序所在目录，重新构建。");
            if (!string.IsNullOrEmpty(studioBaseDir))
                sb.AppendLine("  （Studio 当前目录：" + studioBaseDir + "）");
            sb.AppendLine("  高级：也可用命令行 sc build --stub <bootstrap.exe> --runtime <runtime目录> 显式指定。");
            return sb.ToString();
        }

        public static Result Save(StudioProject project, string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, ProjectSerializer.Serialize(project), new UTF8Encoding(false));
                return new Result { Ok = true, Message = "已保存：" + path, OutputPath = path };
            }
            catch (Exception ex)
            {
                return new Result { Ok = false, Message = "保存失败：" + ex.Message };
            }
        }

        public static StudioProject Load(string path)
        {
            string json = File.ReadAllText(path);
            return ProjectSerializer.Deserialize(json);
        }

        /// <summary>
        /// 默认 bootstrap stub —— 与 CLI 同口径：先分发布局（与 Studio/sc.exe 同目录），
        /// 再开发布局 Release 优先、Debug 回退，并兼容测试宿主目录。
        /// 旧版只看 Debug 单一路径，从 Release Studio 或 _studio_package/cli 启动时找不到依赖，
        /// 静默降级出 setup.pkg（用户截图实测），故这里对齐 CLI 的多候选解析。
        /// </summary>
        public static string ResolveDefaultStub()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string published = Path.Combine(baseDir, "SetupCraft.Bootstrap.exe");
            if (File.Exists(published)) return published;
            foreach (string cfg in new string[] { "Release", "Debug" })
            {
                string dev = Path.GetFullPath(Path.Combine(baseDir,
                    "..", "..", "..", "..", "Sc.Bootstrap", "bin", cfg, "net40", "SetupCraft.Bootstrap.exe"));
                if (File.Exists(dev)) return dev;
                string test = Path.GetFullPath(Path.Combine(baseDir,
                    "..", "..", "..", "..", "..", "src", "Sc.Bootstrap", "bin", cfg, "net40", "SetupCraft.Bootstrap.exe"));
                if (File.Exists(test)) return test;
            }
            return null;
        }

        /// <summary>默认 RUNTIME 目录 —— 与 ResolveDefaultStub 同口径（分发布局 / Release / Debug / 测试宿主）。</summary>
        public static string ResolveDefaultRuntime()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string published = Path.Combine(baseDir, "runtime");
            if (Directory.Exists(published) && File.Exists(Path.Combine(published, "SetupCraft.exe"))) return published;
            foreach (string cfg in new string[] { "Release", "Debug" })
            {
                string dev = Path.GetFullPath(Path.Combine(baseDir,
                    "..", "..", "..", "..", "Sc.Launcher.Wpf", "bin", cfg, "net40"));
                if (Directory.Exists(dev) && File.Exists(Path.Combine(dev, "SetupCraft.exe"))) return dev;
                string test = Path.GetFullPath(Path.Combine(baseDir,
                    "..", "..", "..", "..", "..", "src", "Sc.Launcher.Wpf", "bin", cfg, "net40"));
                if (Directory.Exists(test) && File.Exists(Path.Combine(test, "SetupCraft.exe"))) return test;
            }
            return null;
        }

        /// <summary>默认卸载器（Sc.Uninstaller 产物）。勾选"注册卸载项"时随 PAYLOAD 一起打包。</summary>
        public static string ResolveDefaultUninstaller()
        {
            return ResolveDefaultUninstaller(AppDomain.CurrentDomain.BaseDirectory);
        }

        /// <summary>
        /// 可测纯函数：按宿主基目录解析默认卸载器。与 CLI 的 ResolveDefaultStub/Runtime 同口径——
        /// 分发布局优先（与宿主同目录），开发布局 Release 优先、Debug 回退。
        /// 旧版 Debug 在 Release 前，导致 sc build 从 Release 宿主出发时误打进陈旧的 Debug exe
        /// （§6.7 "卸载钩子失败日志未见 1202 码"疑点同源）；Release 优先杜绝旧版潜伏。
        /// </summary>
        public static string ResolveDefaultUninstaller(string baseDir)
        {
            if (string.IsNullOrEmpty(baseDir)) return null;
            // 分发布局：uninstall.exe 与宿主（sc.exe / Studio）同目录
            string published = Path.Combine(baseDir, "uninstall.exe");
            if (File.Exists(published)) return published;
            string[] candidates = new string[]
            {
                // 从 src/Sc.Studio/bin/Release/net48 出发 —— Release 优先
                Path.Combine(baseDir, "..", "..", "..", "..", "Sc.Uninstaller", "bin", "Release", "net40", "uninstall.exe"),
                Path.Combine(baseDir, "..", "..", "..", "..", "Sc.Uninstaller", "bin", "Debug", "net40", "uninstall.exe"),
                // 从 tests/Sc.Tests/bin/Release/net48 出发（测试宿主）—— Release 优先
                Path.Combine(baseDir, "..", "..", "..", "..", "..", "src", "Sc.Uninstaller", "bin", "Release", "net40", "uninstall.exe"),
                Path.Combine(baseDir, "..", "..", "..", "..", "..", "src", "Sc.Uninstaller", "bin", "Debug", "net40", "uninstall.exe"),
                // 从出包分发布局 build/_studio_package/cli 出发（sc.exe 宿主）—— 上三级到仓库根再进 src。
                // 无此候选时 ResolveDefaultUninstaller 返回 null，payloadSources 直接复制的 uninstall.exe
                // 不会走 CombinePayloadDir 的品牌图标写入，控制面板显示通用文档图标（ICON_COUNT=0）。
                Path.Combine(baseDir, "..", "..", "..", "src", "Sc.Uninstaller", "bin", "Release", "net40", "uninstall.exe"),
                Path.Combine(baseDir, "..", "..", "..", "src", "Sc.Uninstaller", "bin", "Debug", "net40", "uninstall.exe")
            };
            foreach (string c in candidates)
            {
                string p = Path.GetFullPath(c);
                if (File.Exists(p)) return p;
            }
            return null;
        }

        /// <summary>
        /// 可测纯函数：解析品牌图标字节，供 setup.exe 与卸载器（控制面板 DisplayIcon）共用。
        /// 控制面板「程序和功能」列表图标来自 ARP DisplayIcon → {InstallDir}\uninstall.exe，
        /// 因此两处必须同源。未设置/文件缺失/格式非真 ICO 一律回退内置默认并给出人话告警，
        /// 避免"以为设了 logo，结果显示打包器图标"的静默困惑。
        /// </summary>
        public static byte[] ResolveBrandIconBytes(StudioProject project, out string warning)
        {
            warning = null;
            string path = project == null ? null : project.ApplicationIcon;
            if (string.IsNullOrWhiteSpace(path))
            {
                warning = "未设置「安装包图标」：控制面板与 setup.exe 将显示 SetupCraft 默认图标。如需品牌图标，请在 工程设置 → 安装包图标 选择 .ico 文件。";
                return PeIconWriter.GetDefaultIcon();
            }
            if (!File.Exists(path))
            {
                warning = "安装包图标文件不存在：" + path + "（回退 SetupCraft 默认图标，控制面板也会显示默认图标）。";
                return PeIconWriter.GetDefaultIcon();
            }
            byte[] bytes;
            try { bytes = File.ReadAllBytes(path); }
            catch (Exception ex)
            {
                warning = "安装包图标读取失败：" + path + "（" + ex.Message + "）；回退 SetupCraft 默认图标。";
                return PeIconWriter.GetDefaultIcon();
            }
            if (PeIconWriter.ParseIcon(bytes) == null)
            {
                warning = "安装包图标不是有效的 .ico 文件：" + path +
                          "（把 PNG 改扩展名不算；回退 SetupCraft 默认图标，控制面板也会显示默认图标）。";
                return PeIconWriter.GetDefaultIcon();
            }
            return bytes;
        }

        /// <summary>构建出包：真实容器 + Plan 编译审计（占位 stub 形态，兼容旧调用）。</summary>
        public static Result Build(StudioProject project, string outputDir)
        {
            return Build(project, outputDir, null, null);
        }

        /// <summary>
        /// 构建出包：可注入真实 bootstrap stub 与 RUNTIME 目录，产出可运行的 setup.exe。
        /// stubPath/runtimeDir 为 null 时退化为占位形态（setup.pkg）。
        /// </summary>
        public static Result Build(StudioProject project, string outputDir, string stubPath, string runtimeDir)
        {
            return Build(project, outputDir, stubPath, runtimeDir, false, null);
        }

        /// <summary>
        /// 构建出包 + 可选 A′ MSI 哑外壳（v1.2.3）。
        /// generateMsi=true 时，在 setup.exe 产出后额外生成一个 .msi（外部 wix CLI）。
        /// msiBuilder 可注入（测试用 Fake 不触碰真实 wix）；为空则用真实实现。
        /// MSI 失败仅记 Warning，不使主构建失败（企业分发是增强，不是主产物）。
        /// </summary>
        public static Result Build(StudioProject project, string outputDir, string stubPath, string runtimeDir,
                                   bool generateMsi, MsiPackageBuilder msiBuilder)
        {
            try
            {
                // Issue #32：按目标架构（环境变量 OODD_BUILD_ARCH，缺省本机架构）选择 payload 源。
                string arch = Environment.GetEnvironmentVariable("OODD_BUILD_ARCH");
                if (string.IsNullOrEmpty(arch))
                    arch = System.IntPtr.Size == 8 ? "x64" : "x86";
                List<string> archSources = ArchPayloadResolver.Resolve(project.PayloadByArch, arch);
                if (archSources != null)
                    project.PayloadSources = archSources; // 构建期一次性替换；文档说明优先级高于通用源
                if (!Directory.Exists(outputDir)) Directory.CreateDirectory(outputDir);
                // 构建元数据（工程副本 / 报告）写入 _build 子目录，交付根只留 setup.exe 一个文件。
                string metaDir = Path.Combine(outputDir, "_build");
                if (!Directory.Exists(metaDir)) Directory.CreateDirectory(metaDir);

                // ① 编译 Plan（dry-run：只编译不执行，输出可审计动作清单）
                InstallPlan plan = CompilePlan(project);
                StringBuilder report = new StringBuilder();
                bool signFailed = false; // v1.2.5：签名/验签硬失败标记，可疑产物绝不标记为构建成功
                report.AppendLine("SetupCraft 构建报告");
                report.AppendLine("==================");
                report.AppendLine("产品：" + project.AppName + " " + project.AppVersion);
                report.AppendLine("发布者：" + project.Publisher);
                report.AppendLine("主题：" + project.ThemeName);
                report.AppendLine("页面数：" + project.Pages.Count);
                report.AppendLine("安装动作数：" + project.Actions.Count);
                report.AppendLine("编译后 Plan 步骤数：" + plan.Actions.Count);
                report.AppendLine("PlanHash：" + plan.PlanHash);
                report.AppendLine("提权策略：" + ElevationPolicy.Normalize(project.ElevationMode) +
                                  "（UAC 提示：" + ElevationPolicy.NeedsPrompt(project.ElevationMode) + "）");
                report.AppendLine("需要提权：" + plan.NeedsElevation);
                // 图标报告必须反映真实解析结果：空值/路径失效/非真 ICO 都回退内置默认并留告警，
                // 不能写死"已写入 PE 资源"误导用户以为自定义图标生效。
                string reportIconWarning;
                ResolveBrandIconBytes(project, out reportIconWarning);
                report.AppendLine("安装包图标：" + (string.IsNullOrEmpty(reportIconWarning)
                    ? (string.IsNullOrEmpty(project.ApplicationIcon) ? "内置默认图标" : project.ApplicationIcon) + "（写入 PE 资源）"
                    : reportIconWarning + " → 回退内置默认图标"));
                if (!string.IsNullOrEmpty(reportIconWarning)) report.AppendLine("  警告：" + reportIconWarning);
                report.AppendLine("VERSIONINFO：CompanyName=" + (project.Publisher ?? string.Empty) +
                    " / FileDescription=" + (project.AppName ?? string.Empty) + " 安装包 / ProductVersion=" + (project.AppVersion ?? string.Empty));
                report.AppendLine("-- Plan 动作清单（dry-run）--");
                foreach (PlanAction a in plan.Actions)
                    report.AppendLine("  " + a.Id + " | " + a.Action +
                        (a.Rollback == null ? " [不可回滚]" : " [可回滚→" + a.Rollback.Action + "]"));
                foreach (string w in plan.Warnings) report.AppendLine("  警告：" + w);

                // ② 构建单文件容器
                PackageBuilder.Input pin = new PackageBuilder.Input();
                pin.ManifestJson = BuildManifestJson(project);
                pin.PagesJson = PagesJson(project);
                pin.ThemeJson = "{\"preset\":\"" + project.ThemeName + "\"}";
                // 多语言表直接来自工程模型，写入 I18N 区段；不再读外部 i18n.json 附件。
                // 兼容旧工程：若工程 I18n 为空但目录里有历史 i18n.json，迁移一次进模型。
                if (project.I18n == null || project.I18n.Count == 0)
                {
                    string legacyPath = Path.Combine(outputDir, "i18n.json");
                    if (File.Exists(legacyPath))
                    {
                        try
                        {
                            JsonValue legacy = JsonParser.Parse(File.ReadAllText(legacyPath, Encoding.UTF8));
                            if (legacy != null && legacy.Kind == JsonValue.JsonKind.Object)
                                foreach (KeyValuePair<string, JsonValue> lang in legacy.ObjectValue)
                                {
                                    if (lang.Value == null || lang.Value.Kind != JsonValue.JsonKind.Object) continue;
                                    Dictionary<string, string> t = new Dictionary<string, string>(StringComparer.Ordinal);
                                    foreach (KeyValuePair<string, JsonValue> pair in lang.Value.ObjectValue)
                                        if (pair.Value != null && pair.Value.Kind == JsonValue.JsonKind.String)
                                            t[pair.Key] = pair.Value.StringValue;
                                    project.I18n[lang.Key] = t;
                                }
                        }
                        catch { }
                    }
                }
                JsonValue i18nDom = ProjectSerializer.I18nToJson(project.I18n);
                // 没有任何翻译语种时不写 I18N 区段（维持旧工程 5 区段形态）
                if (project.I18n != null && project.I18n.Count > 0)
                    pin.I18nJson = JsonWriter.ToJson(i18nDom);
                // Lua 脚本：有脚本文档才写 SCRIPTS 区段（无脚本工程保持原区段形态，零回归）。
                if (project.Scripts != null && project.Scripts.Count > 0)
                {
                    JsonValue scriptsRoot = JsonValue.OfObject();
                    JsonValue arr = JsonValue.OfArray();
                    foreach (SetupCraft.Core.Install.ScriptEntry s in project.Scripts)
                    {
                        if (s == null || string.IsNullOrWhiteSpace(s.Source)) continue;
                        JsonValue sj = JsonValue.OfObject();
                        sj.Set("name", JsonValue.OfString(s.Name ?? string.Empty));
                        sj.Set("source", JsonValue.OfString(s.Source));
                        sj.Set("timeoutMs", JsonValue.OfNumber(s.TimeoutMs));
                        sj.Set("maxMemoryMb", JsonValue.OfNumber(s.MaxMemoryMb));
                        arr.Add(sj);
                    }
                    scriptsRoot.Set("scripts", arr);
                    if (arr.ArrayValue.Count > 0) pin.ScriptsJson = JsonWriter.ToJson(scriptsRoot);
                }
                // 工程副本在迁移完成后落盘：确保旧 i18n.json 的内容进到 setupcraft.json 的 i18n 字段
                File.WriteAllText(Path.Combine(metaDir, "setupcraft.json"),
                    ProjectSerializer.Serialize(project), new UTF8Encoding(false));
                string tempPayloadDir;
                IList<string> payloadWarnings;
                pin.PayloadDir = CombinePayloadDir(outputDir, project, out tempPayloadDir, out payloadWarnings);
                pin.StubPath = stubPath;
                pin.RuntimeDir = runtimeDir;
                // S10 提权三档：非默认档时对 stub / runtime launcher 的 PE manifest 做等长替换，
                // 用临时副本构建，绝不污染用户原始 stub/runtime 产物。默认档零改动。
                string tempStubPath, tempRuntimeDir;
                PrepareElevationInputs(pin, project.ElevationMode, out tempStubPath, out tempRuntimeDir);
                bool hasStub = !string.IsNullOrEmpty(pin.StubPath) && File.Exists(pin.StubPath);
                bool hasRuntime = !string.IsNullOrEmpty(pin.RuntimeDir) && Directory.Exists(pin.RuntimeDir) &&
                                  File.Exists(Path.Combine(pin.RuntimeDir, "SetupCraft.exe"));
                bool runnable = hasStub && hasRuntime;
                List<string> warnings = new List<string>();
                foreach (string pw in payloadWarnings) warnings.Add(pw);
                // Issue #11 真正闭环：applicationIcon 此前只做 JSON 往返，出包从未消费。
                // 在签名前用 Win32 UpdateResource 给 stub 临时副本写图标；原始 stub 绝不改动。
                string tempIconStub = null;
                string tempVersionStub = null;
                if (hasStub)
                {
                    // 品牌图标选择统一走 ResolveBrandIconBytes：控制面板 DisplayIcon → uninstall.exe 同源。
                    // 未设置/路径失效/格式非真 ICO 都给出人话告警，不再静默回退成打包器默认图标。
                    string iconWarning;
                    byte[] brandIcon = ResolveBrandIconBytes(project, out iconWarning);
                    if (!string.IsNullOrEmpty(iconWarning)) warnings.Add(iconWarning);
                    if (brandIcon != null)
                    {
                        tempIconStub = PeIconWriter.PrepareIconStubBytes(pin.StubPath, brandIcon);
                        if (tempIconStub != null) pin.StubPath = tempIconStub;
                        else warnings.Add("安装包图标写入失败：" +
                            (string.IsNullOrEmpty(project.ApplicationIcon) ? "内置默认图标" : project.ApplicationIcon) +
                            "（产物可能无图标）。");
                    }
                }
                // InstallForge 反馈：UAC 弹窗读的是 stub 的 VERSIONINFO（FileDescription），
                // 此前只写图标没写版本资源，永远显示 "SetupCraft.Bootstrap"。与图标共用同一临时副本。
                if (hasStub)
                {
                    tempVersionStub = tempIconStub;
                    if (tempVersionStub == null)
                    {
                        tempVersionStub = PeVersionWriter.PrepareTempStub(pin.StubPath);
                        if (tempVersionStub != null) pin.StubPath = tempVersionStub;
                    }
                    if (tempVersionStub == null)
                        warnings.Add("VERSIONINFO 写入失败：无法创建 stub 临时副本（UAC 可能显示默认程序名）。");
                    else if (!PeVersionWriter.Apply(tempVersionStub,
                        string.IsNullOrEmpty(project.VersionCompany) ? project.Publisher : project.VersionCompany,
                        string.IsNullOrEmpty(project.AppName) ? "SetupCraft" : project.AppName + " 安装包",
                        project.AppName, project.AppVersion))
                        warnings.Add("VERSIONINFO 写入失败（UAC 可能显示默认程序名）。");
                }
                if (!hasStub) warnings.Add("缺少「启动引导程序」SetupCraft.Bootstrap.exe：产物只能是 setup.pkg（不能双击安装）。用完整安装包重装 Studio，或编译 Sc.Bootstrap 工程后把它放到 Studio 目录。");
                if (!hasRuntime) warnings.Add("缺少「安装器程序目录」runtime（内含 SetupCraft.exe）：装出来的包没有安装界面。用完整安装包重装 Studio，或编译 Sc.Launcher.Wpf 后把 runtime 放到 Studio 目录。");
                // 卸载器存在性/依赖告警已移入 CombinePayloadDir（基于 PAYLOAD 实际内容判断，避免发布布局误报）。
                // Issue #40：构建期校验 payload 相对路径长度（超 MAX_PATH 告警）。
                foreach (string wp in WarnLongPaths(project))
                    warnings.Add(wp);
                byte[] pkg = new PackageBuilder().Build(pin);
                // Issue #11：产物名模板（默认 setup.exe / setup.pkg，零回归）。
                string defaultName = runnable ? "setup.exe" : "setup.pkg";
                string pkgName = runnable
                    ? OutputNamePolicy.Resolve(project.OutputFileName, project.AppName, project.AppVersion, defaultName)
                    : defaultName;
                string pkgPath = Path.Combine(outputDir, pkgName);
                File.WriteAllBytes(pkgPath, pkg);
                // 载荷字节已编入 pkg，临时物化目录可安全清理
                if (!string.IsNullOrEmpty(tempPayloadDir))
                {
                    try { Directory.Delete(tempPayloadDir, true); } catch { }
                }
                // S10：临时提权档 stub / runtime 副本（字节已编入 pkg）同样清理
                if (!string.IsNullOrEmpty(tempStubPath))
                {
                    try { File.Delete(tempStubPath); } catch { }
                }
                if (!string.IsNullOrEmpty(tempIconStub))
                {
                    try { File.Delete(tempIconStub); } catch { }
                }
                if (!string.IsNullOrEmpty(tempVersionStub) && tempVersionStub != tempIconStub)
                {
                    try { File.Delete(tempVersionStub); } catch { }
                }
                if (!string.IsNullOrEmpty(tempRuntimeDir))
                {
                    try { Directory.Delete(tempRuntimeDir, true); } catch { }
                }

                // ③ 回读校验（W10：产物可解析、区段 SHA 全通过）
                ScContainerReader reader = ScContainerReader.Parse(pkg);
                bool verified = reader.VerifyAll();
                report.AppendLine("-- 容器校验 --");
                report.AppendLine("区段数：" + reader.Entries.Count);
                report.AppendLine("多语言表：" + (string.IsNullOrEmpty(pin.I18nJson) ? "未配置" : "已打包（I18N 区段）"));
                report.AppendLine("Lua 脚本：" + (string.IsNullOrEmpty(pin.ScriptsJson) ? "未配置" : "已打包（SCRIPTS 区段·沙箱执行）"));
                report.AppendLine("SHA-256 全通过：" + verified);
                report.AppendLine("产物：" + pkgName + "（" + pkg.Length + " 字节）" + (runnable ? " [可运行 stub+runtime]" : " [占位/降级产物]"));
                foreach (string warn in warnings) report.AppendLine("  ！" + warn);

                // ④ Authenticode 签名（docs/07 §3 头号纪律：最后一步，哈希覆盖 stub+overlay）。
                // 无证书/无 signtool → 优雅跳过（开发期未签名产物合法）；签名失败不影响已构建的产物。
                if (runnable && !string.IsNullOrEmpty(project.SignCertPath))
                {
                    SignOptions so = new SignOptions();
                    so.CertPath = project.SignCertPath;
                    // Issue #35：密码支持 %ENV% / @keyfile 引用；真实密码只在内存使用，不回写工程。
                    try { so.Password = SecretResolver.Resolve(project.SignPassword); }
                    catch (Exception ex)
                    {
                        report.AppendLine("-- Authenticode 签名 --");
                        report.AppendLine("失败：" + ex.Message + "（产物未签名，可设置环境变量后重试）");
                        throw;
                    }
                    so.TimestampUrl = project.SignTimestampUrl ?? string.Empty;
                    so.EnableDualSign = project.SignDualSign;
                    so.VerifyAfterSign = project.SignVerifyAfter;
                    SignResult sr = new AuthenticodeSigner().Sign(pkgPath, so);
                    report.AppendLine("-- Authenticode 签名 --");
                    // S10 顺序不变量：所有 manifest patch（stub/runtime/uninstaller）都在签名前完成，
                    // 故签名哈希覆盖最终字节；若日后调整出包顺序，必须保持"先 patch 后签"。
                    report.AppendLine("模式：" + (project.SignDualSign ? "双签（SHA1 主签 + SHA256 追加）" : "单签（SHA256）") +
                                      " / 验签自检：" + (project.SignVerifyAfter ? "开" : "关"));
                    report.AppendLine("结果：" + (sr.Ok ? "已签名" : (sr.Skipped ? "跳过（未签名）" : "失败")) + "：" + sr.Message);
                    if (!string.IsNullOrEmpty(sr.CommandLine)) report.AppendLine("命令：" + sr.CommandLine);
                    if (!sr.Ok && !sr.Skipped)
                    {
                        // v1.2.5：签名工具报错或验签失败即硬失败——半签名/可疑产物绝不标记为构建成功。
                        string fail = "签名/验签未通过：" + sr.Message + "（产物 " + pkgName + " 请勿分发）";
                        warnings.Add(fail);
                        signFailed = true;
                    }
                }
                else
                {
                    report.AppendLine("-- Authenticode 签名 --");
                    report.AppendLine(runnable ? "跳过：工程未配置签名证书（setup-unsigned 语义）" : "跳过：占位产物不签名");
                }

                // ⑬ v1.2.3：可选 A′ MSI 哑外壳。仅可运行 setup.exe 才生成（占位包无法嵌入）。
                //    失败只记 Warning，不改变主构建 Ok（企业分发是增强，不是主产物）。
                if (generateMsi)
                {
                    report.AppendLine("-- A′ MSI 企业分发外壳 --");
                    if (runnable && verified)
                    {
                        MsiPackageBuilder msi = msiBuilder ?? new MsiPackageBuilder();
                        MsiPackageBuilder.Options mo = new MsiPackageBuilder.Options();
                        mo.AppName = project.AppName;
                        mo.AppVersion = project.AppVersion;
                        mo.Publisher = project.Publisher;
                        mo.SetupExePath = pkgPath;
                        mo.OutputMsiPath = Path.Combine(outputDir, "setup.msi");
                        mo.EnableEnterpriseProperties = true;   // v1.2.4: INSTALLDIR/LOG/LANG/SETVAR*
                        MsiPackageBuilder.BuildResult mr = msi.Build(mo);
                        report.AppendLine(mr.Message);
                        if (mr.Ok) report.AppendLine("MSI UpgradeCode：" + MsiPackageBuilder.DeterministicUpgradeCode(project.AppName, project.Publisher));
                        else warnings.Add(mr.Message);
                    }
                    else
                    {
                        string skip = "MSI 跳过：主产物非可运行 setup.exe（占位包无法生成企业外壳）";
                        report.AppendLine(skip);
                        warnings.Add(skip);
                    }
                }

                File.WriteAllText(Path.Combine(metaDir, "build-report.txt"), report.ToString(), new UTF8Encoding(false));

                Result result = new Result
                {
                    Ok = verified && !signFailed,
                    Runnable = runnable,
                    Message = "构建" + (verified ? (signFailed ? "成功但签名未通过" : "成功") : "产物校验失败") +
                              "：" + project.Pages.Count + " 页 / " + plan.Actions.Count +
                              " 步骤 / " + reader.Entries.Count + " 区段 → " + pkgPath,
                    OutputPath = pkgPath
                };
                result.Warnings.AddRange(warnings);
                return result;
            }
            catch (Exception ex)
            {
                return new Result { Ok = false, Message = "构建失败：" + ex.Message };
            }
        }

        /// <summary>Studio 工程 → Core ManifestInput → InstallPlan（显示≠安装的桥接点）。
        /// 无显式选择时用各 Feature 的 SelectedByDefault 作为选择集。</summary>
        public static InstallPlan CompilePlan(StudioProject project)
        {
            List<string> defaults = new List<string>();
            foreach (FeatureModel f in project.Features)
                if (f.SelectedByDefault || f.Required || !f.ShowDuringInstall) defaults.Add(f.Id);
            return CompilePlan(project, defaults);
        }

        /// <summary>
        /// Studio 工程 → Core ManifestInput（纯数据映射，编译期与出包共用）。
        /// selectedComponents=null 时不并入页面选择；调用方可在运行时补充。
        /// </summary>
        public static ManifestInput ToManifestInput(StudioProject project, IList<string> selectedComponents)
        {
            ManifestInput manifest = new ManifestInput();
            foreach (KeyValuePair<string, string> kv in project.Variables) manifest.Variables[kv.Key] = kv.Value;
            // Issue #41：卸载排除清单经 Variables 注入运行时 ctx，供 UninstallManifest.FromPlan 快照。
            if (project.UninstallExclude != null && project.UninstallExclude.Count > 0)
                manifest.Variables["__uninstallExclude"] = string.Join(";", project.UninstallExclude.ToArray());
            // v1.3.1：升级策略注入 manifest 变量，供 Launcher 版本门禁读取。
            manifest.Variables["__upgradePolicy"] = SetupCraft.Core.Install.InstallVersionStrategies.Normalize(project.UpgradePolicy);
            // v2.0：组件级增量维护开关注入 manifest 变量，供 Launcher 在 Repair 决策时自动请求 Modify。
            manifest.Variables["__enableComponentModify"] = project.EnableComponentModify ? "true" : "false";
            // Issue #38：系统要求写入 manifest 变量，供 Launcher 预检读取。
            if (!string.IsNullOrEmpty(project.MinOsVersion)) manifest.Variables["__minOsVersion"] = project.MinOsVersion;
            if (project.Architectures != null && project.Architectures.Count > 0)
                manifest.Variables["__architectures"] = string.Join(";", project.Architectures.ToArray());
            // Issue #8：卸载"保留用户数据"提示文案注入（宿主卸载器显示；实际保留由 #41 排除清单保证）。
            if (!string.IsNullOrEmpty(project.UninstallKeepDataText))
                manifest.Variables["__uninstallKeepDataText"] = project.UninstallKeepDataText;
            // v2.1：卸载向导开关 + 自定义页面（注入 manifest → ctx → UninstallManifest → uninstall.exe）。
            manifest.Variables["__enableUninstallWizard"] = project.EnableUninstallWizard ? "true" : "false";
            if (project.UninstallPages != null && project.UninstallPages.Count > 0)
                manifest.Variables["__uninstallPagesJson"] = UninstallPagesJson(project);
            // Issue #5：完成后运行配置注入（成功时由 Launcher 启动，默认空=不启用）。
            if (!string.IsNullOrEmpty(project.RunAfterFinishPath))
            {
                manifest.Variables["__runAfterFinishPath"] = project.RunAfterFinishPath;
                manifest.Variables["__runAfterFinishArgs"] = project.RunAfterFinishArgs ?? string.Empty;
                manifest.Variables["__runAfterFinishWorkDir"] = project.RunAfterFinishWorkDir ?? string.Empty;
            }
            foreach (HookDef h in project.Hooks) manifest.Hooks.Add(h);

            // 有 Feature 定义时启用组件裁剪；必选项始终并入选择集。
            // ShowDuringInstall=false 的组件不在选择页出现，故默认并入选择集（静默安装）。
            if (project.Features.Count > 0)
            {
                manifest.ApplyFeatureFilter = true;
                foreach (FeatureModel f in project.Features)
                    if ((f.Required || !f.ShowDuringInstall) && !manifest.SelectedComponents.Contains(f.Id))
                        manifest.SelectedComponents.Add(f.Id);
                if (selectedComponents != null)
                    foreach (string c in selectedComponents)
                        if (!string.IsNullOrEmpty(c) && !manifest.SelectedComponents.Contains(c))
                            manifest.SelectedComponents.Add(c);
            }

            // Issue #7：升级安装——先执行旧版卸载命令（最前置），成功后再装新版。
            // when=__oldVersionDetected == true（由前置探测/页面脚本驱动；留空用户可改 always）。
            if (!string.IsNullOrEmpty(project.UpgradeUninstallCommand))
            {
                ActionInput up = new ActionInput();
                up.Id = "upgrade-uninstall-old";
                up.Kind = ActionIds.Run;
                up.When = "__oldVersionDetected == true";
                up.Params["command"] = project.UpgradeUninstallCommand;
                up.Params["successCodes"] = "0,3010";
                manifest.Actions.Add(up);
            }

            // Issue #39：外部依赖链——每个 prerequisite 转为主安装最前面的 run 动作，
            // 用 when 判定缺失、successCodes 判定成功；失败即终止（TransactionRunner 事务保证后续不执行）。
            if (project.Prerequisites != null)
            {
                int pIdx = 0;
                foreach (Prerequisite pr in project.Prerequisites)
                {
                    if (string.IsNullOrEmpty(pr.InstallCommand)) continue;
                    pIdx++;
                    ActionInput pai = new ActionInput();
                    pai.Id = "prereq-" + (string.IsNullOrEmpty(pr.Id) ? pIdx.ToString() : pr.Id);
                    pai.Kind = ActionIds.Run;
                    pai.When = pr.When ?? string.Empty;
                    pai.Params["command"] = pr.InstallCommand;
                    pai.Params["successCodes"] = string.IsNullOrEmpty(pr.SuccessCodes) ? "0,3010" : pr.SuccessCodes;
                    // v1.3.4：RequiresRestart 死字段接线——依赖声明"安装后需重启"时，
                    // 即便静默命令返回 0 也要标记重启（如 .NET Runtime 安装器返回 0 但要求重启）。
                    if (pr.RequiresRestart) pai.Params["forceRestartOnSuccess"] = "true";

                    // v1.3.4 载荷时序修复：依赖包（PayloadPath）此前只写死变量、无人读取，
                    // 而 run 动作在 install 阶段先于用户 extractFiles 执行 → 命令引用的包路径悬空。
                    // 这里为每个有 PayloadPath 的依赖生成一个 prepare 阶段、带 include 过滤的
                    // extractFiles：只把该依赖包从 PAYLOAD 流式释放到 payloadDir，随后 run 即可引用
                    // {PayloadDir}\<PayloadPath>。include 保证不把整个载荷重复解一遍（大包双重 I/O）。
                    if (!string.IsNullOrEmpty(pr.PayloadPath))
                    {
                        string rel = pr.PayloadPath.Replace('/', '\\').TrimStart('\\');
                        ActionInput ea = new ActionInput();
                        ea.Id = "prereq-extract-" + (string.IsNullOrEmpty(pr.Id) ? pIdx.ToString() : pr.Id);
                        ea.Kind = ActionIds.ExtractFiles;
                        ea.Phase = PhasePolicy.Prepare;
                        ea.When = pr.When ?? string.Empty; // 与 run 同条件：已装则连释放也跳过
                        ea.Params["source"] = "payload";
                        ea.Params["target"] = "{payloadDir}";
                        ea.Params["include"] = rel;
                        manifest.Actions.Add(ea);
                        // E8：旧的 __prereq_<id> / __prereq_<id>_payload 变量只写不读（全仓无 Get），
                        // 载荷路径已由上方的 source=payload + include=相对路径传递，故不再注入冗余变量。
                    }
                    manifest.Actions.Add(pai);
                }
            }

            foreach (InstallAction a in project.Actions)
            {
                string actionId;
                if (!ActionIds.TryMapStudioKind(a.Kind, out actionId)) continue; // 未映射动作在编译期裁剪
                ActionInput ai = new ActionInput();
                ai.Id = a.Id;
                ai.Kind = actionId;
                ai.When = a.When ?? string.Empty;
                ai.Phase = PhasePolicy.Normalize(a.Phase);
                ai.RequiresElevation = a.RequiresElevation || RequiresElevation(a);
                ai.Feature = a.Feature ?? string.Empty;
                foreach (KeyValuePair<string, string> kv in a.Params) ai.Params[kv.Key] = kv.Value;
                // WYSIWYG 出包纪律：有显式载荷时 copyFiles.source 恒为 "payload" 占位符，
                // 运行时由 bootstrap 释放目录解析；绝不把构建机的绝对路径写进目标机清单。
                if (a.Kind == ActionKinds.CopyFiles && project.PayloadSources != null && project.PayloadSources.Count > 0)
                    ai.Params["source"] = "payload";
                manifest.Actions.Add(ai);
            }

            // 卸载器开关接线：勾选后自动追加 RegisterUninstall 动作（若工程未显式添加）。
            if (project.CreateUninstaller && !HasAction(project, ActionKinds.RegisterUninstall))
            {
                ActionInput un = new ActionInput();
                un.Id = "auto-registerUninstall";
                un.Kind = ActionIds.RegisterUninstall;
                un.Params["id"] = project.AppName;
                un.Params["name"] = project.AppName + " " + project.AppVersion;
                un.Params["uninstaller"] = "\"{InstallDir}\\uninstall.exe\"";
                un.Params["publisher"] = project.Publisher ?? string.Empty;
                un.Params["displayVersion"] = project.AppVersion ?? string.Empty;
                un.Params["displayIcon"] = "{InstallDir}\\uninstall.exe";
                un.Params["installLocation"] = "{InstallDir}";
                // 控制面板「程序和功能」展示元数据（空值由 executor 跳过，零回归）。
                if (!string.IsNullOrEmpty(project.SupportUrl)) un.Params["urlInfoAbout"] = project.SupportUrl;
                if (!string.IsNullOrEmpty(project.HelpUrl)) un.Params["helpLink"] = project.HelpUrl;
                if (!string.IsNullOrEmpty(project.UpdateUrl)) un.Params["urlUpdateInfo"] = project.UpdateUrl;
                // v2.0：控制面板更改入口——executor 按此参数写 NoModify=0 + ModifyPath
                // （指向 setup.exe 并带 /Set:__requestModify=true，从 ctx.payloadPackage 取路径）。
                if (project.ShowModifyInControlPanel && project.EnableComponentModify)
                    un.Params["modifyable"] = "true";
                // 卸载确认（安全默认开）：executor 据此决定 QuietUninstallString 是否带 /S。
                // true → 不带 /S → 控制面板/设置应用卸载也先弹确认框；显式命令行 /S 仍静默。
                un.Params["confirmOnUninstall"] = project.ConfirmOnUninstall ? "true" : "false";
                manifest.Actions.Add(un);
            }
            return manifest;
        }

        /// <summary>按用户选中的组件编译 Plan：未选中的 Feature 所关联动作被裁剪。</summary>
        public static InstallPlan CompilePlan(StudioProject project, IList<string> selectedComponents)
        {
            ManifestInput manifest = ToManifestInput(project, selectedComponents);
            InstallContext ctx = new InstallContext();
            ctx.Set("AppName", project.AppName);
            ctx.Set("AppVersion", project.AppVersion);
            ctx.Set("Publisher", project.Publisher);
            if (!project.Variables.ContainsKey("InstallDir"))
                ctx.Set("InstallDir", Path.Combine(ctx.Sys.Get("programFiles") ?? "C:\\Program Files", project.AppName));

            return new PlanCompiler().Compile(manifest, ctx);
        }

        /// <summary>供测试/工具读取出包 Manifest JSON（与出包区段内容同源）。</summary>
        public static string BuildManifestForTest(StudioProject project) { return BuildManifestJson(project); }

        private static string BuildManifestJson(StudioProject project)
        {
            // 出包写"完整清单"：所有动作 + 全部组件默认选中（运行时 Launcher 按页面实际选择重建 Plan）。
            List<string> allFeatures = new List<string>();
            foreach (FeatureModel f in project.Features) allFeatures.Add(f.Id);
            ManifestInput manifest = ToManifestInput(project, allFeatures);

            ManifestDocument doc = new ManifestDocument();
            doc.AppName = project.AppName;
            doc.AppVersion = project.AppVersion;
            doc.Publisher = project.Publisher;
            string license;
            doc.LicenseText = project.Variables.TryGetValue("LicenseText", out license) ? license : string.Empty;
            doc.InstallDirHint = project.InstallDirHint ?? string.Empty;
            doc.AppendDirNameOnBrowse = project.AppendDirNameOnBrowse;
            doc.CreateShortcut = project.CreateShortcut;
            doc.CreateUninstaller = project.CreateUninstaller;
            doc.Manifest = manifest;
            return ManifestSerializer.Serialize(doc);
        }

        /// <summary>
        /// 根据 Feature 定义生成一个"组件选择"页：每个组件一个 CheckBox，
        /// Binding/WriteVar="component:&lt;id&gt;" → 运行时读写 SelectedComponents（驱动 PlanCompiler 裁剪）。
        /// 必选组件以文案标注、初值选中并禁用勾选（IsEnabled=false），用户不可取消——
        /// 与 Studio 设计态 FeaturePanel 的"必选项恒定勾选且禁用"语义一致。禁用态由 ScBuilder
        /// 统一应用 PageElement.IsEnabled，运行时 CheckBox 变灰不可点，防止截图里"必选还能取消"。
        /// </summary>
        public static PageModel BuildComponentSelectionPage(List<FeatureModel> features)
        {
            PageModel page = new PageModel();
            page.Id = "components";
            page.Title = "选择组件";
            page.DesignWidth = 640;
            page.DesignHeight = 440;
            PageElement card = new PageElement();
            card.Id = "card"; card.Type = ElementTypes.Card;
            card.X = 24; card.Y = 24; card.Width = 592; card.Height = 392;
            page.Elements.Add(card);
            PageElement headline = new PageElement();
            headline.Id = "headline"; headline.Type = ElementTypes.Label;
            headline.Text = "请选择要安装的组件"; headline.Variant = "title";
            headline.X = 56; headline.Y = 56; headline.Width = 528; headline.Height = 40;
            page.Elements.Add(headline);

            double y = 112;
            foreach (FeatureModel f in features)
            {
                if (string.IsNullOrEmpty(f.Id)) continue;
                // 不显示在安装页的组件静默安装（已由 ToManifestInput 并入 SelectedComponents），
                // 不在选择页生成 CheckBox——用户既看不到也无法取消。
                if (!f.ShowDuringInstall) continue;
                PageElement cb = new PageElement();
                cb.Id = "component-" + f.Id;
                cb.Type = ElementTypes.CheckBox;
                cb.Text = string.IsNullOrEmpty(f.Name) ? f.Id : f.Name + (f.Required ? "（必选）" : string.Empty);
                cb.ToolTip = f.Required ? (string.IsNullOrEmpty(f.Description) ? "必选组件，始终安装，不可取消" : f.Description + "（必选，不可取消）") : (f.Description ?? string.Empty);
                // 必选组件锁定:禁用勾选，用户无法取消（ScBuilder 统一应用 PageElement.IsEnabled）。
                cb.IsEnabled = !f.Required;
                cb.Binding = "component:" + f.Id;
                cb.WriteVar = "component:" + f.Id;
                cb.X = 72; cb.Y = y; cb.Width = 480; cb.Height = 32;
                page.Elements.Add(cb);
                y += 42;
            }
            // 页内导航按钮：自动生成的组件页也走 WYSIWYG，避免运行时宿主兜底条"悬浮"在页面下方突兀出现
            PageElement back = new PageElement();
            back.Id = "backBtn"; back.Type = ElementTypes.Button; back.Text = "上一步";
            back.Variant = "back"; back.X = 400; back.Y = 344; back.Width = 96; back.Height = 40;
            page.Elements.Add(back);
            // 组件选择页是安装前的最后一站：选完组件点此按钮立即安装（variant=install，不判断末页），
            // 装完由 SetupRuntime 回 Wizard 继续后续页（finish）；组件选择在先、安装在后才符合真实语义。
            PageElement install = new PageElement();
            install.Id = "installBtn"; install.Type = ElementTypes.Button; install.Text = "立即安装";
            install.Variant = "install"; install.X = 508; install.Y = 344; install.Width = 96; install.Height = 40;
            page.Elements.Add(install);
            return page;
        }

        /// <summary>
        /// U14：出包前把事件动作里的「脚本引用」展开成源码副本（不污染工程模型）。
        /// 工程 JSON 保留 ScriptRef 引用关系，运行时只读 Content，因此脚本改一次所有引用事件自动同步。
        /// 找不到脚本时保留原 Content 并在调用方日志记 Warn（这里保持纯函数、零副作用）。
        /// </summary>
        private static List<PageModel> ExpandScriptRefs(List<PageModel> pages, List<SetupCraft.Core.Install.ScriptEntry> scripts)
        {
            List<PageModel> result = new List<PageModel>();
            if (pages == null) return result;
            foreach (PageModel page in pages)
            {
                if (page == null) { result.Add(page); continue; }
                PageModel copy = new PageModel
                {
                    Id = page.Id, Title = page.Title,
                    DesignWidth = page.DesignWidth, DesignHeight = page.DesignHeight
                };
                foreach (PageElement e in page.Elements)
                {
                    PageElement ec = new PageElement();
                    CopyElement(e, ec, scripts);
                    copy.Elements.Add(ec);
                }
                ExpandInto(page.Events, copy.Events, scripts);
                foreach (PageHook h in page.Hooks)
                {
                    if (h == null) continue;
                    PageHook nh = new PageHook
                    {
                        Id = h.Id, Point = h.Point, Kind = h.Kind, ScriptRef = h.ScriptRef,
                        Command = h.Command, When = h.When, ContinueOnError = h.ContinueOnError
                    };
                    if (!string.IsNullOrEmpty(h.ScriptRef) && scripts != null)
                    {
                        foreach (SetupCraft.Core.Install.ScriptEntry s in scripts)
                            if (s != null && string.Equals(s.Name, h.ScriptRef, StringComparison.OrdinalIgnoreCase))
                            { nh.Command = s.Source ?? string.Empty; break; }
                    }
                    copy.Hooks.Add(nh);
                }
                result.Add(copy);
            }
            return result;
        }

        private static void CopyElement(PageElement src, PageElement dst, List<SetupCraft.Core.Install.ScriptEntry> scripts)
        {
            dst.Id = src.Id; dst.Type = src.Type; dst.X = src.X; dst.Y = src.Y;
            dst.Width = src.Width; dst.Height = src.Height; dst.Text = src.Text;
            dst.Binding = src.Binding; dst.WriteVar = src.WriteVar; dst.Variant = src.Variant;
            dst.ToolTip = src.ToolTip; dst.IsEnabled = src.IsEnabled; dst.IsVisible = src.IsVisible;
            dst.CornerRadius = src.CornerRadius; dst.FontSize = src.FontSize; dst.FontWeight = src.FontWeight;
            dst.Background = src.Background; dst.Foreground = src.Foreground; dst.BorderBrush = src.BorderBrush;
            dst.BorderThickness = src.BorderThickness; dst.Padding = src.Padding;
            if (src.Props != null)
                dst.Props = new Dictionary<string, string>(src.Props, StringComparer.OrdinalIgnoreCase);
            ExpandInto(src.Events, dst.Events, scripts);
        }

        private static void ExpandInto(List<SetupCraft.Core.Events.EventBinding> source,
            List<SetupCraft.Core.Events.EventBinding> target,
            List<SetupCraft.Core.Install.ScriptEntry> scripts)
        {
            if (source == null) return;
            foreach (SetupCraft.Core.Events.EventBinding b in source)
            {
                if (b == null) continue;
                SetupCraft.Core.Events.EventBinding nb = new SetupCraft.Core.Events.EventBinding { Event = b.Event };
                foreach (SetupCraft.Core.Events.EventAction a in b.Actions)
                {
                    if (a == null) continue;
                    SetupCraft.Core.Events.EventAction na = new SetupCraft.Core.Events.EventAction
                    {
                        Id = a.Id, Kind = a.Kind, Content = a.Content, ScriptRef = a.ScriptRef,
                        TimeoutMs = a.TimeoutMs, ContinueOnError = a.ContinueOnError,
                        RollbackOnFailure = a.RollbackOnFailure, Rollback = a.Rollback, When = a.When
                    };
                    if (!string.IsNullOrEmpty(a.ScriptRef) && scripts != null)
                    {
                        foreach (SetupCraft.Core.Install.ScriptEntry s in scripts)
                            if (s != null && string.Equals(s.Name, a.ScriptRef, StringComparison.OrdinalIgnoreCase))
                            { na.Content = s.Source ?? string.Empty; break; }
                    }
                    nb.Actions.Add(na);
                }
                target.Add(nb);
            }
        }

        private static string PagesJson(StudioProject project)
        {
            // 组件选择页：有 Feature 定义且启用组件裁剪时自动生成，插入到最后一个"完成"页之前。
            List<PageModel> pages = new List<PageModel>(project.Pages);
            if (project.Features.Count > 0)
            {
                bool anyFeature = false;
                foreach (FeatureModel f in project.Features)
                    if (!string.IsNullOrEmpty(f.Id)) { anyFeature = true; break; }
                if (anyFeature)
                {
                    PageModel componentPage = BuildComponentSelectionPage(project.Features);
                    int insertAt = pages.Count;
                    for (int i = 0; i < pages.Count; i++)
                        if (string.Equals(pages[i].Id, "finish", StringComparison.OrdinalIgnoreCase)) { insertAt = i; break; }
                    pages.Insert(insertAt, componentPage);
                }
            }

            // U14：出包副本展开「脚本引用」为源码；工程模型不动，脚本改一次所有引用事件同步生效。
            pages = ExpandScriptRefs(pages, project.Scripts);
            // 资源库：res:key → data URI，资源不落安装目录、不污染工程模型。
            pages = ResourceLibrary.ResolvePages(pages, project);
            // 用 Core 的确定性序列化逐页输出（PageModelSerializer 已保证键排序）
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"pages\":[");
            for (int i = 0; i < pages.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(SetupCraft.Core.Serialization.PageModelSerializer.Serialize(pages[i]));
            }
            sb.Append("]}");
            return sb.ToString();
        }

        /// <summary>测试入口：出包后的 PAGES JSON（含自动生成的组件页）。</summary>
        public static string PagesJsonForTest(StudioProject project) { return PagesJson(project); }

        /// <summary>
        /// v2.1：自定义卸载页面 JSON（与安装 PAGES 区段同构）。
        /// 工程未编辑卸载页时返回空串——卸载器随即使用 DefaultUninstallPages 内置默认页。
        /// </summary>
        public static string UninstallPagesJson(StudioProject project)
        {
            if (project == null || project.UninstallPages == null || project.UninstallPages.Count == 0)
                return string.Empty;
            // U14：卸载页同样展开脚本引用（卸载向导的 Lua 动作来自这里）。
            List<PageModel> pages = ExpandScriptRefs(project.UninstallPages, project.Scripts);
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"pages\":[");
            for (int i = 0; i < pages.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(SetupCraft.Core.Serialization.PageModelSerializer.Serialize(pages[i]));
            }
            sb.Append("]}");
            return sb.ToString();
        }

        /// <summary>
        /// S10 提权三档：非默认档时对 stub/runtime 的 PE manifest 做等长替换，写入临时副本。
        /// 返回需要构建后清理的临时路径；默认档（requireAdministrator）零改动、返回 null。
        /// </summary>
        private static void PrepareElevationInputs(PackageBuilder.Input pin, string elevationMode,
                                                   out string tempStubPath, out string tempRuntimeDir)
        {
            tempStubPath = null;
            tempRuntimeDir = null;
            if (ManifestElevationPatcher.NormalizeLevel(elevationMode) == "requireAdministrator")
                return; // 默认档：零改动零开销
            if (!string.IsNullOrEmpty(pin.StubPath) && File.Exists(pin.StubPath))
            {
                try
                {
                    byte[] pe = ManifestElevationPatcher.ApplyLevel(File.ReadAllBytes(pin.StubPath), elevationMode);
                    string tmp = Path.Combine(Path.GetTempPath(), "sc-elev-stub-" + Guid.NewGuid().ToString("N") + ".exe");
                    File.WriteAllBytes(tmp, pe);
                    tempStubPath = tmp;
                    pin.StubPath = tmp;
                }
                catch (Exception) { /* patch 失败：保留原 stub（安全降级，只是该档位未生效） */ }
            }
            if (!string.IsNullOrEmpty(pin.RuntimeDir) && Directory.Exists(pin.RuntimeDir))
            {
                try
                {
                    string tmpDir = Path.Combine(Path.GetTempPath(), "sc-elev-runtime-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(tmpDir);
                    foreach (string f in Directory.GetFiles(pin.RuntimeDir, "*", SearchOption.AllDirectories))
                    {
                        string rel = f.Substring(pin.RuntimeDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        string dst = Path.Combine(tmpDir, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(dst));
                        byte[] bytes = File.ReadAllBytes(f);
                        if (string.Equals(Path.GetFileName(f), "SetupCraft.exe", StringComparison.OrdinalIgnoreCase))
                            bytes = ManifestElevationPatcher.ApplyLevel(bytes, elevationMode);
                        File.WriteAllBytes(dst, bytes);
                    }
                    tempRuntimeDir = tmpDir;
                    pin.RuntimeDir = tmpDir;
                }
                catch (Exception) { /* patch 失败：保留原 runtime */ }
            }
        }

        private static string CombinePayloadDir(string outputDir, StudioProject project, out string tempDir,
                                                 out IList<string> payloadWarnings)
        {
            tempDir = null;
            payloadWarnings = new List<string>();
            string uninstaller = project.CreateUninstaller ? ResolveDefaultUninstaller() : null;
            bool hasSources = project.PayloadSources != null && project.PayloadSources.Count > 0;

            // 旧工程的 copyFiles.source 绝对路径（回退载荷源）
            string legacySource = null;
            if (!hasSources)
            {
                foreach (InstallAction a in project.Actions)
                {
                    if (a.Kind != ActionKinds.CopyFiles) continue;
                    string source;
                    if (a.Params.TryGetValue("source", out source) && !string.IsNullOrEmpty(source)
                        && Path.IsPathRooted(source) && Directory.Exists(source))
                    { legacySource = source; break; }
                }
            }
            if (!hasSources && string.IsNullOrEmpty(legacySource) && string.IsNullOrEmpty(uninstaller))
                return null; // 无 payload 时生成空 PAYLOAD 区段

            // 需要并入 uninstall.exe 时必须物化到临时 stage，绝不污染用户的源目录
            string stage = Path.Combine(Path.GetTempPath(), "sc-payload-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            if (hasSources)
            {
                int seq = 0;
                foreach (string raw in project.PayloadSources)
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    string src = raw.Trim();
                    if (!File.Exists(src) && !Directory.Exists(src)) continue;
                    string name = Path.GetFileName(src.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (string.IsNullOrEmpty(name)) name = "item" + seq;
                    string dest = Path.Combine(stage, name);
                    if (File.Exists(dest) || Directory.Exists(dest))
                        dest = Path.Combine(stage, (seq + 1) + "_" + name);
                    seq++;
                    try
                    {
                        if (Directory.Exists(src)) CopyTree(src, dest, project.PayloadInclude, project.PayloadExclude);
                        else File.Copy(src, dest, true);
                    }
                    catch { /* 单个文件失败不阻断整包 */ }
                }
            }
            else if (!string.IsNullOrEmpty(legacySource))
            {
                // 旧语义：source 目录内容即安装到目标目录的内容，平铺到 stage 根
                foreach (string f in Directory.GetFiles(legacySource))
                {
                    if (!GlobFilter.Include(Path.GetFileName(f), project.PayloadInclude, project.PayloadExclude)) continue;
                    try { File.Copy(f, Path.Combine(stage, Path.GetFileName(f)), true); } catch { }
                }
                foreach (string d in Directory.GetDirectories(legacySource))
                    try { CopyTree(legacySource, d, Path.Combine(stage, Path.GetFileName(d)), project.PayloadInclude, project.PayloadExclude); } catch { }
            }
            string destUn = Path.Combine(stage, "uninstall.exe");
            // 默认卸载器只在 PAYLOAD 尚未提供同名文件时复制：发布布局下 ResolveDefaultUninstaller()
            // 可能为 null，此时用户自己列进 payloadSources 的 uninstall.exe 仍须走下面的品牌图标写入。
            if (!string.IsNullOrEmpty(uninstaller) && !File.Exists(destUn))
            {
                try
                {
                    File.Copy(uninstaller, destUn, true);
                    // S12 长路径：卸载器 config 必须与 exe 同目录随包
                    string unCfg = uninstaller + ".config";
                    if (File.Exists(unCfg)) File.Copy(unCfg, Path.Combine(stage, "uninstall.exe.config"), true);
                }
                catch { }
            }
            if (File.Exists(destUn))
            {
                try
                {
                    // 控制面板「程序和功能」图标来自 ARP DisplayIcon（指向 uninstall.exe）。
                    // 与 setup.exe 同源走 ResolveBrandIconBytes；写入失败必须告警，绝不静默留通用图标。
                    // 图标选择告警由 Build 的 stub 分支统一输出，避免同一次构建刷两条重复提示。
                    string iconWarning;
                    byte[] unIconBytes = ResolveBrandIconBytes(project, out iconWarning);
                    if (unIconBytes != null && !PeIconWriter.ApplyBytes(destUn, unIconBytes))
                        payloadWarnings.Add("卸载器图标写入失败：" + destUn + "；控制面板可能显示通用图标。");
                    // S10：卸载器 manifest 同样按档位改写（asInvoker 档下卸载不应强制 UAC）
                    if (ManifestElevationPatcher.NormalizeLevel(project.ElevationMode) != "requireAdministrator")
                    {
                        byte[] ub = ManifestElevationPatcher.ApplyLevel(File.ReadAllBytes(destUn), project.ElevationMode);
                        File.WriteAllBytes(destUn, ub);
                    }
                }
                catch { }
            }

            // v1.1 真机可信（2026-11-20 加固）：uninstall.exe 启动必须同目录带齐 Sc.Core/Sc.Install/Sc.Pack，
            // 缺任一在干净目录崩 0xE0434352（崩在 try 之前、无卸载日志），且只在真机暴露。
            // 这里做无条件兜底：只要 stage 根有 uninstall.exe，缺的依赖先从卸载器产物目录补，
            // 再退而从 payload 任意子目录（如 cli/、net48/ 里已随带的同名 DLL）提升到根——
            // 这样即便 payloadSources 手工清单漏列根目录 DLL 也不会漏带。仍缺则告警。
            if (File.Exists(Path.Combine(stage, "uninstall.exe")))
            {
                string unDir = Path.GetDirectoryName(uninstaller);
                foreach (string dep in UninstallerDependencyDlls)
                {
                    string destDep = Path.Combine(stage, dep);
                    if (File.Exists(destDep)) continue; // 根目录已齐全，不覆盖
                    string srcDep = !string.IsNullOrEmpty(unDir) ? Path.Combine(unDir, dep) : null;
                    if (srcDep == null || !File.Exists(srcDep))
                        srcDep = FindFileInSubtrees(stage, dep); // 从 cli/ net48/ 等子目录提升
                    if (!string.IsNullOrEmpty(srcDep))
                        try { File.Copy(srcDep, destDep, true); } catch { }
                }
                foreach (string missing in FindMissingUninstallerDeps(stage))
                    payloadWarnings.Add("卸载器依赖缺失：" + missing +
                        " 未随 PAYLOAD 打入根目录，干净目录卸载会崩 0xE0434352——请把该文件列入 payloadSources 或构建 Sc.Uninstaller 工程。");
            }
            else if (project.CreateUninstaller)
            {
                // 基于 PAYLOAD 实际内容判断，而非"能否定位默认 uninstaller 路径"——
                // 后者在发布布局（CLI 从 bin 目录运行）会误报：payloadSources 已显式列了解压器却仍告警。
                payloadWarnings.Add("已勾选注册卸载项，但 PAYLOAD 未包含 uninstall.exe：请把卸载器列入 payloadSources 或构建 Sc.Uninstaller 工程，否则安装后卸载项指向不存在的程序。");
            }

            // v1.3.4：依赖包载荷校验。pr.PayloadPath 是相对 PAYLOAD 根的路径（如 redist\vc.exe），
            // 用户须把依赖包所在目录加入 payloadSources（CopyTree 会保留子目录结构）。
            // 若 stage 里找不到该相对路径文件，prepare extractFiles 的 include 会扑空、run 命令悬空——
            // 这里显式告警，避免静默失败。
            if (project.Prerequisites != null)
            {
                foreach (Prerequisite pr in project.Prerequisites)
                {
                    if (string.IsNullOrEmpty(pr.PayloadPath)) continue;
                    string rel = pr.PayloadPath.Replace('/', '\\').TrimStart('\\');
                    if (!File.Exists(Path.Combine(stage, rel)))
                        payloadWarnings.Add("依赖包载荷缺失：" + pr.PayloadPath +
                            " 未出现在 PAYLOAD 中（依赖 " + (string.IsNullOrEmpty(pr.Id) ? pr.InstallCommand : pr.Id) +
                            " 的安装命令会找不到文件）——请把依赖包所在目录（而非单文件）加入 payloadSources，保留相对路径结构。");
                }
            }
            tempDir = stage;
            return stage;
        }

        /// <summary>在目录下递归找指定文件名，返回第一个命中路径；找不到返回 null。</summary>
        private static string FindFileInSubtrees(string root, string fileName)
        {
            try
            {
                foreach (string f in Directory.GetFiles(root, fileName, SearchOption.AllDirectories))
                    return f;
            }
            catch { }
            return null;
        }

        /// <summary>Issue #40：构建期检测 payload 相对路径超 MAX_PATH 的情况并给出告警。</summary>
        private static IList<string> WarnLongPaths(StudioProject project)
        {
            List<string> warns = new List<string>();
            if (project.PayloadSources == null) return warns;
            foreach (string src in project.PayloadSources)
            {
                if (string.IsNullOrEmpty(src) || !Directory.Exists(src)) continue;
                string root = src.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string[] files = Directory.GetFiles(src, "*", SearchOption.AllDirectories);
                foreach (string f in files)
                {
                    string rel = f.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (LongPathUtil.IsTooLong(rel))
                    {
                        warns.Add("payload 相对路径超过 260 字符（" + rel.Length + "）：" + rel +
                                  " —— 安装到深目录可能触发 PathTooLongException；建议缩短目录层级或启用系统 LongPathsEnabled。");
                        break; // 每个源只报一次，避免刷屏
                    }
                }
            }
            return warns;
        }

        private static void CopyTree(string srcDir, string dstDir)
        {
            CopyTree(srcDir, dstDir, null, null);
        }

        /// <summary>Issue #33：按 glob 规则过滤文件（相对 payloadSource 根目录的完整路径），rules 为空时行为与旧版一致。</summary>
        private static void CopyTree(string srcDir, string dstDir, IList<string> include, IList<string> exclude)
        {
            CopyTree(srcDir, srcDir, dstDir, include, exclude);
        }

        /// <summary>
        /// 递归复制：rel 始终相对 rootDir（payloadSource 根），不能相对当前 srcDir——
        /// 否则深层文件只剩 basename，runtimes/**、dir/** 这类带目录的 exclude 永远匹配不上。
        /// </summary>
        private static void CopyTree(string rootDir, string srcDir, string dstDir, IList<string> include, IList<string> exclude)
        {
            Directory.CreateDirectory(dstDir);
            foreach (string f in Directory.GetFiles(srcDir))
            {
                string rel = f.Substring(rootDir.TrimEnd(Path.DirectorySeparatorChar).Length).TrimStart(Path.DirectorySeparatorChar);
                if (!GlobFilter.Include(rel, include, exclude)) continue;
                File.Copy(f, Path.Combine(dstDir, Path.GetFileName(f)), true);
            }
            foreach (string d in Directory.GetDirectories(srcDir))
                CopyTree(rootDir, d, Path.Combine(dstDir, Path.GetFileName(d)), include, exclude);
        }

        /// <summary>工程是否显式包含某类动作。</summary>
        private static bool HasAction(StudioProject project, string kind)
        {
            foreach (InstallAction a in project.Actions)
                if (string.Equals(a.Kind, kind, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>
        /// 估算动作是否需要提权：服务/卸载注册、写 HKLM、系统级环境变量需管理员权限。
        /// 修复"PlanAction.RequiresElevation 存在但编译输入从不设置、NeedsElevation 恒 false"的缺口。
        /// </summary>
        private static bool RequiresElevation(InstallAction a)
        {
            if (a.Kind == ActionKinds.RegisterService || a.Kind == ActionKinds.RegisterUninstall) return true;
            string v;
            if (a.Kind == ActionKinds.WriteRegistry && a.Params.TryGetValue("key", out v) &&
                v != null && v.StartsWith("HKLM", StringComparison.OrdinalIgnoreCase)) return true;
            if (a.Kind == ActionKinds.SetEnvVar && a.Params.TryGetValue("machine", out v) &&
                string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string Escape(string s)
        {
            return (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
