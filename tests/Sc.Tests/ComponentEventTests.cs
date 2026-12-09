using System;
using System.Collections.Generic;
using SetupCraft.Core.Events;
using SetupCraft.Core.Model;
using SetupCraft.Core.Serialization;
using SetupCraft.Install;
using SetupCraft.Scripting;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// U6 回归锁：组件事件绑定随 PAGES/工程 JSON 往返、生命周期时机、宿主派发 fail-soft。
    /// </summary>
    public class ComponentEventTests
    {
        private static PageElement WithEvent(string evt, string kind, string content)
        {
            PageElement e = new PageElement();
            e.Id = "btn-1";
            e.Type = ElementTypes.Button;
            EventBinding b = new EventBinding();
            b.Event = evt;
            EventAction a = new EventAction();
            a.Id = "a1"; a.Kind = kind; a.Content = content;
            b.Actions.Add(a);
            e.Events.Add(b);
            return e;
        }

        // U1/U6：PageElement 事件绑定随 PAGES JSON 往返（旧工程缺 events 键 → 空列表）。
        [Fact]
        public void PageModelSerializer_EventsRoundTrip()
        {
            PageModel p = new PageModel();
            p.Id = "welcome";
            p.Elements.Add(WithEvent(ComponentLifecycle.Loaded, EventActionKinds.Lua, "SetVar('x','1')"));
            string json = PageModelSerializer.Serialize(p);
            Assert.Contains("\"events\"", json);
            PageModel back = PageModelSerializer.Deserialize(json);
            Assert.Single(back.Elements[0].Events);
            Assert.Equal(ComponentLifecycle.Loaded, back.Elements[0].Events[0].Event);
            Assert.Equal("SetVar('x','1')", back.Elements[0].Events[0].Actions[0].Content);
            Assert.Equal(EventActionKinds.Lua, back.Elements[0].Events[0].Actions[0].Kind);
        }

        // 旧工程（无 events 键）反序列化零事件。
        [Fact]
        public void PageModelSerializer_LegacyNoEvents_Empty()
        {
            string json = "{\"id\":\"w\",\"title\":\"W\",\"designWidth\":640,\"designHeight\":440,\"elements\":[{\"id\":\"a\",\"type\":\"ScLabel\",\"x\":0,\"y\":0,\"width\":10,\"height\":10,\"text\":\"\",\"binding\":\"\",\"writeVar\":\"\",\"variant\":\"\",\"toolTip\":\"\",\"enabled\":true,\"visible\":true,\"cornerRadius\":\"\",\"fontSize\":\"\",\"fontWeight\":\"\",\"background\":\"\",\"foreground\":\"\",\"borderBrush\":\"\",\"borderThickness\":\"\",\"padding\":\"\"}],\"hooks\":[]}";
            PageModel p = PageModelSerializer.Deserialize(json);
            Assert.Empty(p.Elements[0].Events);
        }

        // U6：生命周期事件经统一派发器执行 Lua（End-to-End：事件 → 动作 → 变量回写）。
        [Fact]
        public void LifecycleEvent_DispatchedToLua_WritesVariables()
        {
            PageElement e = WithEvent(ComponentLifecycle.Created, EventActionKinds.Lua,
                "SetVar('lifecycleHit','yes'); Log('component created')");
            EventContext c = new EventContext();
            c.Event = ComponentLifecycle.Created;
            c.ComponentId = e.Id;
            EventActionDispatcher d = new EventActionDispatcher();
            d.Register(new LuaActionExecutor());
            EventDispatchResult r = d.Dispatch(e.Events[0].Actions, c);
            Assert.True(r.Success);
            Assert.Equal("yes", c.Var("lifecycleHit", ""));
            Assert.Contains("component created", string.Join("\n", r.Log.ToArray()));
        }

        // U6：混合动作序列（cmd 失败不阻断 + lua 继续），完整顺序与日志。
        [Fact]
        public void LifecycleEvent_MixedActions_ContinueOnError()
        {
            PageElement e = WithEvent(ComponentLifecycle.Shown, EventActionKinds.Cmd, "irrelevant");
            EventBinding b = e.Events[0];
            b.Actions.Add(new EventAction { Id = "lua-after", Kind = EventActionKinds.Lua, Content = "SetVar('after','ok')" });
            EventContext c = new EventContext();
            c.Event = ComponentLifecycle.Shown;
            EventActionDispatcher d = new EventActionDispatcher();
            d.Register(new LuaActionExecutor());
            // 无 cmd 执行器注入 → 第一个动作失败（无执行器），ContinueOnError=true 默认 → lua 继续。
            EventDispatchResult r = d.Dispatch(b.Actions, c);
            Assert.False(r.Success); // 有失败动作
            Assert.Equal(2, r.Results.Count);
            Assert.Equal("ok", c.Var("after", ""));
        }

        // U1：组件规范生命周期顺序（文档/测试锚点）。
        [Fact]
        public void ComponentLifecycle_FullOrder()
        {
            Assert.Equal(
                new[] { "created", "loaded", "shown", "interacted", "hidden", "destroyed" },
                ComponentLifecycle.ComponentOrder);
        }
    }
}
