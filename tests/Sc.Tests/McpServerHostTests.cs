using System.Collections.Generic;
using SetupCraft.Core.Serialization;
using SetupCraft.Core.Services;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// MCP stdio 服务端协议回归：initialize / ping / tools/list / tools/call / 通知 / 错误码。
    /// 核心是零 UI 依赖的 McpServerHost（Sc.Core），工具业务失败转 isError=true 而非协议错误。
    /// </summary>
    public class McpServerHostTests
    {
        private static McpServerHost NewHost()
        {
            McpServerHost h = new McpServerHost("test", "1.0");
            h.RegisterTool("echo", "回显参数 text", null, delegate(JsonValue a)
            {
                return McpToolResult.Ok("echo:" + a.GetString("text", ""));
            });
            h.RegisterTool("boom", "业务失败示例", null, delegate(JsonValue a)
            {
                return McpToolResult.Fail("业务炸了");
            });
            return h;
        }

        private static JsonValue Reply(McpServerHost h, string request)
        {
            string line = h.Handle(request);
            return line == null ? null : JsonParser.Parse(line);
        }

        [Fact]
        public void Initialize_ReturnsProtocolVersion_AndCapabilities()
        {
            JsonValue r = Reply(NewHost(), "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}");
            Assert.Equal("2.0", r.GetString("jsonrpc", ""));
            Assert.Equal(1.0, r.GetNumber("id", 0));
            JsonValue result = r.Get("result");
            Assert.Equal("2024-11-05", result.GetString("protocolVersion", ""));
            Assert.NotNull(result.Get("capabilities").Get("tools"));
            Assert.Equal("test", result.Get("serverInfo").GetString("name", ""));
        }

        [Fact]
        public void Notification_HasNoReply()
        {
            Assert.Null(NewHost().Handle("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}"));
        }

        [Fact]
        public void Ping_ReturnsEmptyResult()
        {
            JsonValue r = Reply(NewHost(), "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}");
            Assert.NotNull(r.Get("result"));
        }

        [Fact]
        public void ToolsList_IncludesRegisteredTools_WithSchema()
        {
            JsonValue r = Reply(NewHost(), "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/list\"}");
            JsonValue tools = r.Get("result").Get("tools");
            Assert.Equal(2, tools.ArrayValue.Count);
            Assert.Equal("echo", tools.ArrayValue[0].GetString("name", ""));
            Assert.Equal("object", tools.ArrayValue[0].Get("inputSchema").GetString("type", ""));
        }

        [Fact]
        public void ToolsCall_Echo_ReturnsTextContent()
        {
            JsonValue r = Reply(NewHost(),
                "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":{\"text\":\"hi\"}}}");
            JsonValue result = r.Get("result");
            Assert.Equal("echo:hi", result.Get("content").ArrayValue[0].GetString("text", ""));
            Assert.Null(result.Get("isError"));
        }

        [Fact]
        public void ToolsCall_BusinessFailure_IsErrorTrue_NotProtocolError()
        {
            JsonValue r = Reply(NewHost(),
                "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"boom\",\"arguments\":{}}}");
            Assert.Null(r.Get("error"));
            JsonValue result = r.Get("result");
            Assert.True(result.Get("isError").BoolValue);
            Assert.Equal("业务炸了", result.Get("content").ArrayValue[0].GetString("text", ""));
        }

        [Fact]
        public void UnknownTool_ReturnsInvalidParams_UnknownMethod_ReturnsMethodNotFound()
        {
            JsonValue badTool = Reply(NewHost(),
                "{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"tools/call\",\"params\":{\"name\":\"nope\"}}");
            Assert.Equal(-32602.0, badTool.Get("error").GetNumber("code", 0));
            JsonValue badMethod = Reply(NewHost(), "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"foo/bar\"}");
            Assert.Equal(-32601.0, badMethod.Get("error").GetNumber("code", 0));
        }

        [Fact]
        public void MalformedJson_ReturnsParseError()
        {
            JsonValue r = Reply(NewHost(), "{not json");
            Assert.Equal(-32700.0, r.Get("error").GetNumber("code", 0));
        }
    }
}
