using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SetupCraft.Core.Install;
using SetupCraft.Install;
using SetupCraft.Studio.Templates;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// L1~L4 回归锁（2026-11-21，用户"看不到哪里能调用 Lua"）：
    /// 钩子常量/静态解析、复制脚本到安装目录、卸载期 Lua 钩子 fail-soft、模板示例脚本。
    /// </summary>
    public class LuaDiscoverabilityTests
    {
        // L2：静态解析脚本定义的钩子（面板展示"绑定"关系）。
        [Fact]
        public void ScriptHookParser_FindsDefinedHooks_AndIgnoresLookalikes()
        {
            string src =
                "-- function on_load(fake) 注释里不算\r\n" +
                "function on_before_install(ctx)\r\n" +
                "  Log('before')\r\n" +
                "end\r\n" +
                "function on_after_uninstall ()\r\n" +
                "end\r\n" +
                "my_on_page = function() end\r\n";
            List<string> hooks = ScriptHookParser.Parse(src);
            Assert.Equal(2, hooks.Count);
            Assert.Contains(ScriptHooks.OnBeforeInstall, hooks);
            Assert.Contains(ScriptHooks.OnAfterUninstall, hooks);
            Assert.DoesNotContain(ScriptHooks.OnLoad, hooks);   // 注释里的不算
            Assert.DoesNotContain(ScriptHooks.OnPage, hooks);   // 赋值形式不算
            Assert.Empty(ScriptHookParser.Parse(null));
        }

        // L3：卸载钩子常量齐全（旧 4 安装 + 新 2 卸载）。
        [Fact]
        public void ScriptHooks_IncludeUninstallHooks()
        {
            Assert.Equal(6, ScriptHooks.All.Length);
            Assert.Equal(4, ScriptHooks.InstallHooks.Length);
            Assert.Equal(2, ScriptHooks.UninstallHooks.Length);
            Assert.Contains(ScriptHooks.OnBeforeUninstall, ScriptHooks.All);
            Assert.Contains(ScriptHooks.OnAfterUninstall, ScriptHooks.All);
            Assert.DoesNotContain(ScriptHooks.OnBeforeUninstall, ScriptHooks.InstallHooks);
        }

        // L3：UninstallRunner 在 before/after 调用注入的 Lua 钩子（命令式钩子之前/之后）。
        [Fact]
        public void UninstallRunner_FiresLuaHooks_BeforeAndAfter()
        {
            string work = Path.Combine(Path.GetTempPath(), "sc-lua-unhook-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                UninstallManifest m = new UninstallManifest();
                m.InstallDir = work;
                m.Steps = new List<UninstallManifest.UninstallStep>();
                List<string> fired = new List<string>();
                Action<string> before = delegate(string h) { fired.Add("B:" + h); };
                Action<string> after = delegate(string h) { fired.Add("A:" + h); };
                UninstallOutcome outcome = new UninstallRunner(new TransactionRunner()).Run(m, new InstallContext(), before, after);
                Assert.True(outcome.Success);
                Assert.Equal(2, fired.Count);
                Assert.Equal("B:" + ScriptHooks.OnBeforeUninstall, fired[0]);
                Assert.Equal("A:" + ScriptHooks.OnAfterUninstall, fired[1]);
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        // L3 fail-soft：Lua 钩子抛异常不阻断卸载。
        [Fact]
        public void UninstallRunner_LuaHookThrows_StillSucceeds()
        {
            string work = Path.Combine(Path.GetTempPath(), "sc-lua-unhook2-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                UninstallManifest m = new UninstallManifest();
                m.InstallDir = work;
                m.Steps = new List<UninstallManifest.UninstallStep>();
                Action<string> boom = delegate(string h) { throw new InvalidOperationException("boom"); };
                UninstallOutcome outcome = new UninstallRunner(new TransactionRunner()).Run(m, new InstallContext(), boom, boom);
                Assert.True(outcome.Success);
                Assert.Contains(outcome.Log, delegate(string l) { return l.IndexOf("Lua 钩子", StringComparison.Ordinal) >= 0; });
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        // L4：enterprise 模板带一段真实脚本，覆盖四个钩子，开箱可见。
        [Fact]
        public void EnterpriseTemplate_HasLiveExampleScript()
        {
            SetupCraft.Studio.Project.StudioProject p = BuiltinTemplates.Create("enterprise");
            Assert.NotNull(p.Scripts);
            Assert.True(p.Scripts.Count >= 1, "enterprise 模板应带示例脚本");
            string src = p.Scripts[0].Source ?? string.Empty;
            List<string> hooks = ScriptHookParser.Parse(src);
            Assert.Contains(ScriptHooks.OnBeforeInstall, hooks);
            Assert.Contains(ScriptHooks.OnAfterInstall, hooks);
            Assert.Contains(ScriptHooks.OnBeforeUninstall, hooks);
            Assert.Contains(ScriptHooks.OnAfterUninstall, hooks);
            // 其它模板零脚本，避免示例污染最小包。
            Assert.Empty(BuiltinTemplates.Create("minimal").Scripts);
        }

        // L3：安装目录持久化脚本文件名常量稳定（卸载桥按名读取）。
        [Fact]
        public void InstallSession_ScriptsFileName_IsStable()
        {
            Assert.Equal("SCRIPTS.json", InstallSession.ScriptsFileName);
        }
    }
}
