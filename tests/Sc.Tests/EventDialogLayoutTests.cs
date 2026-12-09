using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using SetupCraft.Core.Events;
using SetupCraft.Core.Install;
using SetupCraft.Studio.Panels;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// U18：事件下拉标注含义 + 对话框按上下文动态显隐（用户截图反馈）。
    /// </summary>
    public class EventDialogLayoutTests
    {
        [Fact]
        public void AllEventNames_HaveHumanReadableDescriptions()
        {
            foreach (string name in ComponentLifecycle.All)
            {
                string desc = ComponentLifecycle.Describe(name);
                Assert.False(string.IsNullOrWhiteSpace(desc), name + " 缺少说明");
                string option = EventDialogLayout.EventOption(name);
                Assert.Contains(name, option);
                Assert.Contains(desc, option);
            }
            Assert.Contains("点击", ComponentLifecycle.Describe(ComponentLifecycle.Interacted));
            Assert.Contains("离开", ComponentLifecycle.Describe(ComponentLifecycle.PageLeft));
        }

        [Fact]
        public void OnlyLuaActions_AllowScriptReference()
        {
            Assert.True(EventDialogLayout.IsScriptRefApplicable(EventActionKinds.Lua));
            Assert.False(EventDialogLayout.IsScriptRefApplicable(EventActionKinds.Cmd));
            Assert.False(EventDialogLayout.IsScriptRefApplicable(EventActionKinds.PowerShell));
            Assert.Equal("Lua 脚本", EventDialogLayout.ContentLabel(EventActionKinds.Lua));
            Assert.Equal("命令行", EventDialogLayout.ContentLabel(EventActionKinds.Cmd));
            Assert.Equal("PowerShell 脚本", EventDialogLayout.ContentLabel(EventActionKinds.PowerShell));
        }

        [Fact]
        public void NoActions_ShowsGuidance_AndCollapsesActionEditor()
        {
            Sta.Run(delegate
            {
                EventBinding binding = new EventBinding { Event = ComponentLifecycle.Interacted };
                EventDialog dlg = new EventDialog(binding, false, new List<ScriptEntry>());
                Assert.False(dlg.HasAction);
                Assert.Equal(Visibility.Collapsed, dlg.ActionEditor.Visibility);
                Assert.Equal(Visibility.Visible, dlg.NoActionHint.Visibility);
            });
        }

        [Fact]
        public void LuaReference_ShowsReadOnlyPreview_ThenCmdHidesScriptRef()
        {
            Sta.Run(delegate
            {
                List<ScriptEntry> scripts = new List<ScriptEntry>
                {
                    new ScriptEntry { Name = "共用脚本", Source = "Log('from ref')" }
                };
                EventBinding binding = new EventBinding
                {
                    Event = ComponentLifecycle.Interacted,
                    Actions = new List<EventAction>
                    {
                        new EventAction { Id = "a1", Kind = EventActionKinds.Lua, ScriptRef = "共用脚本" }
                    }
                };
                EventDialog dlg = new EventDialog(binding, false, scripts);
                Assert.True(dlg.HasAction);
                Assert.Equal(Visibility.Visible, dlg.ActionEditor.Visibility);
                Assert.Equal(Visibility.Visible, dlg.ScriptRefRow.Visibility);
                Assert.Equal("Lua 脚本", dlg.ContentLabelText);
                Assert.True(dlg.ContentReadOnly);
                Assert.Equal("Log('from ref')", dlg.ContentText);
                Assert.Contains("只读", dlg.ContentHintText);

                dlg.ActionKind = EventActionKinds.Cmd;
                Assert.Equal(Visibility.Collapsed, dlg.ScriptRefRow.Visibility);
                Assert.Equal("命令行", dlg.ContentLabelText);
                Assert.False(dlg.ContentReadOnly);
                Assert.Contains("不支持引用", dlg.ContentHintText);
            });
        }

        [Fact]
        public void RollbackField_OnlyShowsWhenEnabledOrHasContent()
        {
            Sta.Run(delegate
            {
                EventBinding binding = new EventBinding
                {
                    Event = ComponentLifecycle.Interacted,
                    Actions = new List<EventAction>
                    {
                        new EventAction { Id = "a1", Kind = EventActionKinds.Cmd, Content = "echo hi" }
                    }
                };
                EventDialog dlg = new EventDialog(binding, false, new List<ScriptEntry>());
                Assert.Equal(Visibility.Collapsed, dlg.RollbackRow.Visibility);

                FieldInfo field = typeof(EventDialog).GetField("_rollbackOnFailure", BindingFlags.Instance | BindingFlags.NonPublic);
                CheckBox cb = (CheckBox)field.GetValue(dlg);
                cb.IsChecked = true;
                Assert.Equal(Visibility.Visible, dlg.RollbackRow.Visibility);
            });
        }
    }
}
