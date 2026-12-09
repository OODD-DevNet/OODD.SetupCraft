using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using SetupCraft.Core.Events;

namespace SetupCraft.Install
{
    /// <summary>
    /// U2：cmd 命令动作执行器——复用现有 IActionEnvironment 进程调用（超时/KillTree/日志）。
    /// </summary>
    public sealed class CmdEventActionExecutor : IEventActionExecutor
    {
        private readonly IActionEnvironment _env;
        public CmdEventActionExecutor() : this(new SystemActionEnvironment()) { }
        public CmdEventActionExecutor(IActionEnvironment env) { _env = env ?? new SystemActionEnvironment(); }
        public string Kind { get { return EventActionKinds.Cmd; } }

        public EventActionResult Execute(EventAction action, EventContext ctx)
        {
            EventActionResult result = new EventActionResult();
            result.ActionId = action == null ? string.Empty : (action.Id ?? string.Empty);
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                string command = Expand(action.Content, ctx);
                string file, args;
                RunExecutor.SplitCommand(command, out file, out args);
                ProcessRunResult r;
                IActionEnvironment2 env2 = _env as IActionEnvironment2;
                if (env2 != null && action.TimeoutMs > 0)
                {
                    ProcessRunOptions o = new ProcessRunOptions();
                    o.File = file; o.Arguments = args; o.WorkingDir = null;
                    o.TimeoutMs = action.TimeoutMs; o.WindowStyle = "hidden";
                    r = env2.RunProcess(o);
                }
                else r = _env.RunProcess(file, args, null);
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                result.Success = r.ExitCode == 0 && !r.TimedOut;
                result.Message = r.TimedOut ? "超时" : ("退出码 " + r.ExitCode);
                result.Log = r.Output ?? string.Empty;
            }
            catch (Exception ex)
            {
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                result.Success = false;
                result.Message = "cmd 异常：" + ex.Message;
            }
            return result;
        }

