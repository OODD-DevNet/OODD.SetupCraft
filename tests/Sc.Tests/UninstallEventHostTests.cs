using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SetupCraft.Core.Context;
using SetupCraft.Core.Events;
using SetupCraft.Core.Model;
using SetupCraft.UI.Wpf.Builder;
using SetupCraft.Uninstaller;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// U11 回归锁：卸载向导的事件宿主真实分派组件/页面事件、回写变量并操作当前页控件。
    /// </summary>
    public class UninstallEventHostTests
    {
        private static EventBinding Lua(string evt, string script)
        {
            EventBinding b = new EventBinding();
            b.Event = evt;
            b.Actions.Add(new EventAction { Id = "a", Kind = EventActionKinds.Lua, Content = script });
            return b;
        }

        private static string Var(ScPageContext ctx, string name)
        {
            object v = ctx.GetVariable(name);
            return v == null ? null : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }

        // U11：组件事件的 Lua 动作在卸载宿主里真实执行并回写上下文。
        [Fact]
        public void ComponentEvent_LuaAction_WritesVariable()
        {
            ScPageContext ctx = new ScPageContext();
            UninstallEventHost host = new UninstallEventHost(ctx, delegate(string s) { });
            PageElement e = new PageElement { Id = "btn", Type = ElementTypes.Button };
            e.Events.Add(Lua(ComponentLifecycle.Created, "SetVar('hit','yes'); Log('uninstall created')"));

            host.DispatchElementEvent(ComponentLifecycle.Created, e, null);
            host.WaitForIdle();
            Assert.Equal("yes", Var(ctx, "hit"));
        }

        // U11：页面事件 Scope=page、Phase=uninstall，pageId/pageTitle 可由 GetArg 读取。
        [Fact]
        public void PageEvent_ScopePhaseAndArgs_ReachableFromLua()
        {
            ScPageContext ctx = new ScPageContext();
            UninstallEventHost host = new UninstallEventHost(ctx, delegate(string s) { });
            PageModel p = new PageModel { Id = "confirm", Title = "Confirm" };
            p.Events.Add(Lua(ComponentLifecycle.PageEntered,
                "SetVar('seen', GetState('scope')..'/'..GetState('phase')..'/'..GetArg('pageId')..'/'..GetArg('pageTitle'))"));
            host.CurrentPage = p;

            host.NotifyFirstPageEntered();
            host.WaitForIdle();
            Assert.Equal("page/uninstall/confirm/Confirm", Var(ctx, "seen"));
        }

        // U12：派发完全异步不阻塞 UI；UI 空闲后 UiGetProp 的同步封送能读回刚写入的值。
        [Fact]
        public void UiApi_WritesAndReadsBack_OnUiDispatcher()
        {
            Sta.Run(delegate
            {
                ScPageContext ctx = new ScPageContext();
                UninstallEventHost host = new UninstallEventHost(ctx, delegate(string s) { });
                TextBox box = new TextBox();
                box.Text = "before";
                ScBuilder.SetElementId(box, "nameBox");
                Button btn = new Button();
                ScBuilder.SetElementId(btn, "okBtn");
                StackPanel root = new StackPanel();
                root.Children.Add(box);
                root.Children.Add(btn);
                host.IndexElements(root);

                PageElement e = new PageElement { Id = "src", Type = ElementTypes.TextBox };
                e.Events.Add(Lua(ComponentLifecycle.Interacted,
                    "UiSetProp('nameBox','Text','Done'); " +
                    "SetVar('readback', UiGetProp('nameBox','Text')); " +
                    "UiSetVisible('nameBox',false); UiSetEnabled('okBtn',false)"));

                // UI 线程派发只入队立即返回；后台 waiter 等队列清空，本线程持续泵 Dispatcher
                // 让 BeginInvoke 写入与 Invoke 回读都被 UI 线程处理。
                host.DispatchElementEvent(ComponentLifecycle.Interacted, e, null);

                Thread waiter = new Thread(new ThreadStart(delegate { host.WaitForIdle(); }));
                waiter.IsBackground = true;
                waiter.Start();
                Dispatcher d = Dispatcher.CurrentDispatcher;
                while (waiter.IsAlive)
                {
                    d.Invoke(new Action(delegate { }), DispatcherPriority.Background);
                    Thread.Sleep(5);
                }
                waiter.Join();
                d.Invoke(new Action(delegate { }), DispatcherPriority.Background);

                Assert.Equal("Done", box.Text);
                Assert.Equal("Done", Var(ctx, "readback")); // 写值能回传
                Assert.Equal(Visibility.Collapsed, box.Visibility);
                Assert.False(btn.IsEnabled);
            });
        }

        // U11：脚本跑飞只记日志，不中断宿主（fail-soft 与安装态同语义）。
        [Fact]
        public void ComponentEvent_ScriptFault_FailSoft()
        {
            ScPageContext ctx = new ScPageContext();
            List<string> logs = new List<string>();
            object logsLock = new object();
            UninstallEventHost host = new UninstallEventHost(ctx, delegate(string s) { lock (logsLock) logs.Add(s); });
            PageElement e = new PageElement { Id = "btn", Type = ElementTypes.Button };
            e.Events.Add(Lua(ComponentLifecycle.Loaded, "error('boom')"));
            e.Events.Add(Lua(ComponentLifecycle.Loaded, "SetVar('after','yes')"));

            host.DispatchElementEvent(ComponentLifecycle.Loaded, e, null);
            host.WaitForIdle();
            Assert.Equal("yes", Var(ctx, "after"));
            string all;
            lock (logsLock) all = string.Join("\n", logs.ToArray());
            Assert.Contains("事件", all);
        }

        // U12：派发只入队、立即返回——慢脚本执行期间 UI 线程必须保持可用。
        [Fact]
        public void Dispatch_IsNonBlocking_OnUiThread()
        {
            Sta.Run(delegate
            {
                ScPageContext ctx = new ScPageContext();
                UninstallEventHost host = new UninstallEventHost(ctx, delegate(string s) { });
                PageElement e = new PageElement { Id = "btn", Type = ElementTypes.Button };
                e.Events.Add(Lua(ComponentLifecycle.Created,
                    "local s=0 for i=1,1500000 do s=s+i end SetVar('slow','done')"));

                Stopwatch sw = Stopwatch.StartNew();
                host.DispatchElementEvent(ComponentLifecycle.Created, e, null);
                sw.Stop();
                Assert.True(sw.ElapsedMilliseconds < 200,
                    "派发阻塞了 UI 线程 " + sw.ElapsedMilliseconds + "ms");

                Thread waiter = new Thread(new ThreadStart(delegate { host.WaitForIdle(); }));
                waiter.IsBackground = true;
                waiter.Start();
                Dispatcher d = Dispatcher.CurrentDispatcher;
                while (waiter.IsAlive)
                {
                    d.Invoke(new Action(delegate { }), DispatcherPriority.Background);
                    Thread.Sleep(5);
                }
                waiter.Join();
                Assert.Equal("done", Var(ctx, "slow"));
            });
        }
    }
}
