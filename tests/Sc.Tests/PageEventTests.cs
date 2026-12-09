using System;
using System.Collections.Generic;
using SetupCraft.Core.Events;
using SetupCraft.Core.Model;
using SetupCraft.Core.Serialization;
using SetupCraft.Launcher.Wpf;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// U9 回归锁：页面级事件 pageEntered/pageLeft 的模型/序列化往返与运行时切页派发。
    /// </summary>
    public class PageEventTests
    {
        private static EventBinding LuaBinding(string evt, string script)
        {
            EventBinding b = new EventBinding();
            b.Event = evt;
            b.Actions.Add(new EventAction { Id = "a-" + evt, Kind = EventActionKinds.Lua, Content = script });
            return b;
        }

        private static PageModel Page(string id, string title)
        {
            PageModel p = new PageModel();
            p.Id = id;
            p.Title = title;
            return p;
        }

        private static string Var(SetupRuntime rt, string name)
        {
            object v = rt.Context.GetVariable(name);
            return v == null ? null : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }

        // 命令在 PrepareInstall 才绑定；单测未走该路径，反射直达 OnNext 验证切页编排。
        private static void FireNext(SetupRuntime rt)
        {
            typeof(SetupRuntime).GetMethod("OnNext",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(rt, null);
        }

        // U9：页面事件随 PAGES JSON 往返。
        [Fact]
        public void PageModelSerializer_PageEventsRoundTrip()
        {
            PageModel p = Page("p1", "First");
            p.Events.Add(LuaBinding(ComponentLifecycle.PageEntered, "SetVar('entered','yes')"));
            string json = PageModelSerializer.Serialize(p);
            Assert.Contains("\"events\"", json);
            PageModel back = PageModelSerializer.Deserialize(json);
            Assert.Single(back.Events);
            Assert.Equal(ComponentLifecycle.PageEntered, back.Events[0].Event);
            Assert.Equal("SetVar('entered','yes')", back.Events[0].Actions[0].Content);
        }

        // U9：旧工程无 events 键 → 空列表（零回归）。
        [Fact]
        public void PageModelSerializer_LegacyPage_NoEvents()
        {
            string json = "{\"id\":\"w\",\"title\":\"W\",\"designWidth\":640,\"designHeight\":440,\"elements\":[],\"hooks\":[]}";
            PageModel p = PageModelSerializer.Deserialize(json);
            Assert.Empty(p.Events);
        }

        // U9：页面事件随完整工程 JSON 往返（Studio 侧第二序列化器不能漂移）。
        [Fact]
        public void ProjectSerializer_PageEventsRoundTrip()
        {
            StudioProject project = new StudioProject();
            PageModel p = Page("p1", "First");
            p.Events.Add(LuaBinding(ComponentLifecycle.PageLeft, "SetVar('left','yes')"));
            project.Pages.Add(p);

            string json = ProjectSerializer.Serialize(project);
            Assert.Contains("\"events\"", json);
            StudioProject back = ProjectSerializer.Deserialize(json);
            Assert.Single(back.Pages[0].Events);
            Assert.Equal(ComponentLifecycle.PageLeft, back.Pages[0].Events[0].Event);
            Assert.Equal("SetVar('left','yes')", back.Pages[0].Events[0].Actions[0].Content);
        }

        // U9：首屏 entered → Next 触发 left(p1)/entered(p2) → Back 触发 left(p2)/entered(p1)，
        // 且 Scope/PageId/pageTitle 能被 Lua 通过 GetState/GetArg 读到并写回上下文。
        [Fact]
        public void Runtime_FirstEntered_NextBack_FirePageEventsInOrder()
        {
            PageModel p1 = Page("p1", "First");
            p1.Events.Add(LuaBinding(ComponentLifecycle.PageEntered,
                "SetVar('enter_p1', GetState('scope')..'/'..GetState('pageId')..'/'..GetArg('pageTitle'))"));
            p1.Events.Add(LuaBinding(ComponentLifecycle.PageLeft, "SetVar('left_p1', GetArg('pageId'))"));
            PageModel p2 = Page("p2", "Second");
            p2.Events.Add(LuaBinding(ComponentLifecycle.PageEntered, "SetVar('enter_p2', GetArg('pageId'))"));
            p2.Events.Add(LuaBinding(ComponentLifecycle.PageLeft, "SetVar('left_p2', 'yes')"));

            SetupRuntime rt = new SetupRuntime();
            rt.SetHookExecutor(null);
            rt.Pages.Add(p1);
            rt.Pages.Add(p2);

            rt.NotifyFirstPageEntered();
            Assert.Equal("page/p1/First", Var(rt, "enter_p1"));
            Assert.True(string.IsNullOrEmpty(Var(rt, "left_p1")));

            FireNext(rt);
            Assert.Equal("p1", Var(rt, "left_p1"));
            Assert.Equal("p2", Var(rt, "enter_p2"));
            Assert.Equal(1, rt.CurrentPageIndex);

            rt.Back();
            Assert.Equal("yes", Var(rt, "left_p2"));
            Assert.Equal("page/p1/First", Var(rt, "enter_p1")); // 回到 p1 再次 entered
            Assert.Equal(0, rt.CurrentPageIndex);
        }

        // U9：按页 Id 跳转同样触发页面事件（Navigate API 与用户点击同语义）。
        [Fact]
        public void Runtime_NavigateTo_FiresPageEvents()
        {
            PageModel p1 = Page("p1", "First");
            p1.Events.Add(LuaBinding(ComponentLifecycle.PageLeft, "SetVar('left_p1', 'yes')"));
            PageModel p2 = Page("p2", "Second");
            p2.Events.Add(LuaBinding(ComponentLifecycle.PageEntered, "SetVar('enter_p2', 'yes')"));

            SetupRuntime rt = new SetupRuntime();
            rt.SetHookExecutor(null);
            rt.Pages.Add(p1);
            rt.Pages.Add(p2);

            Assert.True(rt.NavigateTo("p2"));
            Assert.Equal("yes", Var(rt, "left_p1"));
            Assert.Equal("yes", Var(rt, "enter_p2"));
        }

        // U9：页面事件脚本跑飞只记日志，不阻断后续绑定与页面跳转（fail-soft）。
        [Fact]
        public void Runtime_PageEvent_FailSoft_DoesNotBlockNavigation()
        {
            PageModel p1 = Page("p1", "First");
            p1.Events.Add(LuaBinding(ComponentLifecycle.PageLeft, "error('boom')"));
            p1.Events.Add(LuaBinding(ComponentLifecycle.PageLeft, "SetVar('afterFault', 'yes')"));
            PageModel p2 = Page("p2", "Second");

            SetupRuntime rt = new SetupRuntime();
            rt.SetHookExecutor(null);
            rt.Pages.Add(p1);
            rt.Pages.Add(p2);

            FireNext(rt);
            Assert.Equal("yes", Var(rt, "afterFault"));
            Assert.Equal(1, rt.CurrentPageIndex);
            Assert.Contains("页面事件", rt.Context.Log ?? string.Empty);
        }
    }
}
