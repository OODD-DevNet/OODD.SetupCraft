using System;
using System.Collections.Generic;
using SetupCraft.Core.Serialization;

namespace SetupCraft.Core.Services
{
    /// <summary>
    /// 极简 MCP（Model Context Protocol）服务端：JSON-RPC 2.0 over 一行一 JSON 的传输。
    /// 零第三方依赖（net40 无 System.Text.Json），复用仓库自研 JsonValue/JsonParser/JsonWriter。
    /// 宿主只负责注册工具，不持工程状态——工具闭包自己访问所需服务。
    /// </summary>
    public interface IMcpServerTransport
    {
        string ReadLine();
        void WriteLine(string line);
    }

    /// <summary>stdio 传输：Console.In/Out，一行一 JSON。进程被 AI 客户端以子进程拉起。</summary>
    public sealed class StdioMcpServerTransport : IMcpServerTransport
    {
        public string ReadLine() { return Console.In.ReadLine(); }
        public void WriteLine(string line) { Console.Out.WriteLine(line); Console.Out.Flush(); }
    }

    /// <summary>工具调用结果：isError=true 表示"工具业务失败"（非协议错误）。</summary>
    public sealed class McpToolResult
    {
        public bool IsError { get; set; }
        public string Text { get; set; }
        public static McpToolResult Ok(string text) { return new McpToolResult { IsError = false, Text = text ?? string.Empty }; }
        public static McpToolResult Fail(string text) { return new McpToolResult { IsError = true, Text = text ?? string.Empty }; }
    }

    public sealed class McpServerHost
    {
        private sealed class Tool
        {
            public string Name;
            public string Description;
            public JsonValue InputSchema;
            public Func<JsonValue, McpToolResult> Handler;
        }

        private readonly List<Tool> _tools = new List<Tool>();
        private readonly string _serverName;
        private readonly string _serverVersion;

        public McpServerHost(string serverName, string serverVersion)
        {
            _serverName = serverName ?? "setupcraft";
            _serverVersion = serverVersion ?? "1.0";
        }

        /// <summary>注册工具；重复 Id 后到者忽略（与仓库其它静态注册表同约定）。</summary>
        public void RegisterTool(string name, string description, JsonValue inputSchema,
            Func<JsonValue, McpToolResult> handler)
        {
            if (string.IsNullOrEmpty(name) || handler == null) return;
            foreach (Tool t in _tools) if (string.Equals(t.Name, name, StringComparison.Ordinal)) return;
            JsonValue schema = inputSchema;
            if (schema == null)
            {
                schema = JsonValue.OfObject();
                schema.Set("type", JsonValue.OfString("object"));
            }
            _tools.Add(new Tool { Name = name, Description = description ?? string.Empty,
                InputSchema = schema, Handler = handler });
        }

        public int ToolCount { get { return _tools.Count; } }

        /// <summary>处理一条请求，返回应答 JSON 行；通知（无 id）返回 null 表示不发送应答。</summary>
        public string Handle(string requestLine)
        {
            if (string.IsNullOrWhiteSpace(requestLine)) return null;
            JsonValue req;
            try { req = JsonParser.Parse(requestLine); }
            catch (Exception ex) { return Error(null, -32700, "解析 JSON 失败：" + ex.Message); }

            JsonValue id = req.Get("id");
            bool isNotification = id == null || id.Kind == JsonValue.JsonKind.Null;
            string method = req.GetString("method", string.Empty);
            JsonValue parameters = req.Get("params");

            if (method == "initialize")
            {
                JsonValue result = JsonValue.OfObject();
                result.Set("protocolVersion", JsonValue.OfString("2024-11-05"));
                JsonValue caps = JsonValue.OfObject();
                caps.Set("tools", JsonValue.OfObject());
                result.Set("capabilities", caps);
                JsonValue info = JsonValue.OfObject();
                info.Set("name", JsonValue.OfString(_serverName));
                info.Set("version", JsonValue.OfString(_serverVersion));
                result.Set("serverInfo", info);
                return Reply(id, result);
            }
            if (method == "notifications/initialized" || method == "initialized") return null;
            if (method == "ping") return Reply(id, JsonValue.OfObject());

            if (method == "tools/list")
            {
                JsonValue tools = JsonValue.OfArray();
                foreach (Tool t in _tools)
                {
                    JsonValue item = JsonValue.OfObject();
                    item.Set("name", JsonValue.OfString(t.Name));
                    item.Set("description", JsonValue.OfString(t.Description));
                    item.Set("inputSchema", t.InputSchema);
                    tools.Add(item);
                }
                JsonValue result = JsonValue.OfObject();
                result.Set("tools", tools);
                return Reply(id, result);
            }

            if (method == "tools/call")
            {
                string name = parameters == null ? string.Empty : parameters.GetString("name", string.Empty);
                JsonValue arguments = parameters == null ? null : parameters.Get("arguments");
                Tool found = null;
                foreach (Tool t in _tools) if (string.Equals(t.Name, name, StringComparison.Ordinal)) { found = t; break; }
                if (found == null) return Error(id, -32602, "未知工具：" + name);
                McpToolResult r;
                try { r = found.Handler(arguments ?? JsonValue.OfObject()); }
                catch (Exception ex) { r = McpToolResult.Fail("工具执行异常：" + ex.Message); }
                JsonValue contentItem = JsonValue.OfObject();
                contentItem.Set("type", JsonValue.OfString("text"));
                contentItem.Set("text", JsonValue.OfString(r.Text));
                JsonValue content = JsonValue.OfArray();
                content.Add(contentItem);
                JsonValue result = JsonValue.OfObject();
                result.Set("content", content);
                if (r.IsError) result.Set("isError", JsonValue.OfBool(true));
                return Reply(id, result);
            }

            return Error(id, -32601, "未知方法：" + method);
        }

        /// <summary>阻塞式服务循环，直到输入流结束。</summary>
        public void Serve(IMcpServerTransport transport)
        {
            while (true)
            {
                string line = transport.ReadLine();
                if (line == null) return;
                string reply = Handle(line);
                if (reply != null) transport.WriteLine(reply);
            }
        }

        private static string Reply(JsonValue id, JsonValue result)
        {
            JsonValue root = JsonValue.OfObject();
            root.Set("jsonrpc", JsonValue.OfString("2.0"));
            root.Set("id", id ?? JsonValue.Null());
            root.Set("result", result);
            return JsonWriter.ToJson(root);
        }

        private static string Error(JsonValue id, int code, string message)
        {
            JsonValue err = JsonValue.OfObject();
            err.Set("code", JsonValue.OfNumber(code));
            err.Set("message", JsonValue.OfString(message));
            JsonValue root = JsonValue.OfObject();
            root.Set("jsonrpc", JsonValue.OfString("2.0"));
            root.Set("id", id ?? JsonValue.Null());
            root.Set("error", err);
            return JsonWriter.ToJson(root);
        }
    }
}
