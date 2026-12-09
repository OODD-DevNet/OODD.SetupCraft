using System;
using System.Collections.Generic;
using SetupCraft.Core.Events;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Serialization;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>U14：事件动作引用工程脚本——工程 JSON 保引用，出包展开源码（运行时零改动）。</summary>
    public class ScriptRefTests
    {
        private static StudioProject ProjectWith(string scriptName, string source, string eventName, string eventText)
        {
            StudioProject p = new StudioProject();
            p.Scripts.Add(new ScriptEntry { Name = scriptName, Source = source });
            PageModel page = new PageModel { Id = "p1", Title = "页" };
            PageElement el = new PageElement { Id = "btn", Type = ElementTypes.Button, Text = "按钮" };
            el.Events.Add(new EventBinding
            {
                Event = ComponentLifecycle.Interacted,
                Actions = new List<EventAction>
                {
                    new EventAction
                    {
                        Id = "a1", Kind = EventActionKinds.Lua, ScriptRef = scriptName,
                        Content = string.Empty, TimeoutMs = 0
                    }
                }
            });
            page.Elements.Add(el);
            page.Events.Add(new EventBinding
            {
                Event = ComponentLifecycle.PageEntered,
                Actions = new List<EventAction>
                {
                    new EventAction { Id = "a2", Kind = EventActionKinds.Lua, ScriptRef = scriptName }
                }
            });
            p.Pages.Add(page);
            p.UninstallPages.Add(page);
            return p;
        }

        [Fact]
        public void EventAction_ScriptRef_RoundTripsInCoreAndStudioProject()
        {
            StudioProject p = ProjectWith("脚本A", "Log('A')", ComponentLifecycle.Interacted, "");
            string json = ProjectSerializer.Serialize(p);
            Assert.Contains("scriptRef", json);
            Assert.Contains("脚本A", json);

            StudioProject restored = ProjectSerializer.Deserialize(json);
            EventBinding b = restored.Pages[0].Elements[0].Events[0];
            Assert.Equal("脚本A", b.Actions[0].ScriptRef);
            Assert.Equal(string.Empty, b.Actions[0].Content);
        }

        [Fact]
        public void PagesJson_ExpandsScriptRefIntoContent_WithoutMutatingProject()
        {
            StudioProject p = ProjectWith("脚本A", "Log('来自脚本A')", ComponentLifecycle.Interacted, "");
            string json = StudioBuildService.PagesJsonForTest(p);
            Assert.Contains("Log('来自脚本A')", json);
            Assert.Contains("scriptRef", json);
            // 工程模型未被出包副本污染：Content 仍为空，只有 ScriptRef。
            Assert.Equal(string.Empty, p.Pages[0].Elements[0].Events[0].Actions[0].Content);
        }

        [Fact]
        public void UninstallPagesJson_ExpandsScriptRefIntoContent()
        {
            StudioProject p = ProjectWith("脚本A", "UiSetProp('x','Text','y')", ComponentLifecycle.PageEntered, "");
            string json = StudioBuildService.UninstallPagesJson(p);
            Assert.Contains("UiSetProp('x','Text','y')", json);
            Assert.Contains("scriptRef", json);
        }

        [Fact]
        public void ScriptSourceChange_ReflectedOnNextBuild()
        {
            StudioProject p = ProjectWith("脚本A", "Log('旧')", ComponentLifecycle.Interacted, "");
            Assert.Contains("Log('旧')", StudioBuildService.PagesJsonForTest(p));
            p.Scripts[0].Source = "Log('新')";
            string json = StudioBuildService.PagesJsonForTest(p);
            Assert.Contains("Log('新')", json);
            Assert.DoesNotContain("Log('旧')", json);
        }

        [Fact]
        public void InlineContent_StillWorks_WithoutScriptRef()
        {
            StudioProject p = ProjectWith("脚本A", "Log('A')", ComponentLifecycle.Interacted, "");
            p.Pages[0].Elements[0].Events[0].Actions[0].ScriptRef = string.Empty;
            p.Pages[0].Elements[0].Events[0].Actions[0].Content = "Log('内联')";
            string json = StudioBuildService.PagesJsonForTest(p);
            Assert.Contains("Log('内联')", json);
        }

        [Fact]
        public void MissingScript_KeepsOriginalContent()
        {
            StudioProject p = ProjectWith("脚本A", "Log('X')", ComponentLifecycle.Interacted, "");
            p.Pages[0].Elements[0].Events[0].Actions[0].ScriptRef = "不存在的脚本";
            p.Pages[0].Elements[0].Events[0].Actions[0].Content = "Log('回退')";
            string json = StudioBuildService.PagesJsonForTest(p);
            int start = json.IndexOf("\"pages\":[{", StringComparison.Ordinal) + "\"pages\":[".Length;
            int end = json.IndexOf("]}", start, StringComparison.Ordinal);
            PageModel expanded = PageModelSerializer.Deserialize(json.Substring(start, end - start));
            Assert.Equal("Log('回退')", expanded.Elements[0].Events[0].Actions[0].Content);
        }
    }
}
