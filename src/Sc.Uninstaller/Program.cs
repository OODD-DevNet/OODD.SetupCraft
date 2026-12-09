using System;
using System.IO;
using System.Text;
using System.Windows.Forms;
using SetupCraft.Core.Install;
using SetupCraft.Install;

namespace SetupCraft.Uninstaller
{
    /// <summary>
    /// uninstall.exe 程序壳：读取安装目录的 setupcraft-uninstall.json，
    /// 用与安装相同的执行器逆序撤销所有动作，写卸载日志，删除清单。
    /// 核心逻辑在 Sc.Install.UninstallRunner（可测试），本壳只做 IO 与提示。
    /// v2.1：非静默路径优先走图形卸载向导（与安装向导共用 ScBuilder）；
    ///      显式 /S 或向导开关关闭时回退旧 MessageBox 流程（企业脚本零回归）。
    /// </summary>
    internal static class Program
    {
        private const string ManifestName = "setupcraft-uninstall.json";
        private const string LogName = "setupcraft-uninstall.log";

        [STAThread]
        public static int Main(string[] args)
        {
            // v1.1（真机验证）：/S = 静默卸载（不弹任何 MessageBox），供脚本化/企业分发调用。
            bool silent = ContainsSilent(args);
            string dir = ResolveDir(args);
            string manifestPath = Path.Combine(dir, ManifestName);
            string logPath = Path.Combine(dir, LogName);
            StringBuilder log = new StringBuilder();
            log.AppendLine("卸载开始 " + DateTime.Now.ToString("s"));

            try
            {
                if (!File.Exists(manifestPath))
                {
                    log.AppendLine(FailureLine("未找到卸载清单：" + manifestPath, InstallErrorCodes.UninstallManifestEmpty));
                    Flush(logPath, log);
                    if (!silent) MessageBox.Show("未找到卸载清单，无法卸载。", "卸载", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 1603;
                }

                UninstallManifest manifest = UninstallManifest.FromJson(File.ReadAllText(manifestPath, Encoding.UTF8));

                // v2.1：默认写死的卸载导引页（可由 Studio 关闭/自定义）。显式 /S 永不弹窗。
                if (!silent && manifest.EnableWizard)
                    return RunWizard(manifest, dir, manifestPath, logPath, log);

                return RunClassic(manifest, dir, manifestPath, logPath, log, silent);
            }
            catch (Exception ex)
            {
                log.AppendLine("卸载异常：" + ex);
                Flush(logPath, log);
                if (!silent) MessageBox.Show("卸载异常：" + ex.Message, "卸载", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1603;
            }
        }

        /// <summary>图形卸载向导路径：窗口自己负责执行/进度/结果，这里只做成功后的状态清理。</summary>
        private static int RunWizard(UninstallManifest manifest, string dir, string manifestPath,
                                     string logPath, StringBuilder log)
        {
            try
            {
                System.Windows.Application app = System.Windows.Application.Current ?? new System.Windows.Application();
                UninstallWizardWindow win = new UninstallWizardWindow(manifest, logPath);
                app.Run(win);
                int code = win.Result;
                log.AppendLine("卸载向导退出码：" + code);
                Flush(logPath, log);
                if (code == 0) CleanupAfterSuccess(dir, manifestPath);
                return code;
            }
            catch (Exception ex)
            {
                // 向导打不开（如远程会话无 WPF）时安全回退旧 MessageBox 路径，不让卸载彻底失效。
                log.AppendLine("卸载向导启动失败，回退经典确认框：" + ex);
                return RunClassic(manifest, dir, manifestPath, logPath, log, false);
            }
        }

        /// <summary>旧路径：一个 Yes/No 确认 + 同步执行 + 完成 MessageBox（/S 静默完全跳过提示）。</summary>
        private static int RunClassic(UninstallManifest manifest, string dir, string manifestPath,
                                      string logPath, StringBuilder log, bool silent)
        {
            // 卸载前确认（防误点）：非静默路径弹 Yes/No，默认按钮=否（误点回车/空格不会卸载）。
            if (!silent)
            {
                string title = "卸载 " + (string.IsNullOrEmpty(manifest.AppName) ? "程序" : manifest.AppName);
                string text = "确定要卸载 " + (string.IsNullOrEmpty(manifest.AppName) ? "此程序" : manifest.AppName + " " + manifest.AppVersion)
                    + " 吗？" + Environment.NewLine + Environment.NewLine + "取消不会删除任何文件。";
                DialogResult answer = MessageBox.Show(text, title, MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes)
                {
                    log.AppendLine("用户取消卸载，未删除任何文件。");
                    Flush(logPath, log);
                    return ExitCodes.UserCancelled; // 1602 = 用户取消（与安装器取消退出码一致）
                }
            }

            TransactionRunner runner = new TransactionRunner();
            ExecutorRegistry.RegisterAll(runner);
            // L3：加载安装目录持久化的 SCRIPTS.json，在撤销前/后触发 on_before_uninstall / on_after_uninstall。
            // 与安装侧一致 fail-soft：桥初始化失败或脚本跑飞都只记日志，不阻断卸载。
            InstallContext uninstallCtx = new InstallContext();
            UninstallLua lua = UninstallLua.Load(dir, uninstallCtx, delegate(string m) { log.AppendLine(m); });
            UninstallOutcome outcome = new UninstallRunner(runner).Run(manifest, uninstallCtx,
                lua == null ? (Action<string>)null : lua.Fire,
                lua == null ? (Action<string>)null : lua.Fire);
            foreach (string line in outcome.Log) log.AppendLine(line);
            log.AppendLine("卸载结果：" + (outcome.Success ? "成功" : "存在失败") + "（" + outcome.StepCount + " 步）");
            if (!outcome.Success && !string.IsNullOrEmpty(outcome.Error))
                log.AppendLine(FailureLine(outcome.Error, outcome.ErrorCode));
            Flush(logPath, log);

            if (outcome.Success)
            {
                CleanupAfterSuccess(dir, manifestPath);
                if (!silent)
                    MessageBox.Show("已卸载 " + manifest.AppName + " " + manifest.AppVersion + "。", "卸载完成",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            if (!silent) MessageBox.Show("卸载部分失败，请查看日志：" + logPath, "卸载", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1603;
        }

        /// <summary>成功后的清单/组件状态清理 + 延迟自删（两路径共用）。</summary>
        private static void CleanupAfterSuccess(string dir, string manifestPath)
        {
            try { File.Delete(manifestPath); } catch { }
            // v2.0：清理组件级增量状态文件，避免卸载后残留导致重装误判为"已装组件"。
            try { File.Delete(Path.Combine(dir, ComponentState.FileName)); } catch { }
            // Issue #31：运行中的 uninstall.exe 无法删自身 → 延迟到 temp .cmd，
            // 待本进程退出后删除自身（安装目录非空时 rmdir 失败无害，用户数据保留）。
            // v1.1：随包打入的运行时依赖 DLL 一并删除，避免卸载后残留。
            string[] depDlls = new string[]
            {
                Path.Combine(dir, "Sc.Core.dll"),
                Path.Combine(dir, "Sc.Install.dll"),
                Path.Combine(dir, "Sc.Pack.dll"),
                Path.Combine(dir, "Sc.UI.Wpf.dll"),
                Path.Combine(dir, "Sc.UI.Abstractions.dll"),
                // L3：卸载期 Lua 桥新增的依赖，避免卸载后残留。
                Path.Combine(dir, "Sc.Scripting.dll"),
                Path.Combine(dir, "MoonSharp.Interpreter.dll"),
                // L3：安装时持久化的脚本副本（脚本自身含业务逻辑，卸载成功后必须清掉）。
                Path.Combine(dir, InstallSession.ScriptsFileName)
            };
            SelfDeleteHelper.Schedule(Application.ExecutablePath, dir, depDlls);
        }

        /// <summary>/S 或 -s = 静默卸载（大小写不敏感）。</summary>
        private static bool ContainsSilent(string[] args)
        {
            if (args == null) return false;
            foreach (string a in args)
                if (string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a, "-s", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>取第一个非开关参数作安装目录；无则 exe 所在目录。</summary>
        private static string ResolveDir(string[] args)
        {
            if (args != null)
                foreach (string a in args)
                    if (!string.IsNullOrEmpty(a) && a != "/S" && a != "-s" &&
                        !a.StartsWith("/", StringComparison.Ordinal) && !a.StartsWith("-", StringComparison.Ordinal))
                        return a;
            return AppDomain.CurrentDomain.BaseDirectory;
        }

        /// <summary>
        /// 结构化失败行（v1.1.5 可观测性）：用统一 [时间][级别][步骤Id][错误码] 格式，
        /// 错误码取自 InstallErrorCodes 细分码，文档「错误码对照表」可检索。
        /// </summary>
        private static string FailureLine(string message, int errorCode)
        {
            string ts = DateTime.Now.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            return InstallLogFormat.Line(ts, InstallLogFormat.Error, "uninstall", errorCode,
                message + "[" + InstallErrorCodes.Describe(errorCode) + "]");
        }

        private static void Flush(string path, StringBuilder log)
        {
            try { File.AppendAllText(path, log.ToString(), new UTF8Encoding(false)); }
            catch { }
        }
    }
}
