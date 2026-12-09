using System;
using System.Collections.Generic;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;

namespace SetupCraft.Core.Plan
{
    /// <summary>
    /// 页面进入/离开钩子时机（对标安装生命周期钩子，但独立于 InstallPlan）。
    /// 页面导航发生在 StartInstall 之前，此时没有 InstallPlan，故页面钩子单独成体系。
    /// 命令经 IHookExecutor 执行（复用安装钩子的真实执行器），遵守"显示≠安装"：
    /// 钩子只跑命令/脚本，真正的安装动作仍由 MANIFEST 决定。
    /// </summary>
    public static class PageHookPoints
    {
        public const string BeforeEnter = "beforeEnter";
        public const string AfterEnter = "afterEnter";
        public const string BeforeLeave = "beforeLeave";
        public const string AfterLeave = "afterLeave";

        public static string[] All()
        {
            return new string[] { BeforeEnter, AfterEnter, BeforeLeave, AfterLeave };
        }

        public static bool IsValid(string point)
        {
            if (string.IsNullOrEmpty(point)) return false;
            foreach (string p in All())
                if (string.Equals(p, point, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    /// <summary>页面钩子声明（编译前，挂到 PageModel.Hooks）。</summary>
    public sealed class PageHook
    {
        public string Id { get; set; }
        public string Point { get; set; }
        /// <summary>要执行的命令行（支持 {Var} 占位符）。</summary>
        public string Command { get; set; }
        /// <summary>
        /// 动作类型：cmd=命令行（默认，零回归）；lua=执行 Lua 源码。
        /// 与 EventActionKinds 同口径，这里只需 cmd/lua 两类。
        /// </summary>
        public string Kind { get; set; }
        /// <summary>
        /// 引用的工程脚本名（ScriptEntry.Name）。Studio 里可引用「Lua 脚本」页写好的脚本而非内联命令，
        /// 工程 JSON 保留本字段，出包时按名字展开 Source 到 Command；空=内联 Command。
        /// </summary>
        public string ScriptRef { get; set; }
        /// <summary>执行条件（PlanCondition），空=always。</summary>
        public string When { get; set; }
        /// <summary>失败是否继续导航；false=Before 钩子失败即阻止进入/离开。</summary>
        public bool ContinueOnError { get; set; }

        public PageHook()
        {
            Id = string.Empty;
            Point = string.Empty;
            Command = string.Empty;
            Kind = "cmd";
            ScriptRef = string.Empty;
            When = string.Empty;
            ContinueOnError = false;
        }
    }

    /// <summary>一次钩子触发的结果：是否允许继续导航 + 可观察日志 + 已触发清单（测试用）。</summary>
    public sealed class PageHookFireResult
    {
        public bool CanContinue { get; set; }
        public List<string> Log { get; set; }
        public List<string> Fired { get; set; }

        public PageHookFireResult()
        {
            CanContinue = true;
            Log = new List<string>();
            Fired = new List<string>();
        }
    }

    /// <summary>
    /// 页面钩子引擎（纯数据、零 UI 依赖、可单测）。
    /// 由 SetupRuntime 在导航各处调用；IHookExecutor 可注入（无执行器时钩子跳过，Core 零外部依赖）。
    /// </summary>
    public sealed class PageHookEngine
    {
        private readonly IHookExecutor _executor;
        /// <summary>U15：Lua 钩子执行器（宿主注入）。null 时 lua 钩子只记日志跳过，零回归。</summary>
        private readonly Func<PlanHook, InstallContext, HookResult> _luaExecutor;

        public PageHookEngine(IHookExecutor executor) : this(executor, null) { }

        public PageHookEngine(IHookExecutor executor, Func<PlanHook, InstallContext, HookResult> luaExecutor)
        {
            _executor = executor;
            _luaExecutor = luaExecutor;
        }

        /// <summary>离开一段：beforeLeave（失败阻止）+ afterLeave（失败只记日志）。</summary>
        public PageHookFireResult Leaving(PageModel page, InstallContext ctx)
        {
            PageHookFireResult r = Fire(page, PageHookPoints.BeforeLeave, ctx);
            Merge(Fire(page, PageHookPoints.AfterLeave, ctx), r, false);
            return r;
        }

        /// <summary>进入一段：beforeEnter（失败阻止）+ afterEnter（失败只记日志）。</summary>
        public PageHookFireResult Entering(PageModel page, InstallContext ctx)
        {
            PageHookFireResult r = Fire(page, PageHookPoints.BeforeEnter, ctx);
            Merge(Fire(page, PageHookPoints.AfterEnter, ctx), r, false);
            return r;
        }

        private static void Merge(PageHookFireResult from, PageHookFireResult into, bool propagateBlock)
        {
            foreach (string s in from.Log) into.Log.Add(s);
            foreach (string s in from.Fired) into.Fired.Add(s);
            if (propagateBlock && !from.CanContinue) into.CanContinue = false;
        }

        /// <summary>触发某页面在某时机的全部钩子。Before 钩子失败且不可忽略 => CanContinue=false。</summary>
        public PageHookFireResult Fire(PageModel page, string point, InstallContext ctx)
        {
            PageHookFireResult r = new PageHookFireResult();
            if (page == null || page.Hooks == null || ctx == null) return r;

            foreach (PageHook h in page.Hooks)
            {
                if (!string.Equals(h.Point, point, StringComparison.OrdinalIgnoreCase)) continue;
                if (!PageHookPoints.IsValid(h.Point))
                {
                    r.Log.Add("页面钩子 " + h.Id + " 时机无效：" + h.Point);
                    continue;
                }
                if (!PlanCondition.Evaluate(h.When, ctx)) continue;

                r.Fired.Add(point + ":" + h.Id);
                bool isLuaHook = string.Equals(h.Kind, "lua", StringComparison.OrdinalIgnoreCase);
                if (!isLuaHook && _executor == null)
                {
                    r.Log.Add("页面钩子 " + h.Id + " [" + point + "] 跳过（无执行器）");
                    continue;
                }

                bool resolved;
                string command = ctx.Expand(h.Command, out resolved);
                if (!resolved) r.Log.Add("页面钩子 " + h.Id + " 含未解析占位符：" + h.Command);

                PlanHook ph = new PlanHook();
                ph.Id = h.Id;
                ph.Point = point;
                ph.Command = command;
                ph.ContinueOnError = h.ContinueOnError;

                bool isLua = string.Equals(h.Kind, "lua", StringComparison.OrdinalIgnoreCase);
                HookResult hr;
                try
                {
                    if (isLua)
                        hr = _luaExecutor == null
                            ? new HookResult(true, "Lua 钩子跳过（宿主无 Lua 执行器）")
                            : _luaExecutor(ph, ctx);
                    else
                        hr = _executor == null
                            ? new HookResult(false, "无命令执行器")
                            : _executor.Execute(ph, ctx);
                }
                catch (Exception ex) { hr = new HookResult(false, "异常：" + ex.Message); }

                if (hr.Success)
                    r.Log.Add("页面钩子 " + h.Id + " [" + point + "] " + hr.Message);
                else
                {
                    r.Log.Add("页面钩子 " + h.Id + " [" + point + "] 失败：" + hr.Message);
                    if (!h.ContinueOnError) r.CanContinue = false;
                }
            }
            return r;
        }
    }
}
