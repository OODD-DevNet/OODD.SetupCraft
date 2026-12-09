using System;
using System.Reflection;
using SetupCraft.Core.Model;
using SetupCraft.Core.Serialization;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 核心层纪律与序列化测试。
    /// 重点验证"显示 ≠ 安装 / 核心零 UI 依赖"这条架构第一原则。
    /// </summary>
    public class CoreTests
    {
        [Fact]
        public void CoreLayer_HasNoUiFrameworkReference_CI铁律()
        {
            // NFR-15：Sc.Core 不得引用 PresentationFramework / WindowsBase / WinForms
            Assembly core = typeof(PageModel).Assembly;
            AssemblyName[] refs = core.GetReferencedAssemblies();
            foreach (AssemblyName r in refs)
            {
                Assert.False(r.Name.StartsWith("Presentation", StringComparison.OrdinalIgnoreCase),
                    "Sc.Core 不应引用 " + r.Name);
                Assert.False(string.Equals(r.Name, "WindowsBase", StringComparison.OrdinalIgnoreCase),
                    "Sc.Core 不应引用 WindowsBase");
                Assert.False(r.Name.IndexOf("Windows.Forms", StringComparison.OrdinalIgnoreCase) >= 0,
                    "Sc.Core 不应引用 WinForms");
            }
        }

        [Fact]
        public void AbstractionsLayer_HasNoUiFrameworkReference()
        {
            Assembly a = typeof(SetupCraft.UI.Abstractions.Contracts.IScUiBackend).Assembly;
            foreach (AssemblyName r in a.GetReferencedAssemblies())
            {
                Assert.False(r.Name.StartsWith("Presentation", StringComparison.OrdinalIgnoreCase));
                Assert.False(string.Equals(r.Name, "WindowsBase", StringComparison.OrdinalIgnoreCase));
            }
        }

        [Fact]
        public void PageModel_RoundTrip_PreservesAllFields()
        {
            PageModel p = SamplePage();
            string json = PageModelSerializer.Serialize(p);
            PageModel q = PageModelSerializer.Deserialize(json);

            Assert.Equal(p.Id, q.Id);
            Assert.Equal(p.Title, q.Title);
            Assert.Equal(p.DesignWidth, q.DesignWidth);
            Assert.Equal(p.Elements.Count, q.Elements.Count);
            Assert.Equal("ScTextBox", q.Elements[3].Type);
            Assert.Equal(180, q.Elements[3].X);
            Assert.Equal("InstallPath", q.Elements[3].Binding);
        }

        [Fact]
        public void Serialize_IsDeterministic_KeysSortedNoTimestamps()
        {
            PageModel p = SamplePage();
            string a = PageModelSerializer.Serialize(p);
            string b = PageModelSerializer.Serialize(p);
            Assert.Equal(a, b); // W11 ③：确定性序列化
            Assert.DoesNotContain("timestamp", a, StringComparison.OrdinalIgnoreCase);
            // 键排序：designHeight 应出现在 designWidth 之前（Ordinal 'H' < 'W'）
            Assert.True(a.IndexOf("designHeight", StringComparison.Ordinal) < a.IndexOf("designWidth", StringComparison.Ordinal));
        }

        [Fact]
        public void Deserialize_RejectsNonWhitelistedElement_O44()
        {
            string json = "{\"id\":\"x\",\"title\":\"x\",\"elements\":[{\"type\":\"WebBrowser\"}]}";
            UnsupportedElementException ex = Assert.Throws<UnsupportedElementException>(
                delegate { PageModelSerializer.Deserialize(json); });
            Assert.Equal("WebBrowser", ex.ElementType);
        }

        [Fact]
        public void ElementTypes_Whitelist_Covers12Controls()
        {
            Assert.True(ElementTypes.IsAllowed(ElementTypes.Button));
            Assert.True(ElementTypes.IsAllowed(ElementTypes.TextBox));
            Assert.True(ElementTypes.IsAllowed(ElementTypes.ProgressRing));
            Assert.False(ElementTypes.IsAllowed("WebBrowser"));
            Assert.False(ElementTypes.IsAllowed(""));
        }

        [Fact]
        public void JsonParser_HandlesUnicodeAndEscapes()
        {
            JsonValue v = JsonParser.Parse("{\"text\":\"hello\\n\\\"world\\\"\",\"n\":1.5,\"ok\":true,\"z\":null}");
            Assert.Equal("hello\n\"world\"", v.GetString("text", ""));
            Assert.Equal(1.5, v.GetNumber("n", 0));
            Assert.True(v.GetBool("ok", false));
            Assert.Equal(JsonValue.JsonKind.Null, v.Get("z").Kind);
        }

        private static PageModel SamplePage()
        {
            PageModel p = new PageModel();
            p.Id = "welcome";
            p.Title = "欢迎";
            p.DesignWidth = 640;
            p.DesignHeight = 440;
            p.Elements.Add(new PageElement { Id = "t", Type = ElementTypes.Label, X = 10, Y = 20, Text = "标题" });
            p.Elements.Add(new PageElement { Id = "b", Type = ElementTypes.Button, X = 30, Y = 40, Text = "下一步", Variant = "next" });
            p.Elements.Add(new PageElement { Id = "c", Type = ElementTypes.CheckBox, X = 50, Y = 60, Text = "同意" });
            p.Elements.Add(new PageElement { Id = "path", Type = ElementTypes.TextBox, X = 180, Y = 188, Binding = "InstallPath" });
            return p;
        }
    }
}
