using System;
using System.Collections.Generic;
using SetupCraft.Core.Context;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Core.Serialization;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>U15：页面钩子支持 lua 类型 + 引用工程脚本（出包展开，运行时经注入执行器执行）。</summary>
    public class PageHookScriptRefTests
    {
        private sealed class RecordingExecutor : IHookExecutor
        {
            public int Calls;
            public string LastCommand;
            public HookResult Execute(PlanHook hook, InstallContext ctx)
            {
                Calls++;
                LastCommand = hook.Command;
                return new HookResult(true, "cmd ok");
            }
        }

        private static StudioProject ProjectWithHook(string kind, string scriptRef, string command)
        {
            StudioProject p = new StudioProject();
            p.Scripts.Add(new ScriptEntry { Name = "脚本A", Source = "SetVar('hook','lua-ran')" });
            PageModel page = new PageModel { Id = "p1", Title = "页" };
            page.Hooks.Add(new PageHook
            {
                Id = "h1", Point = PageHookPoints.BeforeEnter, Kind = kind,
                ScriptRef = scriptRef, Command = command
            });
            p.Pages.Add(page);
            p.UninstallPages.Add(page);
            return p;
        }

        [Fact]
        public void PageHook_ScriptRef_RoundTrips()
        {
            StudioProject p = ProjectWithHook("lua", "脚本A", "");
            string json = ProjectSerializer.Serialize(p);
            Assert.Contains("scriptRef", json);
            Assert.Contains("\"kind\":\"lua\"", json);
            StudioProject restored = ProjectSerializer.Deserialize(json);
            PageHook h = restored.Pages[0].Hooks[0];
            Assert.Equal("lua", h.Kind);
            Assert.Equal("脚本A", h.ScriptRef);
        }

        [Fact]
        public void OldHook_DefaultsToCmd()
        {
            PageModel page = PageModelSerializer.Deserialize(
                "{\"id\":\"p\",\"title\":\"\",\"designWidth\":640,\"designHeight\":440,\"elements\":[]," +
                "\"hooks\":[{\"id\":\"h\",\"point\":\"beforeEnter\",\"command\":\"cmd.exe /c echo hi\"}]}");
            Assert.Equal("cmd", page.Hooks[0].Kind);
            Assert.Equal(string.Empty, page.Hooks[0].ScriptRef);
            Assert.Equal("cmd.exe /c echo hi", page.Hooks[0].Command);
        }

        [Fact]
        public void PagesJson_ExpandsHookScriptRef()
        {
            StudioProject p = ProjectWithHook("lua", "脚本A", "");
            string json = StudioBuildService.PagesJsonForTest(p);
            Assert.Contains("SetVar('hook','lua-ran')", json);
            Assert.Equal(string.Empty, p.Pages[0].Hooks[0].Command); // 工程模型不污染
        }

        [Fact]
        public void UninstallPagesJson_ExpandsHookScriptRef()
        {
            StudioProject p = ProjectWithHook("lua", "脚本A", "");
            string json = StudioBuildService.UninstallPagesJson(p);
            Assert.Contains("SetVar('hook','lua-ran')", json);
        }

        [Fact]
        public void LuaHook_UsesInjectedLuaExecutor_NotCommandExecutor()
        {
            PageModel page = new PageModel();
            page.Hooks.Add(new PageHook
            {
                Id = "h1", Point = PageHookPoints.BeforeEnter,
                Kind = "lua", Command = "SetVar('x','1')"
            });
            RecordingExecutor cmd = new RecordingExecutor();
            int luaCalls = 0;
            PageHookEngine engine = new PageHookEngine(cmd, delegate(PlanHook h, InstallContext c)
            {
                luaCalls++;
                Assert.Equal("SetVar('x','1')", h.Command);
                return new HookResult(true, "lua ok");
            });
            InstallContext ctx = new InstallContext();
            PageHookFireResult r = engine.Fire(page, PageHookPoints.BeforeEnter, ctx);
            Assert.True(r.CanContinue);
            Assert.Equal(1, luaCalls);
            Assert.Equal(0, cmd.Calls);
        }

        [Fact]
        public void CmdHook_StillUsesCommandExecutor()
        {
            PageModel page = new PageModel();
            page.Hooks.Add(new PageHook
            {
                Id = "h1", Point = PageHookPoints.BeforeEnter,
                Kind = "cmd", Command = "cmd.exe /c echo hi"
            });
            RecordingExecutor cmd = new RecordingExecutor();
            PageHookEngine engine = new PageHookEngine(cmd, delegate { throw new Exception("不应调用 Lua"); });
            PageHookFireResult r = engine.Fire(page, PageHookPoints.BeforeEnter, new InstallContext());
            Assert.True(r.CanContinue);
            Assert.Equal(1, cmd.Calls);
            Assert.Equal("cmd.exe /c echo hi", cmd.LastCommand);
        }

        [Fact]
        public void LuaHook_NoExecutor_SkipsWithoutBlocking()
        {
            PageModel page = new PageModel();
            page.Hooks.Add(new PageHook
            {
                Id = "h1", Point = PageHookPoints.BeforeEnter, Kind = "lua", Command = "Log('x')"
            });
            PageHookEngine engine = new PageHookEngine(null, null);
            PageHookFireResult r = engine.Fire(page, PageHookPoints.BeforeEnter, new InstallContext());
            Assert.True(r.CanContinue);
            Assert.Contains("跳过", string.Join(" ", r.Log.ToArray()));
        }
    }
}
