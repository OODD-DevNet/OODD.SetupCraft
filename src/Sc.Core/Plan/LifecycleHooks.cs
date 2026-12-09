using System;
using System.Collections.Generic;
using SetupCraft.Core.Install;

namespace SetupCraft.Core.Plan
{
    /// <summary>
    /// 安装生命周期钩子时机（对标主流打包工具的 Before/After 脚本）。
    /// 钩子由工程在 MANIFEST 里声明，编译时展开变量/裁剪条件，运行时在固定时机执行。
    /// 注意：钩子执行的是"命令"（经 IHookExecutor），不访问页面/UI，遵守"显示≠安装"。
    /// </summary>
    public static class HookPoints
    {
        public const string BeforeInstall = "beforeInstall";
        public const string AfterInstall = "afterInstall";
        public const string BeforeStep = "beforeStep";
        public const string AfterStep = "afterStep";
        public const string OnFailure = "onFailure";
        public const string BeforeRollback = "beforeRollback";
        public const string AfterRollback = "afterRollback";
        public const string BeforeUninstall = "beforeUninstall";
        public const string AfterUninstall = "afterUninstall";

        public static string[] All()
        {
            return new string[]
            {
                BeforeInstall, AfterInstall, BeforeStep, AfterStep,
                OnFailure, BeforeRollback, AfterRollback,
                BeforeUninstall, AfterUninstall
            };
        }

        public static bool IsValid(string point)
        {
            if (string.IsNullOrEmpty(point)) return false;
            foreach (string p in All()) if (string.Equals(p, point, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    /// <summary>钩子声明（编译前，ManifestInput 持有）。</summary>
    public sealed class HookDef
    {
        public string Id { get; set; }
        public string Point { get; set; }
        /// <summary>要执行的命令行（支持 {Var} 占位符）。</summary>
        public string Command { get; set; }
        /// <summary>执行条件表达式（PlanCondition），空=always。</summary>
        public string When { get; set; }
        /// <summary>失败是否继续安装；false=钩子失败即视为安装失败/触发回滚。</summary>
        public bool ContinueOnError { get; set; }
        /// <summary>仅对 beforeStep/afterStep 生效：限定作用到某个动作 Id，空=所有步骤。</summary>
        public string ActionFilter { get; set; }
        /// <summary>钩子命令超时（毫秒）。0=不限（默认，兼容需要数分钟的长命令，如 VC++ 依赖安装）；>0 超时后终止命令并判钩子失败。</summary>
        public int TimeoutMs { get; set; }

        public HookDef()
        {
            Id = string.Empty;
            Point = string.Empty;
            Command = string.Empty;
            When = string.Empty;
            ContinueOnError = false;
            ActionFilter = string.Empty;
            TimeoutMs = 0;
        }
    }

    /// <summary>已编译钩子（InstallPlan 持有，参数已展开、条件已裁剪）。</summary>
    public sealed class PlanHook
    {
        public string Id { get; set; }
        public string Point { get; set; }
        public string Command { get; set; }
        public bool ContinueOnError { get; set; }
        public string ActionFilter { get; set; }
        /// <summary>钩子命令超时（毫秒），0=不限。由 RunHookExecutor 走 IActionEnvironment2 带超时路径。</summary>
        public int TimeoutMs { get; set; }

        public PlanHook()
        {
            Id = string.Empty;
            Point = string.Empty;
            Command = string.Empty;
            ActionFilter = string.Empty;
            TimeoutMs = 0;
        }
    }

    /// <summary>
    /// 钩子执行器抽象（Core 定义，Sc.Install/宿主实现）。
    /// Core 不直接跑进程——保持"内核零外部依赖、可单测"；真实执行由 RunHookExecutor 注入。
    /// </summary>
    public interface IHookExecutor
    {
        HookResult Execute(PlanHook hook, InstallContext ctx);
    }

    public sealed class HookResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public HookResult(bool success, string message) { Success = success; Message = message ?? string.Empty; }
    }
}
