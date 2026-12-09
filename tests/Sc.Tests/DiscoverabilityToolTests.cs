using System;
using SetupCraft.Core.Text;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>Issue #18 / #23：i18n 校验与动作参数速查表的可发现性工具（纯逻辑）。</summary>
    public class DiscoverabilityToolTests
    {
        [Fact]
        public void AllKeys_非空且返回副本()
        {
            string[] keys = ScLocalization.AllKeys;
            Assert.True(keys.Length > 0);
            Assert.Contains("wizard.next", keys);
            Assert.Contains("error.license", keys);
            // 返回副本：外部改动不得污染内部词表
            keys[0] = "__tampered__";
            Assert.NotEqual("__tampered__", ScLocalization.AllKeys[0]);
        }

        [Fact]
        public void Raw_逐语返回原文_缺key返回null()
        {
            Assert.Equal("下一步", ScLocalization.Raw("wizard.next", "zh-CN"));
            Assert.Equal("Next", ScLocalization.Raw("wizard.next", "en"));
            Assert.Null(ScLocalization.Raw("__no_such_key__", "en"));
            Assert.Null(ScLocalization.Raw("wizard.next", "__no_such_lang__"));
        }

        [Fact]
        public void Raw_所有内置语言覆盖全部key()
        {
            string[] keys = ScLocalization.AllKeys;
            foreach (ScLanguageInfo lang in ScLocalization.Languages)
                foreach (string key in keys)
                    Assert.False(string.IsNullOrEmpty(ScLocalization.Raw(key, lang.Code)),
                        lang.Code + " 缺 key " + key);
        }

        [Fact]
        public void ActionParamsExporter_输出含所有动作小节与关键参数()
        {
            string table = ActionParamsExporter.Build();
            Assert.Contains("# SetupCraft 动作参数速查表", table);
            Assert.Contains("## copyFiles", table);
            Assert.Contains("## writeConfig", table);
            Assert.Contains("## createShortcut", table);
            Assert.Contains("## registerUninstall", table);
            // Issue #23：三个 Studio-only 动作的关键参数在速查表中可见
            Assert.Contains("`content`", table);
            Assert.Contains("`arguments`", table);
            Assert.Contains("`displayIcon`", table);
            Assert.Contains("`estimatedSize`", table);
            // 参数字段名即 JSON 键，用反引号包裹
            Assert.Contains("`overwrite`", table);
        }

        [Fact]
        public void ActionParamsExporter_输出确定可重复()
        {
            Assert.Equal(ActionParamsExporter.Build(), ActionParamsExporter.Build());
        }
    }
}
