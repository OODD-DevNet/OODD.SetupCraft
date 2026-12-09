using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Controls;
using SetupCraft.Core.Events;
using SetupCraft.Core.Model;
using SetupCraft.Studio.Canvas;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Panels;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Templates;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>U12 后续：Studio 事件可视化编辑入口回归。</summary>
    public class EventPanelTests
    {
        private static TabItem FindTab(TabControl tabs, string header)
        {
            foreach (object o in tabs.Items)
            {
                TabItem t = o as TabItem;
                if (t != null && string.Equals(t.Header as string, header, StringComparison.Ordinal)) return t;
            }
            return null;
        }

        [Fact]
        public void PropertyPanel_PropertiesTab_HasAttributeAndEventSubTabs()
        {
            Sta.Run(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                StudioProject project = BuiltinTemplates.Create("standard");
                vm.LoadProject(project, null);
                StudioCanvas canvas = new StudioCanvas(new UndoStack(), vm);
                canvas.SetPage(project.Pages[0]);
                PropertyPanel panel = new PropertyPanel(vm, canvas);

                TabControl outer = panel.Content as TabControl;
                Assert.NotNull(outer);
                TabItem propsTab = FindTab(outer, "属性编辑");
                Assert.NotNull(propsTab);
                TabControl inner = propsTab.Content as TabControl;
                Assert.NotNull(inner);
                Assert.NotNull(FindTab(inner, "属性"));
                TabItem eventTab = FindTab(inner, "事件");
                Assert.NotNull(eventTab);
                Assert.IsType<EventPanel>(eventTab.Content);
            });
        }

        [Fact]
        public void EventPanel_ShowsLuaBindingOfSelectedElement()
        {
            Sta.Run(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                StudioProject project = BuiltinTemplates.Create("minimal");
                vm.LoadProject(project, null);
                PageModel page = project.Pages[0];
                PageElement el = new PageElement { Id = "btn1", Type = ElementTypes.Button, Text = "test" };
                el.Events.Add(new EventBinding
                {
                    Event = ComponentLifecycle.Interacted,
                    Actions = new List<EventAction>
                    {
                        new EventAction { Id = "a1", Kind = EventActionKinds.Lua, Content = "UiSetProp('x','Text','y')" }
                    }
                });
                page.Elements.Add(el);
                StudioCanvas canvas = new StudioCanvas(new UndoStack(), vm);
                canvas.SetPage(page);
                EventPanel panel = new EventPanel(vm, canvas);
                canvas.SelectById("btn1");

                FieldInfo field = typeof(EventPanel).GetField("_list", BindingFlags.Instance | BindingFlags.NonPublic);
                ListBox list = field.GetValue(panel) as ListBox;
                Assert.NotNull(list);
                Assert.Equal(1, list.Items.Count);
                ListBoxItem item = list.Items[0] as ListBoxItem;
                Assert.NotNull(item);
                EventBinding bound = item.Tag as EventBinding;
                Assert.NotNull(bound);
                Assert.Equal(ComponentLifecycle.Interacted, bound.Event);
                Assert.Single(bound.Actions);
                Assert.Equal("UiSetProp('x','Text','y')", bound.Actions[0].Content);
            });
        }

        [Fact]
        public void DuplicateElements_CopiesEventsPropsAndStyles()
        {
            PageModel page = new PageModel();
            PageElement src = new PageElement { Id = "btn", Type = ElementTypes.Button, Background = "#FF0000" };
            src.Props["k"] = "v";
            src.Events.Add(new EventBinding
            {
                Event = ComponentLifecycle.Interacted,
                Actions = new List<EventAction>
                {
                    new EventAction { Id = "a1", Kind = EventActionKinds.Lua, Content = "Log('copied')" }
                }
            });
            page.Elements.Add(src);

            DuplicateElementsCommand cmd = new DuplicateElementsCommand(page, new List<PageElement> { src }, 24);
            cmd.Do();
            Assert.Equal(2, page.Elements.Count);
            PageElement copy = page.Elements[1];
            Assert.NotSame(src, copy);
            Assert.Single(copy.Events);
            Assert.NotSame(src.Events[0], copy.Events[0]);
            Assert.Equal(ComponentLifecycle.Interacted, copy.Events[0].Event);
            Assert.Equal("Log('copied')", copy.Events[0].Actions[0].Content);
            Assert.NotSame(src.Events[0].Actions[0], copy.Events[0].Actions[0]);
            Assert.Equal("v", copy.GetProp("k"));
            Assert.Equal("#FF0000", copy.Background);
            cmd.Undo();
            Assert.Single(page.Elements);
        }
    }
}
