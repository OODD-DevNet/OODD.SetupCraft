using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using SetupCraft.Core.Context;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Serialization;
using SetupCraft.Core.Text;
using SetupCraft.UI.Abstractions.Contracts;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.UI.Wpf.Backend;

namespace SetupCraft.Launcher.Wpf
{
    /// <summary>
    /// SetupCraft WPF 宿主 —— 第一个可运行的 UI 承载体演示。
    /// 流程完全走抽象层：页面 JSON -> PageModel（Sc.Core）-> 选后端（IScUiBackend）-> IScPageView。
    /// 换 WinForm/Avalonia：只改 BuildRegistry 里注册的实现，下面所有代码零改动。
    /// </summary>
    public static class App
    {
        [STAThread]
        public static int Main(string[] args)
        {
            // bootstrap 拉起时带 --scbootstrap=<work目录>：走真实工程数据 + 安装执行链路。
            string bootstrapDir = ParseBootstrapDir(args);
            if (bootstrapDir != null)
                return RunRealSetup(bootstrapDir); // Issue #26：静默退出码透传给 bootstrap
            RunDemo();
            return ExitCodes.Success;
        }

        private static string ParseBootstrapDir(string[] args)
        {
            if (args == null) return null;
            const string flag = "--scbootstrap=";
            foreach (string a in args)
                if (a != null && a.StartsWith(flag, StringComparison.Ordinal))
                    return a.Substring(flag.Length).Trim('"');
            return null;
        }

        /// <summary>真实安装入口：先取单实例互斥锁（Issue #21），再执行安装；锁持有到安装/向导结束。</summary>
        private static int RunRealSetup(string workDir)
        {
            string productKey = ReadPackagePath(workDir);
            System.Threading.Mutex guard = SingleInstanceGuard.TryAcquire(
                SingleInstanceGuard.NameForProduct(productKey));
            if (guard == null)
            {
                // 第二个实例：静默模式返回约定退出码，交互模式提示后退出（Issue #21）。
                bool silent = IsSilentInfo(workDir);
                if (silent)
                    WriteSilentLog(workDir, ExitCodes.AnotherInstallRunning, InstallErrorCodes.None,
                        "另一个安装正在进行中");
                else
                    MessageBox.Show("另一个安装正在进行中，请等待其完成后再运行。",
                        "SetupCraft", MessageBoxButton.OK, MessageBoxImage.Information);
                return ExitCodes.AnotherInstallRunning;
            }
            try { return RunRealSetupCore(workDir); }
            finally { SingleInstanceGuard.Release(guard); }
        }

        /// <summary>从 bootstrap.info 读 setup.exe 路径作互斥键；读不到回退 workDir。</summary>
        private static string ReadPackagePath(string workDir)
        {
            try
            {
                string info = Path.Combine(workDir, "bootstrap.info");
                if (File.Exists(info))
                    foreach (string line in File.ReadAllLines(info))
                        if (line.StartsWith("packagePath=", StringComparison.OrdinalIgnoreCase))
                        {
                            string p = line.Substring("packagePath=".Length).Trim();
                            if (p.Length > 0) return p;
                        }
            }
            catch (Exception) { }
            return workDir ?? string.Empty;
        }

