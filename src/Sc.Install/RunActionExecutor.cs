using System;
using SetupCraft.Core.Install;
using SetupCraft.Core.Plan;

namespace SetupCraft.Install
{
    /// <summary>
    /// Run 执行器（修复"有 ActionIds.Run 但未注册任何执行器，一旦进 Plan 必触发缺少执行器回滚"的缺口）。
    /// 执行 command 指定的外部程序；可选 workingDir。
    /// 回滚：PlanCompiler 对 Run 按 compensatingAction 生成逆动作，逆动作的 command 取 compensation 参数，
    /// 因此同一个 RunExecutor 执行补偿命令即可完成撤销（约定：补偿命令由工程作者提供）。
    /// </summary>
    public sealed class RunExecutor : IActionExecutor
    {
        private readonly IActionEnvironment _env;
        public RunExecutor() : this(new SystemActionEnvironment()) { }
        public RunExecutor(IActionEnvironment env) { _env = env; }

        public string ActionId { get { return ActionIds.Run; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            string command = action.Arg("command", null);
            if (string.IsNullOrEmpty(command))
                return ActionResult.Fail("Run 缺少 command 参数");
            string file, arguments;
            SplitCommand(command, out file, out arguments);
            // Issue #22：run 语义参数化。
            string successCodes = action.Arg("successCodes", RunExitCodePolicy.DefaultSuccessCodes);
            int timeoutMs;
            int.TryParse(action.Arg("timeoutMs", "0"), out timeoutMs);
            string windowStyle = action.Arg("windowStyle", "hidden");
            int retry, retryIntervalMs;
            int.TryParse(action.Arg("retry", "0"), out retry);
            int.TryParse(action.Arg("retryIntervalMs", "0"), out retryIntervalMs);
            if (retry < 0) retry = 0;
            string captureVar = action.Arg("captureVar", string.Empty);
            int attempt = 0;
            try
            {
                ProcessRunResult r = null;
                while (true)
                {
                    r = RunOnce(file, arguments, action.Arg("workingDir", null), timeoutMs, windowStyle);
                    attempt++;
                    if (RunExitCodePolicy.IsSuccess(r.ExitCode, successCodes)) break;
                    if (attempt > retry) break; // 已达重试上限，保留最后一次结果
                    if (retryIntervalMs > 0) System.Threading.Thread.Sleep(retryIntervalMs);
                }
                if (!string.IsNullOrEmpty(captureVar) && ctx != null) ctx.Set(captureVar, r.Output ?? string.Empty);
                if (!RunExitCodePolicy.IsSuccess(r.ExitCode, successCodes))
                {
                    string why = r.TimedOut ? "超时" : "退出码 " + r.ExitCode;
                    return ActionResult.Fail("命令执行失败(" + why + "，已尝试 " + attempt + " 次)：" + (r.Output ?? string.Empty).Trim());
                }
                // Issue #26：run 动作以 3010 成功时打标，供安装器退出码映射为"需重启"。
                // 超时终止产生的哨兵码不会被误判（上面的成功判定已排除）。
                if (r.ExitCode == 3010 && ctx != null) MarkRestart(ctx, action, "exit3010");
                // v1.3.4：依赖声明 RequiresRestart 时，即便返回 0 也强制标记重启
                // （如 .NET Runtime / VC++ Redist 安装器返回 0 但要求重启才能生效）。
                if (ctx != null && string.Equals(action.Arg("forceRestartOnSuccess", "false"), "true", StringComparison.OrdinalIgnoreCase))
                    MarkRestart(ctx, action, "prerequisite");
                string suffix = attempt > 1 ? "（第 " + attempt + " 次尝试成功）" : string.Empty;
                return ActionResult.Ok("已执行：" + command + suffix);
            }
            catch (Exception ex) { return ActionResult.Fail("命令执行异常：" + ex.Message); }
        }

        /// <summary>
        /// v1.3.4 多依赖重启协调：每个要求重启的动作独立计数并登记来源动作 Id，
        /// 解决旧实现只写单一 bool、多个依赖顺序安装时"几个要求重启"不可知的问题。
        /// __restartRequired 继续写入以兼容旧消费方（零回归）。
        /// </summary>
        private static void MarkRestart(InstallContext ctx, PlanAction action, string reason)
        {
            if (ctx == null) return;
            int count;
            int.TryParse(ctx.Get("__restartCount", "0"), out count);
            ctx.Set("__restartCount", (count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            string id = action != null ? action.Id : string.Empty;
            if (string.IsNullOrEmpty(id)) id = reason;
            string current = ctx.Get("__restartReasons", null);
            ctx.Set("__restartReasons", string.IsNullOrEmpty(current) ? id : current + ";" + id);
            ctx.Set("__restartRequired", "true");
        }

        private ProcessRunResult RunOnce(string file, string arguments, string workingDir, int timeoutMs, string windowStyle)
        {
            IActionEnvironment2 env2 = _env as IActionEnvironment2;
            if (env2 == null || (timeoutMs <= 0 && string.IsNullOrEmpty(windowStyle)))
                return _env.RunProcess(file, arguments, workingDir);
            ProcessRunOptions o = new ProcessRunOptions();
            o.File = file; o.Arguments = arguments; o.WorkingDir = workingDir;
            o.TimeoutMs = timeoutMs; o.WindowStyle = string.IsNullOrEmpty(windowStyle) ? "hidden" : windowStyle;
            return env2.RunProcess(o);
        }

        /// <summary>把命令行拆成"程序 + 参数"（支持引号包裹带空格的程序路径）。</summary>
        public static void SplitCommand(string command, out string file, out string arguments)
        {
            file = string.Empty;
            arguments = string.Empty;
            if (string.IsNullOrEmpty(command)) return;
            string s = command.Trim();
            if (s.StartsWith("\"", StringComparison.Ordinal))
            {
                int close = s.IndexOf('"', 1);
                if (close > 1)
                {
                    file = s.Substring(1, close - 1);
                    arguments = s.Substring(close + 1).Trim();
                    return;
                }
            }
            int sp = s.IndexOf(' ');
            if (sp < 0) { file = s; return; }
            file = s.Substring(0, sp);
            arguments = s.Substring(sp + 1).Trim();
        }
    }
}
