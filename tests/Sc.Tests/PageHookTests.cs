using System;
using System.Collections.Generic;
using SetupCraft.Core.Context;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Core.Serialization;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 页面进入/离开钩子：时机白名单、四时机触发、失败阻止/忽略、变量展开、
    /// 无执行器零回归、PAGES JSON 往返（含旧页面缺 hooks 字段）。
    /// </summary>
    public class PageHookTests
    {
        private sealed class RecordingHook : IHookExecutor
        {
            public readonly List<string> Fired = new List<string>();
            public bool Fail = false;
            public HookResult Execute(PlanHook hook, InstallContext ctx)
            {
                Fired.Add(hook.Point + ":" + hook.Id + ":" + hook.Command);
                return Fail ? new HookResult(false, "hook-fail") : new HookResult(true, "ok");
            }
        }

        private static PageModel Page(params PageHook[] hooks)
        {
            PageModel p = new PageModel();
            p.Id = "p1";
            p.Title = "测试页";
            foreach (PageHook h in hooks) p.Hooks.Add(h);
            return p;
        }

        [Fact]
        public void PageHookPoints_OnlyFourValidTimes()
        {
            Assert.True(PageHookPoints.IsValid(PageHookPoints.BeforeEnter));
            Assert.True(PageHookPoints.IsValid(PageHookPoints.AfterEnter));
            Assert.True(PageHookPoints.IsValid(PageHookPoints.BeforeLeave));
            Assert.True(PageHookPoints.IsValid(PageHookPoints.AfterLeave));
            Assert.False(PageHookPoints.IsValid("beforeInstall")); // 安装期钩子不混入
            Assert.False(PageHookPoints.IsValid(""));
            Assert.Equal(4, PageHookPoints.All().Length);
        }

        [Fact]
        public void Engine_FiresAllFourTimes_InOrder()
        {
            RecordingHook exec = new RecordingHook();
            PageHookEngine engine = new PageHookEngine(exec);
            PageModel p = Page(
                new PageHook { Id = "a", Point = PageHookPoints.BeforeLeave, Command = "a.exe" },
                new PageHook { Id = "b", Point = PageHookPoints.AfterLeave, Command = "b.exe" },
                new PageHook { Id = "c", Point = PageHookPoints.BeforeEnter, Command = "c.exe" },
                new PageHook { Id = "d", Point = PageHookPoints.AfterEnter, Command = "d.exe" });
            InstallContext ctx = new InstallContext();

            PageHookFireResult leave = engine.Leaving(p, ctx);
            PageHookFireResult enter = engine.Entering(p, ctx);
            Assert.True(leave.CanContinue);
            Assert.True(enter.CanContinue);
            Assert.Equal(new string[] { "beforeLeave:a:a.exe", "afterLeave:b:b.exe",
                                         "beforeEnter:c:c.exe", "afterEnter:d:d.exe" }, exec.Fired);
        }

        [Fact]
        public void Engine_BeforeFailure_Blocks_AfterFailure_DoesNot()
        {
            RecordingHook exec = new RecordingHook { Fail = true };
            PageHookEngine engine = new PageHookEngine(exec);

            PageModel p1 = Page(
                new PageHook { Id = "bl", Point = PageHookPoints.BeforeLeave },
                new PageHook { Id = "al", Point = PageHookPoints.AfterLeave });
            Assert.False(engine.Leaving(p1, new InstallContext()).CanContinue); // beforeLeave 失败阻止

            PageModel p2 = Page(
                new PageHook { Id = "be", Point = PageHookPoints.BeforeEnter, ContinueOnError = true },
                new PageHook { Id = "ae", Point = PageHookPoints.AfterEnter });
            Assert.True(engine.Entering(p2, new InstallContext()).CanContinue); // beforeEnter 可忽略
            // afterEnter 失败从不阻止（此处 beforeEnter 已可忽略，整体应可继续）
        }

        [Fact]
        public void Engine_ExpandsVariables_AndHonorsWhenCondition()
        {
            RecordingHook exec = new RecordingHook();
            PageHookEngine engine = new PageHookEngine(exec);
            PageModel p = Page(
                new PageHook { Id = "x", Point = PageHookPoints.BeforeEnter, Command = "run {AppName}.exe", When = "components contains 'cli'" },
                new PageHook { Id = "y", Point = PageHookPoints.BeforeEnter, Command = "skip.exe", When = "components contains 'sdk'" });
            InstallContext ctx = new InstallContext();
            ctx.Set("AppName", "Demo");
            ctx.Set("components", "core;cli");

            PageHookFireResult r = engine.Fire(p, PageHookPoints.BeforeEnter, ctx);
            Assert.True(r.CanContinue);
            Assert.Single(exec.Fired);
            Assert.Equal("beforeEnter:x:run Demo.exe", exec.Fired[0]);
        }

        [Fact]
        public void Engine_NoExecutor_SkipsWithoutThrowing()
        {
            PageHookEngine engine = new PageHookEngine(null);
            PageModel p = Page(new PageHook { Id = "h", Point = PageHookPoints.BeforeEnter });
            PageHookFireResult r = engine.Fire(p, PageHookPoints.BeforeEnter, new InstallContext());
            Assert.True(r.CanContinue);
            Assert.Contains("跳过（无执行器）", string.Join("|", r.Log.ToArray()));
        }

        [Fact]
        public void PageHooks_RoundTripThroughPageModelSerializer_AndLegacyPage()
        {
            PageModel p = Page(new PageHook
            {
                Id = "h1",
                Point = PageHookPoints.AfterEnter,
                Command = "notify.exe /done",
                When = "osIs('windows')",
                ContinueOnError = true
            });
            string json = PageModelSerializer.Serialize(p);
            Assert.Contains("hooks", json);
            PageModel q = PageModelSerializer.Deserialize(json);
            Assert.Single(q.Hooks);
            Assert.Equal("h1", q.Hooks[0].Id);
            Assert.Equal(PageHookPoints.AfterEnter, q.Hooks[0].Point);
            Assert.Equal("notify.exe /done", q.Hooks[0].Command);
            Assert.Equal("osIs('windows')", q.Hooks[0].When);
            Assert.True(q.Hooks[0].ContinueOnError);

            // 旧页面 JSON 无 hooks 字段：反序列化应为空列表，零回归
            string legacy = "{\"id\":\"old\",\"title\":\"旧\",\"elements\":[]}";
            PageModel old = PageModelSerializer.Deserialize(legacy);
            Assert.Empty(old.Hooks);
        }
    }
}
