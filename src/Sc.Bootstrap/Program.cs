using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace SetupCraft.Bootstrap
{
    /// <summary>
    /// 单文件 setup.exe 入口（自解压 stub）。
    /// 流程：读自身 overlay → 校验区段 → 带进度地释放 RUNTIME/PAYLOAD/清单 → 拉起真正的安装界面。
    /// 自包含：不引用任何自定义 DLL，运行时只需 .NET Framework 4。
    /// 交互模式先显示解压进度窗（后台线程执行），静默 /S 路径保持纯同步无 UI。
    /// </summary>
    public static class Program
    {
        private static readonly string LogPath = Path.Combine(Path.GetTempPath(), "setupcraft-bootstrap.log");
        // /LOG= 指定路径时日志改写到该路径（默认仍写 LogPath）——此前只清空指定文件却仍写默认路径，
        // 导致调用方（静默验收脚本）读指定日志永远为空。
        private static string _logPath = LogPath;

        // Issue #26：静默安装退出码规范（与 Core.Install.ExitCodes 对齐；stub 自包含故内联常量）。
        private const int ExitSuccess = 0;
        private const int ExitRestartRequired = 3010;
        private const int ExitUserCancelled = 1602;
        private const int ExitAnotherInstallRunning = 1618; // Issue #21：另一安装进行中（由 Launcher 返回，bootstrap 仅透传）
        private const int ExitGenericFailure = 1603;

        [STAThread]
        public static int Main(string[] args)
        {
            // 主流工具对标：静默 /S、目录 /D=路径、日志 /LOG=路径、语言 /LANG=zh-CN。
            bool silent = false;
            string dirOverride = string.Empty;
            string logOverride = string.Empty;
            string language = string.Empty;
            // Issue #34：/Set:NAME=VALUE 覆盖任意工程变量。用 List 保序、重复后者胜。
            System.Collections.Generic.List<string> varOverrides = new System.Collections.Generic.List<string>();
            if (args != null)
            {
                foreach (string raw in args)
                {
                    string a = raw ?? string.Empty;
                    if (string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(a, "-s", StringComparison.Ordinal) ||
                        string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase)) silent = true;
                    else if (a.StartsWith("/D=", StringComparison.OrdinalIgnoreCase)) dirOverride = a.Substring(3);
                    else if (a.StartsWith("/LOG=", StringComparison.OrdinalIgnoreCase)) logOverride = a.Substring(5);
                    else if (a.StartsWith("/LANG=", StringComparison.OrdinalIgnoreCase)) language = a.Substring(6);
                    else if (a.StartsWith("/Set:", StringComparison.OrdinalIgnoreCase))
                    {
                        string spec = a.Substring(5);
                        if (spec.IndexOf('=') > 0) varOverrides.Add(spec);
                    }
                }
            }
            if (!string.IsNullOrEmpty(logOverride))
            {
                try
                {
                    string parent = Path.GetDirectoryName(logOverride);
                    if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent)) Directory.CreateDirectory(parent);
                    File.WriteAllText(logOverride, "", new UTF8Encoding(false));
                    _logPath = logOverride;
                }
                catch { }
            }
            BootstrapOptions options = new BootstrapOptions(silent, dirOverride, logOverride, language, varOverrides);

            if (silent)
            {
                try { return RunExtract(options, null); }
                catch (Exception ex)
                {
                    Log("失败：" + ex);
                    return ExitGenericFailure; // 静默模式不弹窗，退出码即结果（Issue #26）
                }
            }

            Application.EnableVisualStyles();
            using (ExtractProgressForm form = new ExtractProgressForm(options))
                Application.Run(form);
            return ExitSuccess; // 交互模式：安装结果见安装界面，进程退出码恒 0（历史行为）
        }

        /// <summary>
        /// 全部释放逻辑。report=null 时零 UI 开销（静默路径），否则按 0..100 报告真实阶段进度。
        /// </summary>
        internal static int RunExtract(BootstrapOptions options, Action<int, string> report)
        {
            Action<int, string> say = delegate(int pct, string msg) { if (report != null) report(pct, msg); };
            Func<int, int, int, int> span = delegate(int done, int total, int width)
            { return total > 0 ? done * width / total : width; };

            string exe = Assembly.GetExecutingAssembly().Location;
            Log("启动：" + exe + (options.Silent ? " [静默]" : ""));
            say(1, "读取安装包…");

            BsContainer c = BsContainer.Open(exe);
            Log("容器已打开：overlay=" + c.OverlayStart + "，文件大小=" + c.FileSize);

            string work = Path.Combine(Path.GetTempPath(),
                "SetupCraft-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(work);
            Log("工作目录：" + work);

            // RUNTIME：真正的安装程序（SetupCraft.exe + 依赖）
            say(3, "解压安装程序…");
            string runtimeDir = Path.Combine(work, "runtime");
            byte[] runtimePkg = c.Read("RUNTIME", delegate(int pct) { say(4 + pct / 10, "解压安装程序…"); });
            int runtimeFiles = BsContainer.ExtractDirectoryPackage(runtimePkg, runtimeDir,
                delegate(int done, int total) { say(14 + span(done, total, 10), "释放安装程序文件…"); });
            Log("RUNTIME 已释放 " + runtimeFiles + " 个文件");

            // PAYLOAD 不再预解压：安装器直接从本 setup.exe 的 PAYLOAD 区段流式解压到目标目录。
            // 这样几个 GB 的包不会先占满临时盘、也不必等全量解压完才开始安装。
            string payloadDir = Path.Combine(work, "payload");
            say(24, "应用文件将在安装时直接解压到目标目录");
            Log("PAYLOAD 保持容器内流式交货，不做临时副本");

            // 清单/页面/主题/多语言表落盘，供安装程序读取执行
            say(91, "准备安装信息…");
            if (c.Has("MANIFEST")) File.WriteAllText(Path.Combine(work, "MANIFEST.json"), c.ReadText("MANIFEST"), new UTF8Encoding(false));
            if (c.Has("PAGES")) File.WriteAllText(Path.Combine(work, "PAGES.json"), c.ReadText("PAGES"), new UTF8Encoding(false));
            if (c.Has("THEME")) File.WriteAllText(Path.Combine(work, "THEME.json"), c.ReadText("THEME"), new UTF8Encoding(false));
            if (c.Has("I18N")) File.WriteAllText(Path.Combine(work, "I18N.json"), c.ReadText("I18N"), new UTF8Encoding(false));
            // Lua 脚本（可选区段）：释放到 work/SCRIPTS.json 供安装程序的受约束引擎加载执行。
            if (c.Has("SCRIPTS")) File.WriteAllText(Path.Combine(work, "SCRIPTS.json"), c.ReadText("SCRIPTS"), new UTF8Encoding(false));
            System.Text.StringBuilder info = new System.Text.StringBuilder();
            info.Append("payloadDir=" + payloadDir + Environment.NewLine);
            info.Append("packagePath=" + exe + Environment.NewLine);
            // Issue #6/S13：写 PAYLOAD 解压后原始大小，供 launcher 做真实磁盘空间预检
            // （包是 Deflate 压缩的，用包大小 ×2 会严重低估所需空间）。
            info.Append("payloadBytes=" + c.GetOriginalSize("PAYLOAD") + Environment.NewLine);
            info.Append("workDir=" + work + Environment.NewLine);
            info.Append("silent=" + (options.Silent ? "true" : "false") + Environment.NewLine);
            info.Append("dirOverride=" + options.DirOverride + Environment.NewLine);
            info.Append("language=" + options.Language + Environment.NewLine);
            info.Append("logPath=" + options.LogOverride + Environment.NewLine);
            // Issue #34：命令行变量覆盖，逐条写为 setvar:NAME=VALUE（Launcher 在注入工程变量后应用）。
            if (options.VarOverrides != null)
                foreach (string spec in options.VarOverrides)
                    info.Append("setvar:" + spec + Environment.NewLine);
            File.WriteAllText(Path.Combine(work, "bootstrap.info"), info.ToString(), new UTF8Encoding(false));

            string launcher = Path.Combine(runtimeDir, "SetupCraft.exe");
            if (!File.Exists(launcher))
                throw new FileNotFoundException("RUNTIME 区段中缺少 SetupCraft.exe", launcher);

            string argsLine = "--scbootstrap=\"" + work + "\"" +
                (options.Silent ? " /S" : "") +
                (string.IsNullOrEmpty(options.DirOverride) ? "" : " /D=\"" + options.DirOverride + "\"");
            ProcessStartInfo psi = new ProcessStartInfo(launcher, argsLine);
            psi.WorkingDirectory = runtimeDir;
            psi.UseShellExecute = false;
            say(98, "正在启动安装界面…");
            Process launcherProcess = Process.Start(psi);
            // Issue #26：静默模式等待安装界面进程并把退出码透传（0/3010/1602/1618/1603）。
            // 交互模式不等待（历史行为：stub 拉起界面后即可退出）。
            if (options.Silent && launcherProcess != null)
            {
                launcherProcess.WaitForExit();
                int code = launcherProcess.ExitCode;
                Log("静默安装退出码=" + code);
                say(100, "完成（退出码 " + code + "）");
                return code;
            }
            say(100, "完成");
            Log("已拉起安装界面：" + launcher);
            return ExitSuccess;
        }

        private static void Log(string msg)
        {
            try
            {
                File.AppendAllText(_logPath,
                    "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch { }
        }
    }

    /// <summary>Bootstrap 命令行选项（静默/目录/日志/语言/变量覆盖）。C#5 语法，保持本工程自包含。</summary>
    internal sealed class BootstrapOptions
    {
        public bool Silent { get; private set; }
        public string DirOverride { get; private set; }
        public string LogOverride { get; private set; }
        public string Language { get; private set; }
        public System.Collections.Generic.List<string> VarOverrides { get; private set; }

        public BootstrapOptions(bool silent, string dirOverride, string logOverride, string language)
            : this(silent, dirOverride, logOverride, language, null) { }

        public BootstrapOptions(bool silent, string dirOverride, string logOverride, string language,
            System.Collections.Generic.List<string> varOverrides)
        {
            Silent = silent;
            DirOverride = dirOverride ?? string.Empty;
            LogOverride = logOverride ?? string.Empty;
            Language = language ?? string.Empty;
            VarOverrides = varOverrides ?? new System.Collections.Generic.List<string>();
        }
    }
}
