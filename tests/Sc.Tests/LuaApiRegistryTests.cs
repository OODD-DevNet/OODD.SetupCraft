using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SetupCraft.Core.Events;
using SetupCraft.Scripting;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// U4/U5 回归锁：API 注册表单一真源、扩展 API 注入沙箱、文档生成确定性。
    /// </summary>
    public class LuaApiRegistryTests
    {
        // U5：注册表覆盖所有 API（原 9 + 扩展 8），名称唯一、副作用级别合法。
        [Fact]
        public void Registry_AllApis_DeterministicAndUnique()
        {
            Assert.True(LuaApiRegistry.Count >= 17);
            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (LuaApiDescriptor d in LuaApiRegistry.All())
            {
                Assert.True(names.Add(d.Name), "重复 API：" + d.Name);
                Assert.False(string.IsNullOrEmpty(d.Category));
                Assert.False(string.IsNullOrEmpty(d.Signature));
                Assert.Contains(d.SideEffect, new[] { "none", "read", "write", "ui" });
                Assert.Same(d, LuaApiRegistry.Find(d.Name.ToUpperInvariant()));
            }
            Assert.Null(LuaApiRegistry.Find("no_such_api"));
        }

        // U4：注册表装配的 LuaHostApi 含扩展委托，注入沙箱后脚本可调用 UI/事件/状态 API。
        [Fact]
        public void Registry_CreateApi_ExtensionsCallableFromLua()
        {
            EventContext ctx = new EventContext();
            ctx.Event = "interacted";
            ctx.ComponentId = "btn-1";
            LuaApiBindings b = new LuaApiBindings(ctx);
            List<string> hits = new List<string>();
            b.UiSetPropHook = delegate(string id, string p, string v) { hits.Add("prop:" + id + ":" + p + "=" + v); };
            b.EventRegisterHook = delegate(string e, string h) { hits.Add("on:" + e + ":" + h); };
            b.StateReader = delegate(string k) { return k == "phase" ? "installing" : ""; };
            LuaHostApi api = LuaApiRegistry.CreateApi(b);

            LuaEngine engine = new LuaEngine(api);
            LuaRunResult r = engine.Execute(
                "UiSetProp('statusText','Text','OK')\r\n" +
                "OnEvent('click','onClick')\r\n" +
                "SetVar('phaseSeen', GetState('phase'))\r\n");
            Assert.True(r.Success, r.Error);
            Assert.Contains("prop:statusText:Text=OK", hits);
            Assert.Contains("on:click:onClick", hits);
            Assert.Equal("installing", ctx.Var("phaseSeen", ""));
        }

        // U5：文档生成包含全部 API 名称且两次调用字节一致（确定性）。
        [Fact]
        public void Exporter_DocumentContainsAllApis_AndDeterministic()
        {
            string doc = LuaApiExporter.Build();
            foreach (LuaApiDescriptor d in LuaApiRegistry.All())
                Assert.Contains("| " + d.Name + " |", doc);
            Assert.Equal(doc, LuaApiExporter.Build());
            Assert.Contains("sc lua.api", doc);
        }

        // U5/U8：随包手册必须与注册表生成结果逐字一致，杜绝"改了注册表忘了同步文档"的漂移。
        [Fact]
        public void Exporter_ShippedDocument_MatchesRegistry()
        {
            string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "docs", "SetupCraft-Lua-API手册.md"));
            if (!File.Exists(path)) return; // 非仓库布局（CI 拷贝输出）下跳过，避免路径脆弱
            string shipped = File.ReadAllText(path, new UTF8Encoding(false));
            string generated = LuaApiExporter.Build();
            Assert.Equal(
                generated.Replace("\r\n", "\n").TrimEnd(),
                shipped.Replace("\r\n", "\n").TrimEnd());
        }
    }
}
