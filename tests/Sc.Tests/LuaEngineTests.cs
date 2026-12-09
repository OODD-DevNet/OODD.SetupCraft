using System;
using System.Collections.Generic;
using SetupCraft.Scripting;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// Lua 引擎回归：基本执行、双向互操作（Lua→宿主 API、宿主→Lua 钩子）、
    /// 死循环超时护栏、沙箱隔离（io/os 不可用）。
    /// </summary>
    public class LuaEngineTests
    {
        private static LuaHostApi Api(List<string> logs, Dictionary<string, string> vars)
        {
            LuaHostApi api = new LuaHostApi();
            api.Log = delegate(string m) { logs.Add(m); };
            api.GetVar = delegate(string n) { string v; return vars.TryGetValue(n, out v) ? v : string.Empty; };
            api.SetVar = delegate(string n, string v) { vars[n] = v; };
            api.Capability = delegate(string k, string p) { return k == "run"; };
            api.UiText = delegate(string k) { return k == "hello" ? "你好" : k; };
            return api;
        }

        [Fact]
        public void Execute_BasicArithmetic_AndHostLog()
        {
            List<string> logs = new List<string>();
            LuaEngine e = new LuaEngine(Api(logs, new Dictionary<string, string>()));
            LuaRunResult r = e.Execute("Log('sum=' .. (1+2))");
            Assert.True(r.Success, r.Error);
            Assert.Contains("sum=3", logs);
        }

        [Fact]
        public void LuaToHost_SetVarGetVar_UiText_Interop()
        {
            Dictionary<string, string> vars = new Dictionary<string, string>();
            LuaEngine e = new LuaEngine(Api(new List<string>(), vars));
            LuaRunResult r = e.Execute("SetVar('App','MyApp'); Log(GetVar('App')); Log(UiText('hello'))");
            Assert.True(r.Success, r.Error);
            Assert.Equal("MyApp", vars["App"]);
        }

        [Fact]
        public void HostToLua_CallHook_WithArgs()
        {
            Dictionary<string, string> vars = new Dictionary<string, string>();
            LuaEngine e = new LuaEngine(Api(new List<string>(), vars));
            LuaRunResult loaded = e.Load("function on_before_install(a, b) SetVar('hook', a .. '|' .. b) end");
            Assert.True(loaded.Success, loaded.Error);
            LuaRunResult r = e.CallHook("on_before_install", "X", "Y");
            Assert.True(r.Success, r.Error);
            Assert.Equal("X|Y", vars["hook"]);
        }

        [Fact]
        public void CallHook_MissingFunction_NoError()
        {
            LuaEngine e = new LuaEngine(Api(new List<string>(), new Dictionary<string, string>()));
            LuaRunResult r = e.CallHook("not_defined");
            Assert.True(r.Success);
            Assert.False(r.LimitHit);
        }

        [Fact]
        public void InfiniteLoop_IsAbortedByTimeout()
        {
            LuaEngine e = new LuaEngine(Api(new List<string>(), new Dictionary<string, string>()));
            // while true do end —— 纯 CPU 死循环，必须在 2 秒护栏内被 Abort。
            LuaRunResult r = e.Execute("while true do end");
            Assert.False(r.Success);
            Assert.True(r.LimitHit, "死循环应被超时护栏判定为 LimitHit");
            Assert.Contains("超时", r.Error);
        }

        [Fact]
        public void Sandbox_IOAndOS_AreUnavailable()
        {
            List<string> logs = new List<string>();
            LuaEngine e = new LuaEngine(Api(logs, new Dictionary<string, string>()));
            // io/os 库已被裁剪，调用应报错而非真的写文件/执行命令。
            LuaRunResult r = e.Execute("os.execute('echo HACKED')");
            Assert.False(r.Success, "沙箱应拒绝 os.execute");
            LuaRunResult r2 = e.Execute("io.open('C:/hack.txt','w')");
            Assert.False(r2.Success, "沙箱应拒绝 io.open");
        }

        [Fact]
        public void MultipleScripts_AllHooksFire_NoOverwrite()
        {
            // 多脚本工程：每段脚本的 on_load 都要被调用（旧版 _loaded 被最后一段覆盖致前段失效）。
            Dictionary<string, string> vars = new Dictionary<string, string>();
            List<string> logs = new List<string>();
            LuaEngine e = new LuaEngine(Api(logs, vars));
            Assert.True(e.Load("function on_load() SetVar('first','1') end").Success);
            Assert.True(e.Load("function on_load() SetVar('second','2') end").Success);
            Assert.True(e.Load("function on_load() SetVar('third','3') end").Success);
            LuaRunResult r = e.CallHook("on_load");
            Assert.True(r.Success, r.Error);
            Assert.Equal("1", vars["first"]);
            Assert.Equal("2", vars["second"]);
            Assert.Equal("3", vars["third"]);
        }

        [Fact]
        public void MultipleScripts_HookDefinedInOneScript_OthersWithoutIt_NoError()
        {
            // 只有中间脚本定义了 on_before_install，调用应成功且只触发它。
            Dictionary<string, string> vars = new Dictionary<string, string>();
            LuaEngine e = new LuaEngine(Api(new List<string>(), vars));
            Assert.True(e.Load("SetVar('a','1')").Success);
            Assert.True(e.Load("function on_before_install(x) SetVar('mid', x) end").Success);
            Assert.True(e.Load("SetVar('c','3')").Success);
            LuaRunResult r = e.CallHook("on_before_install", "OK");
            Assert.True(r.Success, r.Error);
            Assert.Equal("OK", vars["mid"]);
        }

        [Fact]
        public void HookThrowingError_ReturnsFailure_ButDoesNotThrowToHost()
        {
            // 钩子内部 error() 应被捕获为 LuaRunResult.Success=false，绝不向宿主抛异常
            // （宿主的 CallLuaHook 依赖此契约做 fail-soft，不中断安装）。
            LuaEngine e = new LuaEngine(Api(new List<string>(), new Dictionary<string, string>()));
            Assert.True(e.Load("function on_load() error('boom') end").Success);
            LuaRunResult r = e.CallHook("on_load");
            Assert.False(r.Success);
            Assert.Contains("boom", r.Error);
            Assert.False(r.LimitHit);
        }

        [Fact]
        public void Sandbox_CoversDebugRequireLoadAndDofile()
        {
            // 沙箱覆盖不止 io/os：debug/require/load/dofile 这些能触达宿主/动态代码执行的入口也应不可用。
            // 注：coroutine 是纯语言特性（不触达系统），Preset_SoftSandbox 允许它，不计入攻击面。
            LuaEngine e = new LuaEngine(Api(new List<string>(), new Dictionary<string, string>()));
            string[] attacks = {
                "debug.getregistry()",
                "require('os')",
                "load('return 1')()",
                "dofile('x.lua')"
            };
            foreach (string a in attacks)
            {
                LuaRunResult r = e.Execute(a);
                Assert.False(r.Success, "沙箱应拒绝: " + a);
            }
        }

        [Fact]
        public void ConfiguredTimeout_OverridesDefault()
        {
            // 用户自定义超时 200ms：死循环应在约 200ms 被中断（而非默认 2s）。
            LuaEngine e = new LuaEngine(Api(new List<string>(), new Dictionary<string, string>()));
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            LuaRunResult r = e.Execute("while true do end", 200, 0);
            sw.Stop();
            Assert.False(r.Success);
            Assert.True(r.LimitHit);
            Assert.Contains("200ms", r.Error);
            Assert.True(sw.ElapsedMilliseconds < 1500, "自定义 200ms 超时不应等满默认 2s（实际 " + sw.ElapsedMilliseconds + "ms）");
        }

        [Fact]
        public void ConfiguredMemoryLimit_AbortsOnHeapGrowth()
        {
            // 用户自定义内存上限 2MB：脚本快速分配大表应在超限后被中断（soft limit）。
            LuaEngine e = new LuaEngine(Api(new List<string>(), new Dictionary<string, string>()));
            LuaRunResult r = e.Execute("local t={} for i=1,200000 do t[i]=string.rep('x',64) end", 0, 2);
            Assert.False(r.Success);
            Assert.True(r.LimitHit);
            Assert.Contains("内存超限", r.Error);
        }

        [Fact]
        public void NegativeMemoryLimit_MeansUnlimited()
        {
            // MaxMemoryMb<0 = 不限：短脚本应正常成功（不被内存护栏误杀）。
            LuaEngine e = new LuaEngine(Api(new List<string>(), new Dictionary<string, string>()));
            e.DefaultMaxMemoryMb = -1;
            LuaRunResult r = e.Execute("local s = 'ok'", 0, -1);
            Assert.True(r.Success, r.Error);
        }

        [Fact]
        public void DefaultMemoryLimit_DoesNotKillNormalScript()
        {
            // "敢用"信心锁：默认 128MB 是进程托管堆增量的 soft 护栏，
            // 正常脚本内适度且保留引用的分配（这里约 2MB 字符串 + 表开销）必须正常完成，
            // 护栏只拦真正跑飞，不误伤普通脚本。防止将来把默认值改得过激。
            LuaEngine e = new LuaEngine(Api(new List<string>(), new Dictionary<string, string>()));
            LuaRunResult r = e.Execute("local t={} for i=1,60000 do t[i]=string.rep('y',32) end; Log('done')");
            Assert.True(r.Success, r.Error);
            Assert.False(r.LimitHit);
        }

        [Fact]
        public void ScriptLimits_RoundTripThroughProjectJson()
        {
            SetupCraft.Studio.Project.StudioProject p = new SetupCraft.Studio.Project.StudioProject();
            p.Scripts.Add(new SetupCraft.Core.Install.ScriptEntry
            {
                Name = "s", Source = "Log('x')", TimeoutMs = 3500, MaxMemoryMb = 256
            });
            string json = SetupCraft.Studio.Project.ProjectSerializer.Serialize(p);
            SetupCraft.Studio.Project.StudioProject p2 = SetupCraft.Studio.Project.ProjectSerializer.Deserialize(json);
            Assert.Single(p2.Scripts);
            Assert.Equal(3500, p2.Scripts[0].TimeoutMs);
            Assert.Equal(256, p2.Scripts[0].MaxMemoryMb);
        }

        [Fact]
        public void CapabilityBridge_OnlyWhiteListKinds()
        {
            Dictionary<string, string> vars = new Dictionary<string, string>();
            LuaEngine e = new LuaEngine(Api(new List<string>(), vars));
            LuaRunResult r = e.Execute(
                "if Capability('run','{}') then SetVar('c','yes') else SetVar('c','no') end; " +
                "if Capability('evil','{}') then SetVar('d','yes') else SetVar('d','no') end");
            Assert.True(r.Success, r.Error);
            Assert.Equal("yes", vars["c"]);
            Assert.Equal("no", vars["d"]); // 白名单外的 kind 被宿主 Capability 回调拒绝
        }
    }
}
