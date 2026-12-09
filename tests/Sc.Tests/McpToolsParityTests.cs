using System.Collections.Generic;
using SetupCraft.Cli;
using SetupCraft.Core.Serialization;
using SetupCraft.Core.Services;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// CLI 与 MCP 颗粒度对齐：MCP 注册 10 个工具，覆盖 CLI 的 schema/run/sign 能力；
    /// studio.status 与 CLI status 等价。工具业务走同一条 StudioBuildService 链路。
    /// </summary>
    public class McpToolsParityTests
    {
        private static McpServerHost NewHost()
        {
            return McpTools.Create();
        }

        private static JsonValue Call(McpServerHost h, string request)
        {
            string line = h.Handle(request);
            return line == null ? null : JsonParser.Parse(line);
        }

        private static string ToolNames(McpServerHost h)
        {
            JsonValue r = Call(h, "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\",\"params\":{}}");
            JsonValue tools = r.Get("result").Get("tools");
            string names = "";
            foreach (JsonValue t in tools.ArrayValue)
                names += t.GetString("name", "") + ",";
            return names;
        }

        [Fact]
        public void ToolsList_HasAllTenTools()
        {
            string names = ToolNames(NewHost());
            Assert.Contains("template.list", names);
            Assert.Contains("project.schema", names);
            Assert.Contains("project.new", names);
            Assert.Contains("project.validate", names);
            Assert.Contains("project.build", names);
            Assert.Contains("package.inspect", names);
            Assert.Contains("package.verify", names);
            Assert.Contains("package.run", names);
            Assert.Contains("package.sign", names);
            Assert.Contains("studio.status", names);
        }

        [Fact]
        public void ProjectSchema_ReturnsRealProjectJson()
        {
            JsonValue r = Call(NewHost(),
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"project.schema\",\"arguments\":{}}}");
            JsonValue result = r.Get("result");
            string text = result.Get("content").ArrayValue[0].GetString("text", "");
            Assert.Contains("appName", text);
            Assert.Contains("pages", text);
        }

        [Fact]
        public void StudioStatus_ReportsToolCount()
        {
            JsonValue r = Call(NewHost(),
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"studio.status\",\"arguments\":{}}}");
            string text = r.Get("result").Get("content").ArrayValue[0].GetString("text", "");
            Assert.Contains("工具数=10", text);
        }
    }
}
