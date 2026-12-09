using SetupCraft.Scripting;
using SetupCraft.Studio.Panels;
using SetupCraft.Studio.Shell;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// U16：Lua 脚本编辑页的 API 参数速查锁定。
    /// 用户反馈"这里 api 的参数也不列出来，怎么写？"——签名/说明/示例必须来自
    /// LuaApiRegistry 单一真源，模板也不能只列裸 API 名。
    /// </summary>
    public class ScriptPanelApiReferenceTests
    {
        [Fact]
        public void ApiQuickReference_UsesRegistrySignaturesDescriptionsAndExamples()
        {
            string text = ScriptPanel.BuildApiQuickReferenceText();
            Assert.False(string.IsNullOrEmpty(text));
            foreach (LuaApiDescriptor d in LuaApiRegistry.All())
            {
                Assert.Contains(d.Signature, text);
                Assert.Contains(d.Description, text);
                Assert.Contains(d.Example, text);
            }
            Assert.Contains("UiSetProp(componentId, prop, value)", text);
            Assert.Contains("UiGetProp(componentId, prop) -> string", text);
        }

        [Fact]
        public void NewScriptTemplate_ShowsSignatures_NotBareNames()
        {
            string source = ScriptPanel.BuildDefaultScriptSource();
            Assert.Contains(LuaApiRegistry.Find("Log").Signature, source);
            Assert.Contains(LuaApiRegistry.Find("UiGetProp").Signature, source);
            Assert.Contains(LuaApiRegistry.Find("UiSetProp").Signature, source);
            Assert.DoesNotContain("-- 可用 API: Log/GetVar", source);
            Assert.Contains("function on_before_install(ctx)", source);
        }

        [Fact]
        public void ScriptPanel_RightPane_ShowsApiQuickReference()
        {
            Sta.Run(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                ScriptPanel panel = new ScriptPanel(vm);
                Assert.NotNull(panel.ApiReferenceBox);
                Assert.True(panel.ApiReferenceBox.IsReadOnly);
                Assert.Equal(ScriptPanel.BuildApiQuickReferenceText(), panel.ApiReferenceBox.Text);
                Assert.Contains("UiSetProp(componentId, prop, value)", panel.ApiReferenceBox.Text);
            });
        }
    }
}
