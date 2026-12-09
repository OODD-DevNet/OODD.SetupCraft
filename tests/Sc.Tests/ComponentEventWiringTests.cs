using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SetupCraft.Core.Context;
using SetupCraft.Core.Events;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.Core.Model;
using SetupCraft.Install;
using SetupCraft.Launcher.Wpf;
using SetupCraft.Scripting;
using SetupCraft.UI.Wpf.Builder;
using SetupCraft.UI.Wpf.Theme;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// U7 回归锁：shown/hidden/destroyed/interacted 的真实 WPF 挂点、事件参数传递、
    /// GetArg Lua API、宿主能力注入与按页导航。
    /// </summary>
    public class ComponentEventWiringTests
    {
        private static PageElement ButtonWithEvents(params string[] events)
        {
            PageElement e = new PageElement();
            e.Id = "btn-1";
            e.Type = ElementTypes.Button;
            e.Text = "Go";
            e.IsVisible = true;
            e.IsEnabled = true;
            e.Width = 100;
            e.Height = 30;
            foreach (string evt in events)
            {
                EventBinding b = new EventBinding();
                b.Event = evt;
                b.Actions.Add(new EventAction { Id = "a-" + evt, Kind = EventActionKinds.Lua, Content = "SetVar('x','1')" });
                e.Events.Add(b);
            }
            return e;
        }

        private static PageModel PageOf(PageElement e)
        {
            PageModel p = new PageModel();
            p.Id = "wizard-page";
            p.DesignWidth = 640;
            p.DesignHeight = 440;
            p.Elements.Add(e);
            return p;
        }

        // U7：六段生命周期全部挂到真实 WPF 事件，interacted 带 interactionType 参数。
        [Fact]
        public void ScBuilder_AllLifecycleEvents_FireWithArgs()
        {
            Sta.Run(delegate
            {
                List<string> fired = new List<string>();
                PageElement e = ButtonWithEvents(ComponentLifecycle.ComponentOrder);
                ScBuilder builder = new ScBuilder(new ScPageContext(), BuiltInThemes.Light());
                builder.LifecycleEventHook = delegate(string evt, PageElement el, Dictionary<string, string> args)
                {
                    string type = args != null && args.ContainsKey("interactionType") ? args["interactionType"] : "";
                    fired.Add(evt + "|" + type);
                };
                Canvas root = builder.Build(PageOf(e));
                Button btn = root.Children[0] as Button;
                Assert.NotNull(btn);

                Assert.True(fired.Contains("created|"), "Created 应在构建完成时立即触发");

                btn.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                Assert.True(fired.Contains("loaded|"), "Loaded 应挂到 WPF Loaded 事件");

                // Visible → Collapsed → Visible：IsVisibleChanged 成对触发 hidden/shown
                btn.Visibility = Visibility.Collapsed;
                Assert.True(fired.Contains("hidden|"), "Hidden 应由可见性翻转触发");
                btn.Visibility = Visibility.Visible;
                Assert.True(fired.Contains("shown|"), "Shown 应由可见性翻转触发");

                btn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.True(fired.Contains("interacted|click"), "Interacted 应由按钮点击触发并带 interactionType=click");

                btn.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
                Assert.True(fired.Contains("destroyed|"), "Destroyed 应挂到 WPF Unloaded 事件");
            });
        }

        // U6 真 bug 回归：同一事件挂 N 个 binding 时宿主循环 N 次，ScBuilder 只能回调一次，否则执行 N² 遍。
        [Fact]
        public void ScBuilder_MultipleBindingsForSameEvent_DispatchHookOnlyOnce()
        {
            Sta.Run(delegate
            {
                PageElement e = ButtonWithEvents(ComponentLifecycle.Created, ComponentLifecycle.Created);
                int hookCalls = 0;
                Dictionary<string, string> lastArgs = null;
                ScBuilder builder = new ScBuilder(new ScPageContext(), BuiltInThemes.Light());
                builder.LifecycleEventHook = delegate(string evt, PageElement el, Dictionary<string, string> args)
                { hookCalls++; lastArgs = args; };
                builder.Build(PageOf(e));
                Assert.Equal(1, hookCalls);
                Assert.Equal("btn-1", lastArgs["componentId"]);
                Assert.Equal(ElementTypes.Button, lastArgs["componentType"]);
            });
        }

        // U7：事件参数可经 GetArg 被 Lua 脚本消费（不复用 GetVar 的变量命名空间）。
        [Fact]
        public void Lua_GetArg_ReadsEventArguments()
        {
            EventContext ctx = new EventContext();
            ctx.Event = ComponentLifecycle.Interacted;
            ctx.Args["interactionType"] = "click";
            ctx.Args["text"] = "Go";
            LuaApiBindings b = new LuaApiBindings(ctx);
            LuaHostApi api = LuaApiRegistry.CreateApi(b);
            LuaEngine engine = new LuaEngine(api);
            LuaRunResult r = engine.Execute("SetVar('seen', GetArg('interactionType') .. '/' .. GetArg('text') .. '/' .. GetArg('missing'))");
            Assert.True(r.Success, r.Error);
            Assert.Equal("click/Go/", ctx.Var("seen", ""));
            Assert.NotNull(LuaApiRegistry.Find("GetArg"));
            Assert.Contains("GetArg", LuaApiExporter.Build());
        }

        // U7 真 bug 回归：宿主注入的 UI 能力不得因 EventContext 切换被重建 bindings 静默丢弃。
        [Fact]
        public void LuaActionExecutor_BindingConfigurator_SurvivesContextSwitch()
        {
            EventContext stale = new EventContext();
            stale.Args["text"] = "stale";
            EventContext live = new EventContext();
            live.Args["text"] = "live";

            LuaActionExecutor exec = new LuaActionExecutor();
            exec.Bindings = new LuaApiBindings(stale); // 旧上下文与执行上下文不一致
            string captured = null;
            exec.BindingConfigurator = delegate(LuaApiBindings b) { captured = b.Context.Arg("text", ""); };

            EventActionResult r = exec.Execute(
                new EventAction { Id = "a", Kind = EventActionKinds.Lua, Content = "Log('ok')" }, live);
            Assert.True(r.Success, r.Message);
            Assert.Equal("live", captured);
        }

        // U7：Lua Navigate 的宿主落点按页 Id 跳转，复用钩子且不误触发安装。
        [Fact]
        public void SetupRuntime_NavigateTo_ByPageId()
        {
            SetupRuntime rt = new SetupRuntime();
            rt.SetHookExecutor(null); // 跳过页面钩子，只验证导航编排
            rt.Pages.Add(new PageModel { Id = "p1" });
            rt.Pages.Add(new PageModel { Id = "p2" });
            int changed = 0;
            rt.PageChanged += delegate(object s, EventArgs e) { changed++; };

            Assert.False(rt.NavigateTo("missing"));
            Assert.True(rt.NavigateTo("p2"));
            Assert.Equal(1, rt.CurrentPageIndex);
            Assert.Equal(1, changed);
            Assert.True(rt.NavigateTo("p2"), "同页跳转应幂等");
            Assert.Equal(1, changed);
        }

        // U10 真 bug 回归：注入 StateReader 曾遮蔽内建 event/scope/phase/pageId 查询。
        [Fact]
        public void GetState_InjectedReader_DoesNotShadowBuiltin()
        {
            EventContext ctx = new EventContext();
            ctx.Event = ComponentLifecycle.Interacted;
            ctx.Scope = "component";
            ctx.Phase = "wizard";
            ctx.PageId = "p1";
            LuaApiBindings b = new LuaApiBindings(ctx);
            b.StateReader = delegate(string key) { return key == "progress" ? "55" : null; };
            Assert.Equal("55", b.GetState("progress"));
            Assert.Equal(ComponentLifecycle.Interacted, b.GetState("event"));
            Assert.Equal("component", b.GetState("scope"));
            Assert.Equal("p1", b.GetState("pageId"));
        }

        // U10：默认宿主绑定让 GetState/ReadTag/WriteTag 在安装包场景有真实语义。
        [Fact]
        public void SetupRuntime_DefaultApiBindings_RealValues()
        {
            SetupRuntime rt = new SetupRuntime();
            rt.Context.InstallPath = @"C:\Demo";
            rt.Context.SetVariable("MyTag", "42");
            LuaApiBindings b = new LuaApiBindings(new EventContext());
            rt.ConfigureDefaultApiBindings(b);

            Assert.Equal(@"C:\Demo", b.GetState("installDir"));
            Assert.Equal("42", b.ReadTag("MyTag"));
            b.WriteTag("NewTag", "99");
            Assert.Equal("99", Convert.ToString(rt.Context.GetVariable("NewTag"),
                System.Globalization.CultureInfo.InvariantCulture));
        }

        // U10：默认绑定经真实事件派发进入 Lua 沙箱（不是只在 bindings 层可测的空实现）。
        [Fact]
        public void SetupRuntime_DefaultBindings_ReachableFromLuaEvent()
        {
            PageElement e = ButtonWithEvents(ComponentLifecycle.Created);
            e.Events[0].Actions[0].Content =
                "SetVar('seenDir', GetState('installDir')); SetVar('seenTag', ReadTag('MyTag'))";
            SetupRuntime rt = new SetupRuntime();
            rt.Context.InstallPath = @"C:\Demo";
            rt.Context.SetVariable("MyTag", "42");
            rt.DispatchElementEvent(ComponentLifecycle.Created, e, null);

            Assert.Equal(@"C:\Demo", Convert.ToString(rt.Context.GetVariable("seenDir"),
                System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal("42", Convert.ToString(rt.Context.GetVariable("seenTag"),
                System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
