using System;
using System.Collections.Generic;
using SetupCraft.Core.Model;
using SetupCraft.Core.Serialization;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 控件通用属性袋 + 扩充控件白名单回归：属性随两套序列化器往返、可撤销、新控件可创建。
    /// </summary>
    public class ElementPropsTests
    {
        [Fact]
        public void Props_RoundTrip_PageModelSerializer()
        {
            PageModel page = new PageModel { Id = "p1", Title = "Test" };
            PageElement e = new PageElement { Id = "el-1", Type = ElementTypes.TextBlock, Text = "hello" };
            e.SetProp("FontFamily", "Consolas");
            e.SetProp("Opacity", "0.8");
            e.SetProp("Condition", "InstallDir != ''");
            page.Elements.Add(e);

            PageModel back = PageModelSerializer.Deserialize(PageModelSerializer.Serialize(page));
            PageElement copy = back.Elements[0];
            Assert.Equal("Consolas", copy.GetProp("FontFamily"));
            Assert.Equal("0.8", copy.GetProp("Opacity"));
            Assert.Equal("InstallDir != ''", copy.GetProp("Condition"));
        }

        [Fact]
        public void Props_RoundTrip_ProjectSerializer()
        {
            StudioProject p = new StudioProject { AppName = "Demo" };
            PageModel page = new PageModel { Id = "p1", Title = "Test" };
            PageElement e = new PageElement { Id = "el-2", Type = ElementTypes.Slider };
            e.SetProp("Minimum", "0");
            e.SetProp("Maximum", "100");
            e.SetProp("Tag", "volume");
            page.Elements.Add(e);
            p.Pages.Add(page);

            string json = ProjectSerializer.Serialize(p);
            StudioProject back = ProjectSerializer.Deserialize(json);
            PageElement copy = back.Pages[0].Elements[0];
            Assert.Equal("100", copy.GetProp("Maximum"));
            Assert.Equal("volume", copy.GetProp("Tag"));
        }

        [Fact]
        public void SetPropertyCommand_GenericProp_DoUndo()
        {
            PageElement e = new PageElement();
            SetPropertyCommand cmd = new SetPropertyCommand(e, "prop:Watermark", "请输入名称");
            cmd.Do();
            Assert.Equal("请输入名称", e.GetProp("Watermark"));
            cmd.Undo();
            Assert.Equal(string.Empty, e.GetProp("Watermark"));
        }

        [Fact]
        public void NewElementTypes_AreAllowed()
        {
            string[] types = new string[]
            {
                ElementTypes.TextBlock, ElementTypes.Separator, ElementTypes.Slider,
                ElementTypes.NumberBox, ElementTypes.DatePicker, ElementTypes.Expander,
                ElementTypes.GroupBox, ElementTypes.TabControl, ElementTypes.Calendar,
                ElementTypes.RichTextBox, ElementTypes.ToggleSwitch, ElementTypes.HyperlinkButton
            };
            foreach (string t in types)
                Assert.True(ElementTypes.IsAllowed(t), t + " 未在白名单");
        }

        [Fact]
        public void PropertySchema_HasManyProps_AcrossAllGroups()
        {
            int total = 0;
            foreach (string g in SetupCraft.Studio.Panels.PropertySchema.Groups)
            {
                int n = 0;
                foreach (var d in SetupCraft.Studio.Panels.PropertySchema.OfGroup(g)) n++;
                Assert.True(n > 0, "分组为空：" + g);
                total += n;
            }
            // 2026-11-21 空壳审计：从 49 项移除 14 个"填了没用"的死属性（渲染器白名单不读），
            // 现为 35 项有效属性。阈值随之下调，但下方新测试会锁死这些死键不得回填。
            Assert.True(total >= 30, "属性数量不足：" + total);
        }

        [Fact]
        public void PropertySchema_DeadProps_Removed()
        {
            // E4 回归锁：这些键能被属性面板编辑+落盘，但渲染器（ScBuilder.ApplyExtendedProps 白名单）
            // 从不读取——是"填了没用"的空壳，已从 schema 移除，禁止回填。
            string[] dead = new string[]
            {
                "TextTrimming","TextDecoration","Watermark","PressedBackground","DisabledBackground",
                "BorderDash","Effect","DisplayMember","ValueMember","Format","ValidationRegex",
                "Condition","Transform","GroupName"
            };
            List<string> all = new List<string>();
            foreach (string g in SetupCraft.Studio.Panels.PropertySchema.Groups)
                foreach (var d in SetupCraft.Studio.Panels.PropertySchema.OfGroup(g)) all.Add(d.Key);
            foreach (string key in dead)
                Assert.DoesNotContain(key, all, StringComparer.OrdinalIgnoreCase);
        }
    }
}
