using System;
using System.Collections.Generic;
using SetupCraft.Core.Events;
using SetupCraft.Core.Install;
using SetupCraft.Install;
using SetupCraft.Scripting;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// U1~U3 回归锁：生命周期契约、统一执行器（cmd/lua/powershell 注入）、顺序/条件/回滚/日志。
    /// </summary>
    public class EventSystemTests
    {
        private sealed class RecordingEnv : IActionEnvironment2
        {
            public readonly List<string> Calls = new List<string>();
            public int NextExit = 0;
            public ProcessRunResult RunProcess(string file, string args, string workingDir)
            {
                Calls.Add(file + " " + args);
                return new ProcessRunResult(NextExit, "fake");
            }
            public ProcessRunResult RunProcess(ProcessRunOptions o)
            {
                Calls.Add(o.File + " " + o.Arguments);
                ProcessRunResult r = new ProcessRunResult(NextExit, "fake");
                r.TimedOut = o.TimeoutMs > 0 && NextExit == 99;
                return r;
            }
            public void SetRegistryValue(string path, string name, string value) { Calls.Add("reg-set " + path + "\\" + name); }
            public void DeleteRegistryValue(string path, string name, bool throwOnMissing) { Calls.Add("reg-del " + path + "\\" + name); }
            public void DeleteRegistryKey(string path) { Calls.Add("reg-delkey " + path); }
        }

        private static EventContext Ctx(string evt)
        {
            EventContext c = new EventContext();
            c.Event = evt;
            c.ComponentId = "btn-1";
            c.PageId = "welcome";
            c.Variables["flag"] = "true";
            return c;
        }

        // U1：生命周期枚举完整 + 规范顺序 + 大小写不敏感校验。
        [Fact]
        public void ComponentLifecycle_Contract()
        {
            Assert.Equal(6, ComponentLifecycle.ComponentOrder.Length);
            Assert.Equal("created", ComponentLifecycle.ComponentOrder[0]);
            Assert.Equal("destroyed", ComponentLifecycle.ComponentOrder[5]);
            Assert.True(ComponentLifecycle.IsValid("SHOWN"));
            Assert.False(ComponentLifecycle.IsValid("bogus"));
            Assert.Equal(3, EventActionKinds.All.Length);
        }

        // U1：EventContext 参数载体——只读快照 + Arg/Var 缺省。
        [Fact]
        public void EventContext_CarriesParams()
        {
            EventContext c = Ctx("interacted");
            c.Args["text"] = "OK";
            Assert.Equal("OK", c.Arg("text", ""));
            Assert.Equal("(none)", c.Arg("missing", "(none)"));
            Assert.Equal("true", c.Var("flag", "false"));
            Assert.False(string.IsNullOrEmpty(c.TimestampUtc));
        }

        // U2：Lua 一等动作——脚本 SetVar 立即回写 EventContext（根治卸载期无消费者）。
        [Fact]
        public void LuaActionExecutor_WritesVarsAndLogs()
        {
            LuaActionExecutor exec = new LuaActionExecutor();
            EventContext c = Ctx("created");
            EventAction a = new EventAction();
            a.Id = "lua-set"; a.Kind = EventActionKinds.Lua;
            a.Content = "SetVar('fromLua','42'); Log('lua-hit')";
            EventActionResult r = exec.Execute(a, c);
            Assert.True(r.Success);
            Assert.Equal("42", c.Var("fromLua", ""));
            Assert.Contains("lua-hit", r.Log);
        }

        // U2：cmd 动作走进程执行器 + 变量展开。
        [Fact]
        public void CmdActionExecutor_InvokesProcess_WithExpansion()
        {
            RecordingEnv env = new RecordingEnv();
            EventActionDispatcher d = new EventActionDispatcher();
            d.Register(new CmdEventActionExecutor(env));
            EventContext c = Ctx("loaded");
            c.Variables["name"] = "World";
            EventAction a = new EventAction();
            a.Id = "cmd1"; a.Kind = EventActionKinds.Cmd; a.Content = "echo ${name}";
            EventDispatchResult r = d.Dispatch(new[] { a }, c);
            Assert.True(r.Success);
            Assert.Equal(1, env.Calls.Count);
            Assert.Contains("echo World", env.Calls[0]);
        }

        // U2：PowerShell 动作——走 powershell.exe -EncodedCommand（不真跑，验调用与参数形状）。
        [Fact]
        public void PowerShellActionExecutor_UsesEncodedCommand()
        {
            RecordingEnv env = new RecordingEnv();
            PowerShellEventActionExecutor ps = new PowerShellEventActionExecutor(env);
            EventAction a = new EventAction();
            a.Id = "ps1"; a.Kind = EventActionKinds.PowerShell; a.Content = "Write-Output '中文测试'";
            EventActionResult r = ps.Execute(a, Ctx("shown"));
            Assert.True(r.Success);
            Assert.Equal(1, env.Calls.Count);
            Assert.StartsWith("powershell.exe -NoProfile -ExecutionPolicy Bypass -EncodedCommand ", env.Calls[0]);
        }

        // U3：顺序执行 + ContinueOnError=false 中止 + 结构化日志。
        [Fact]
        public void Dispatcher_OrderAndAbort()
        {
            EventActionDispatcher d = new EventActionDispatcher();
            EventContext c = Ctx("interacted");
            EventAction a1 = new EventAction { Id = "ok", Kind = EventActionKinds.Cmd, Content = "echo 1" };
            EventAction a2 = new EventAction { Id = "bad-kind", Kind = "unknown", Content = "x", ContinueOnError = false };
            EventAction a3 = new EventAction { Id = "never", Kind = EventActionKinds.Cmd, Content = "echo 3" };
            EventDispatchResult r = d.Dispatch(new[] { a1, a2, a3 }, c);
            Assert.False(r.Success);
            Assert.Equal(2, r.Results.Count); // 第三个未执行
            Assert.Contains("无执行器", r.Log[1]);
        }

        // U3：失败回滚逆序（用 recording env 记录 rollback 命令）。
        [Fact]
        public void Dispatcher_RollbackOnFailure_InReverseOrder()
        {
            RecordingEnv env = new RecordingEnv();
            EventActionDispatcher d = new EventActionDispatcher();
            d.Register(new CmdEventActionExecutor(env));
            EventContext c = Ctx("created");
            EventAction a1 = new EventAction { Id = "s1", Kind = EventActionKinds.Cmd, Content = "do1", Rollback = "undo1" };
            EventAction a2 = new EventAction { Id = "s2", Kind = EventActionKinds.Cmd, Content = "do2", Rollback = "undo2" };
            EventAction a3 = new EventAction { Id = "fail", Kind = "unknown", Content = "x", ContinueOnError = false, RollbackOnFailure = true };
            d.Dispatch(new[] { a1, a2, a3 }, c);
            Assert.Contains("undo2", env.Calls[env.Calls.Count - 2]);
            Assert.Contains("undo1", env.Calls[env.Calls.Count - 1]);
        }

        // U3：when 条件过滤 + fail-soft（执行器抛异常不冒泡）。
        [Fact]
        public void Dispatcher_WhenAndFailSoft()
        {
            EventActionDispatcher d = new EventActionDispatcher();
            d.Register(new ThrowingExecutor());
            EventContext c = Ctx("shown");
            EventAction skip = new EventAction { Id = "skip", Kind = "boom", When = "flag=false" };
            EventAction run = new EventAction { Id = "run", Kind = "boom" };
            EventDispatchResult r = d.Dispatch(new[] { skip, run }, c);
            Assert.False(r.Success);
            Assert.Single(r.Results);
            Assert.Contains("跳过", r.Log[0]);
        }

        private sealed class ThrowingExecutor : IEventActionExecutor
        {
            public string Kind { get { return "boom"; } }
            public EventActionResult Execute(EventAction action, EventContext ctx)
            {
                throw new InvalidOperationException("boom");
            }
        }
    }
}