        /// <summary>读 bootstrap.info 的 silent 行判定是否静默安装。</summary>
        private static bool IsSilentInfo(string workDir)
        {
            try
            {
                string info = Path.Combine(workDir, "bootstrap.info");
                if (File.Exists(info))
                    foreach (string line in File.ReadAllLines(info))
                        if (line.StartsWith("silent=", StringComparison.OrdinalIgnoreCase))
                            return string.Equals(line.Substring(7).Trim(), "true", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>静默模式写统一格式的 setup-install.log（单实例拦截等未走 InstallOutcome 的路径）。</summary>
        private static void WriteSilentLog(string workDir, int exitCode, int errorCode, string message)
        {
            try
            {
                string ts = DateTime.Now.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                string line = InstallLogFormat.Line(ts, InstallLogFormat.Error, "install", errorCode,
                    message + "（退出码 " + exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                    "，" + ExitCodes.Describe(exitCode) + "）");
                File.WriteAllText(Path.Combine(workDir, "setup-install.log"),
                    line + Environment.NewLine, new UTF8Encoding(false));
            }
            catch (Exception) { }
        }

        /// <summary>真实安装：加载 work 目录工程数据；静默模式直接执行并返回退出码，否则显示向导。</summary>
        private static int RunRealSetupCore(string workDir)
        {
            try
            {
                SetupRuntime runtime = SetupRuntime.Load(workDir);
                if (runtime.Silent)
                {
                    InstallOutcome outcome = runtime.StartInstall();
                    int code = outcome.ToExitCode();
                    string log = Path.Combine(workDir, "setup-install.log");
                    // Issue #12：统一日志行格式 [时间][级别][步骤Id][错误码] 消息，错误码可在文档对照表检索。
                    string ts = DateTime.Now.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                    System.Text.StringBuilder sb = new System.Text.StringBuilder();
                    sb.Append(InstallLogFormat.Line(ts, InstallLogFormat.Info, "install", null,
                        "结果：" + (outcome.Success ? "成功" : "失败") + "，退出码 " +
                        code.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                        "（" + ExitCodes.Describe(code) + "）")).Append(Environment.NewLine);
                    if (!outcome.Success && !string.IsNullOrEmpty(outcome.Error))
                        sb.Append(InstallLogFormat.Line(ts, InstallLogFormat.Error, "install", outcome.ErrorCode,
                            outcome.Error + "[" + InstallErrorCodes.Describe(outcome.ErrorCode) + "]"))
                          .Append(Environment.NewLine);
                    foreach (string entry in outcome.Log)
                        sb.Append(InstallLogFormat.Line(ts, InstallLogFormat.Info, "action", null, entry))
                          .Append(Environment.NewLine);
                    File.WriteAllText(log, sb.ToString(), new UTF8Encoding(false));
                    return code;
                }
                Application app = new Application();
                // Issue #37：交互模式询问中断恢复策略（静默模式按 ResumeDecision 自动处理）。
                if (runtime.PendingResumeState != null)
                {
                    MessageBoxResult answer = MessageBox.Show(
                        "检测到上次未完成的安装，是否从中断处继续？\n选择“否”将重新开始全新安装。",
                        "SetupCraft", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
                    bool resume = answer == MessageBoxResult.Yes;
                    runtime.ResumePrompt = delegate(Journal.JournalState ignored) { return resume; };
                }
                runtime.AsyncInstall = true; // 交互安装后台执行，进度可实时绘制
                WizardWindow win = new WizardWindow(runtime);
                app.MainWindow = win;
                app.Run(win);
                return ExitCodes.Success;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ScLocalization.T("error.startFailed") + ex.Message, "SetupCraft", MessageBoxButton.OK, MessageBoxImage.Error);
                return ExitCodes.GenericFailure;
            }
        }

        private static void RunDemo()
        {
            ScUiBackendRegistry registry = BuildRegistry();
            IScUiBackend backend = registry.Resolve("wpf");
            if (backend == null || !backend.IsAvailable)
            {
                MessageBox.Show(ScLocalization.T("error.noBackend"), "SetupCraft", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            string json = LoadWelcomePage();
            PageModel page = PageModelSerializer.Deserialize(json);

            ScPageContext context = BuildContext();

            ScThemeTokens theme = BuiltInThemes.Light();
            IScPageView view = backend.CreatePage(page, context, theme);

            Application app = new Application();
            ScPageHost host = view as ScPageHost;
            if (host != null) app.MainWindow = host;
            app.Run(host);
        }

        /// <summary>
        /// 后端注册点。未来在此多注册 "winforms" / "avalonia" 实现，
        /// 宿主与内核均无需改动 —— 这就是"UI 只是承载体"。
        /// </summary>
        private static ScUiBackendRegistry BuildRegistry()
        {
            ScUiBackendRegistry r = new ScUiBackendRegistry();
            r.Register(new WpfUiBackend());
            return r;
        }

        private static ScPageContext BuildContext()
        {
            ScPageContext ctx = new ScPageContext();
            ctx.AppName = "SetupCraft 示例安装程序";
            ctx.AppVersion = "1.0.0";
            ctx.Publisher = "OODD";
            ctx.InstallPath = @"C:\Program Files\SetupCraft";
            ctx.LicenseText = "示例许可文本。";
            ctx.SetVariable("Greeting", "欢迎使用 SetupCraft");

            ctx.NextCommand = new ScDelegateCommand(delegate(object p)
            {
                ctx.SetProgress(0.5, string.Empty, string.Empty);
                MessageBox.Show("下一步（示例）", "SetupCraft");
            });
            ctx.BackCommand = new ScDelegateCommand(delegate(object p) { });
            ctx.CancelCommand = new ScDelegateCommand(delegate(object p) { Application.Current.Shutdown(); });
            return ctx;
        }

        private static string LoadWelcomePage()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream("SetupCraft.Launcher.Wpf.pages.welcome.json"))
            {
                if (s == null) throw new InvalidOperationException("Embedded page resource not found.");
                using (StreamReader reader = new StreamReader(s))
                    return reader.ReadToEnd();
            }
        }
    }
}
