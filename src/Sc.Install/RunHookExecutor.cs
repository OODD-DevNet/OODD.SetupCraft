using System;
using SetupCraft.Core.Install;
using SetupCraft.Core.Plan;

namespace SetupCraft.Install
{
    /// <summary>
    /// 工程钩子的真实执行器（IHookExecutor 的 Sc.Install 实现）。
    /// 把 PlanHook.Command 当作命令行跑（与 Run 动作同口径：SplitCommand + IActionEnvironment），
    /// 失败返回 HookResult(false, 原因)，由 TransactionRunner 按 ContinueOnError 决定继续/中止。
    /// 注入 IActionEnvironment 便于测试（Fake 不真跑进程）。
    /// </summary>
    public sealed class RunHookExecutor : IHookExecutor
    {
        private readonly IActionEnvironment _env;
        public RunHookExecutor() : this(new SystemActionEnvironment()) { }
        public RunHookExecutor(IActionEnvironment env) { _env = env; }

        public HookResult Execute(PlanHook hook, InstallContext ctx)
        {
            if (hook == null) return new HookResult(false, "钩子为空");
            if (string.IsNullOrEmpty(hook.Command)) return new HookResult(false, "钩子命令为空：" + hook.Id);
            string file, args;
            RunExecutor.SplitCommand(hook.Command, out file, out args);
            string workingDir = ctx == null ? null : ctx.Get("HookWorkingDir", null);
            try
            {
                ProcessRunResult r;
                // 超时仅当用户显式配置（TimeoutMs>0）且环境支持 IActionEnvironment2 时生效；
                // 默认 0=不限，兼容需要数分钟的长命令（VC++ 依赖安装等），零行为变化。
                IActionEnvironment2 env2 = _env as IActionEnvironment2;
                if (env2 != null && hook.TimeoutMs > 0)
                {
                    ProcessRunOptions o = new ProcessRunOptions();
                    o.File = file; o.Arguments = args; o.WorkingDir = workingDir;
                    o.TimeoutMs = hook.TimeoutMs; o.WindowStyle = "hidden";
                    r = env2.RunProcess(o);
                    if (r.TimedOut)
                        return new HookResult(false, "钩子超时（" + hook.TimeoutMs + "ms）已终止命令");
                }
                else
                {
                    r = _env.RunProcess(file, args, workingDir);
                }
                if (r.ExitCode != 0)
                    return new HookResult(false, "退出码 " + r.ExitCode + "：" + (r.Output ?? string.Empty).Trim());
                return new HookResult(true, hook.Command);
            }
            catch (Exception ex) { return new HookResult(false, "异常：" + ex.Message); }
        }
    }
}