        internal static string Expand(string text, EventContext ctx)
        {
            if (string.IsNullOrEmpty(text) || ctx == null) return text ?? string.Empty;
            string s = text;
            foreach (KeyValuePair<string, string> kv in ctx.Variables)
                s = s.Replace("${" + kv.Key + "}", kv.Value ?? string.Empty);
            foreach (KeyValuePair<string, string> kv in ctx.Args)
                s = s.Replace("${arg:" + kv.Key + "}", kv.Value ?? string.Empty);
            s = s.Replace("${event}", ctx.Event ?? string.Empty)
                 .Replace("${componentId}", ctx.ComponentId ?? string.Empty)
                 .Replace("${pageId}", ctx.PageId ?? string.Empty);
            return s;
        }
    }

    /// <summary>
    /// U2：PowerShell 动作执行器——net40 无托管 PS 宿主，复用 SelfDeleteHelper 的
    /// -EncodedCommand + UTF-16LE Base64 方案，走 IActionEnvironment 进程调用（零新增包、中文安全）。
    /// Content 支持内联脚本；以 "file:" 前缀则读 UTF-8 文件后执行。
    /// </summary>
    public sealed class PowerShellEventActionExecutor : IEventActionExecutor
    {
        private readonly IActionEnvironment _env;
        public PowerShellEventActionExecutor() : this(new SystemActionEnvironment()) { }
        public PowerShellEventActionExecutor(IActionEnvironment env) { _env = env ?? new SystemActionEnvironment(); }
        public string Kind { get { return EventActionKinds.PowerShell; } }

        public EventActionResult Execute(EventAction action, EventContext ctx)
        {
            EventActionResult result = new EventActionResult();
            result.ActionId = action == null ? string.Empty : (action.Id ?? string.Empty);
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                string content = CmdEventActionExecutor.Expand(action.Content, ctx);
                if (content.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                    content = System.IO.File.ReadAllText(content.Substring(5), Encoding.UTF8);
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(content));
                string file = "powershell.exe";
                string args = "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + encoded;
                ProcessRunResult r;
                IActionEnvironment2 env2 = _env as IActionEnvironment2;
                if (env2 != null && action.TimeoutMs > 0)
                {
                    ProcessRunOptions o = new ProcessRunOptions();
                    o.File = file; o.Arguments = args; o.WorkingDir = null;
                    o.TimeoutMs = action.TimeoutMs; o.WindowStyle = "hidden";
                    r = env2.RunProcess(o);
                }
                else r = _env.RunProcess(file, args, null);
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                result.Success = r.ExitCode == 0 && !r.TimedOut;
                result.Message = r.TimedOut ? "超时" : ("退出码 " + r.ExitCode);
                result.Log = r.Output ?? string.Empty;
            }
            catch (Exception ex)
            {
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                result.Success = false;
                result.Message = "PowerShell 异常：" + ex.Message;
            }
            return result;
        }
    }

    /// <summary>
    /// U2/U3：统一事件动作派发器——按 EventBinding.Actions 顺序执行，支持条件、失败策略、
    /// 失败逆序回滚与结构化日志；任何执行器异常就地捕获，fail-soft 不崩宿主。
    /// </summary>
    public sealed class EventActionDispatcher
    {
        private readonly Dictionary<string, IEventActionExecutor> _executors =
            new Dictionary<string, IEventActionExecutor>(StringComparer.OrdinalIgnoreCase);

        public EventActionDispatcher()
        {
            CmdEventActionExecutor cmd = new CmdEventActionExecutor();
            Register(cmd);
            Register(new PowerShellEventActionExecutor());
        }

        public void Register(IEventActionExecutor executor)
        {
            if (executor == null || string.IsNullOrEmpty(executor.Kind)) return;
            _executors[executor.Kind] = executor;
        }

        /// <summary>派发一个事件的所有动作，返回汇总结果（含每步耗时/日志/回滚状态）。</summary>
        public EventDispatchResult Dispatch(IList<EventAction> actions, EventContext ctx)
        {
            EventDispatchResult summary = new EventDispatchResult();
            summary.Event = ctx == null ? string.Empty : (ctx.Event ?? string.Empty);
            if (actions == null) { summary.Success = true; return summary; }

            List<EventActionResult> succeeded = new List<EventActionResult>();
            bool anyFailed = false;
            foreach (EventAction a in actions)
            {
                if (a == null) continue;
                // 条件求值（简单 when：空/true/变量名=true）——完整 PlanCondition 由宿主在注入前预算，
                // 这里只做最安全的字符串判定，避免 Core→Plan 依赖。
                if (!ShouldRun(a.When, ctx))
                {
                    summary.Log.Add("跳过 " + a.Id + "（条件不满足）");
                    continue;
                }
                IEventActionExecutor exec;
                EventActionResult r = null;
                if (!_executors.TryGetValue(a.Kind, out exec))
                {
                    r = new EventActionResult();
                    r.ActionId = a.Id; r.Success = false; r.Message = "无执行器：" + a.Kind;
                }
                else
                {
                    try { r = exec.Execute(a, ctx); }
                    catch (Exception ex)
                    {
                        r = new EventActionResult();
                        r.ActionId = a.Id; r.Success = false; r.Message = "执行器异常：" + ex.Message;
                    }
                }
                summary.Results.Add(r);
                summary.Log.Add("[" + a.Kind + "] " + a.Id + " " + (r.Success ? "OK" : "FAIL") + " " + r.ElapsedMs + "ms：" + r.Message);
                if (!string.IsNullOrEmpty(r.Log)) summary.Log.Add("  " + r.Log.Replace("\n", "\n  ").TrimEnd());

                if (r.Success) { succeeded.Add(r); continue; }

                anyFailed = true;
                if (a.RollbackOnFailure && succeeded.Count > 0)
                {
                    for (int i = succeeded.Count - 1; i >= 0; i--)
                        RollbackOne(actions, succeeded[i], ctx, summary);
                }
                if (!a.ContinueOnError) break;
            }
            summary.Success = !anyFailed;
            return summary;
        }

        private void RollbackOne(IList<EventAction> all, EventActionResult done, EventContext ctx, EventDispatchResult summary)
        {
            foreach (EventAction a in all)
            {
                if (a == null || !string.Equals(a.Id, done.ActionId, StringComparison.Ordinal) ||
                    string.IsNullOrEmpty(a.Rollback)) continue;
                IEventActionExecutor exec;
                if (!_executors.TryGetValue(a.Kind, out exec)) continue;
                EventAction undo = new EventAction();
                undo.Id = "rollback:" + a.Id;
                undo.Kind = a.Kind;
                undo.Content = a.Rollback;
                try
                {
                    EventActionResult rr = exec.Execute(undo, ctx);
                    done.RolledBack = rr.Success;
                    summary.Log.Add("回滚 " + a.Id + "：" + (rr.Success ? "OK" : "FAIL " + rr.Message));
                }
                catch (Exception ex)
                {
                    summary.Log.Add("回滚 " + a.Id + " 异常：" + ex.Message);
                }
            }
        }

        private static bool ShouldRun(string when, EventContext ctx)
        {
            if (string.IsNullOrWhiteSpace(when)) return true;
            string w = when.Trim();
            if (string.Equals(w, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(w, "false", StringComparison.OrdinalIgnoreCase)) return false;
            if (w.StartsWith("!", StringComparison.Ordinal))
                return !IsTruthy(ctx == null ? null : ctx.Var(w.Substring(1).Trim(), null));
            return IsTruthy(ctx == null ? null : ctx.Var(w, null));
        }

        private static bool IsTruthy(string v)
        {
            if (string.IsNullOrEmpty(v)) return false;
            if (string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(v, "false", StringComparison.OrdinalIgnoreCase)) return false;
            double d;
            if (double.TryParse(v, out d)) return d != 0;
            return false;
        }
    }
}
