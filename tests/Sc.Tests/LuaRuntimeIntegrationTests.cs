using System;
using System.IO;
using System.Text;
using SetupCraft.Launcher.Wpf;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// Lua 与宿主运行时集成（"强绑定"实证）：SetupRuntime.Load 读 SCRIPTS.json →
    /// 受约束引擎加载脚本 → on_load/on_before_install 钩子执行 → SetVar/Log 作用到页面上下文。
    /// </summary>
    public class LuaRuntimeIntegrationTests
    {
        private static void WriteWork(string work, string lua)
        {
            WriteWorkMulti(work, new[] { lua });
        }

        private static void WriteWork(string work, string lua, string dirOverride)
        {
            WriteWorkMulti(work, new[] { lua }, dirOverride);
        }

        private static void WriteWorkWithPages(string work, string lua)
        {
            StudioProject p = new StudioProject();
            p.AppName = "LuaDemo"; p.AppVersion = "1.0"; p.Publisher = "Acme";
            for (int i = 0; i < 2; i++)
            {
                PageModel pg = new PageModel();
                pg.Id = "page" + i; pg.Title = "P" + i; pg.DesignWidth = 640; pg.DesignHeight = 440;
                p.Pages.Add(pg);
            }
            File.WriteAllText(Path.Combine(work, "MANIFEST.json"), StudioBuildService.BuildManifestForTest(p), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(work, "PAGES.json"), StudioBuildService.PagesJsonForTest(p), new UTF8Encoding(false));
            string scripts = "{\"scripts\":[{\"name\":\"s\",\"source\":" + ToJsonString(lua) + "}]}";
            File.WriteAllText(Path.Combine(work, "SCRIPTS.json"), scripts, new UTF8Encoding(false));
        }

        private static void WriteWorkMulti(string work, string[] scripts)
        {
            WriteWorkMulti(work, scripts, null);
        }

        private static void WriteWorkMulti(string work, string[] scripts, string dirOverride)
        {
            StudioProject p = new StudioProject();
            p.AppName = "LuaDemo";
            p.AppVersion = "1.0";
            p.Publisher = "Acme";
            File.WriteAllText(Path.Combine(work, "MANIFEST.json"),
                StudioBuildService.BuildManifestForTest(p), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(work, "PAGES.json"),
                StudioBuildService.PagesJsonForTest(p), new UTF8Encoding(false));
            // SCRIPTS.json 形态与 PackageBuilder 写入 / bootstrap 释放的一致。
            StringBuilder sb = new StringBuilder("{\"scripts\":[");
            for (int i = 0; i < scripts.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"name\":\"s").Append(i).Append("\",\"source\":").Append(ToJsonString(scripts[i])).Append('}');
            }
            sb.Append("]}");
            File.WriteAllText(Path.Combine(work, "SCRIPTS.json"), sb.ToString(), new UTF8Encoding(false));
            if (!string.IsNullOrEmpty(dirOverride))
                File.WriteAllText(Path.Combine(work, "bootstrap.info"), "dirOverride=" + dirOverride, new UTF8Encoding(false));
        }

        private static string ToJsonString(string s)
        {
            return "\"" + (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"")
                .Replace("\r", "\\r").Replace("\n", "\\n") + "\"";
        }

        [Fact]
        public void Load_ExecutesOnLoad_WritesVariableAndLog()
        {
            string work = Path.Combine(Path.GetTempPath(), "sc-lua-rt-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(work);
                WriteWork(work,
                    "function on_load() SetVar('LuaRan','YES'); Log('LUA_MARKER') end");

                SetupRuntime rt = SetupRuntime.Load(work);
                object v = rt.Context.GetVariable("LuaRan");
                Assert.NotNull(v);
                Assert.Equal("YES", v.ToString());
                Assert.Contains("LUA_MARKER", rt.Context.Log);
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        [Fact]
        public void OnBeforeInstall_CanRequestCapability_IntoPendingQueue()
        {
            string work = Path.Combine(Path.GetTempPath(), "sc-lua-cap-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(work);
                WriteWork(work,
                    "function on_before_install() Capability('ensureDir','{\"path\":\"C:/x\"}') end");

                SetupRuntime rt = SetupRuntime.Load(work);
                rt.StartInstall(); // 触发 on_before_install → pending 能力 → 并入计划
                object pending = rt.Context.GetVariable(
                    SetupCraft.Core.Install.CapabilityCatalog.PendingVarPrefix + "ensureDir");
                Assert.NotNull(pending);
                Assert.Contains("C:/x", pending.ToString());
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        [Fact]
        public void MultipleScripts_AllOnLoadHooksExecute_InRealRuntime()
        {
            // 多脚本工程端到端：每段脚本的 on_load 都要执行（回归"前段脚本被覆盖"真 bug）。
            string work = Path.Combine(Path.GetTempPath(), "sc-lua-multi-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(work);
                WriteWorkMulti(work, new[] {
                    "function on_load() SetVar('S1','yes') end",
                    "function on_load() SetVar('S2','yes') end",
                    "function on_load() SetVar('S3','yes') end"
                });
                SetupRuntime rt = SetupRuntime.Load(work);
                Assert.Equal("yes", rt.Context.GetVariable("S1") == null ? null : rt.Context.GetVariable("S1").ToString());
                Assert.Equal("yes", rt.Context.GetVariable("S2") == null ? null : rt.Context.GetVariable("S2").ToString());
                Assert.Equal("yes", rt.Context.GetVariable("S3") == null ? null : rt.Context.GetVariable("S3").ToString());
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        [Fact]
        public void HookThrowingError_DoesNotAbortInstall()
        {
            // on_before_install 抛 error()：安装流程必须继续（fail-soft），只记日志、不向宿主抛。
            string work = Path.Combine(Path.GetTempPath(), "sc-lua-err-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(work);
                WriteWork(work, "function on_before_install() error('boom') end");
                SetupRuntime rt = SetupRuntime.Load(work);
                Exception thrown = null;
                try { rt.StartInstall(); } catch (Exception ex) { thrown = ex; }
                Assert.Null(thrown);
                Assert.Contains("boom", rt.Context.Log);
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        [Fact]
        public void InfiniteLoopScript_DoesNotBlockLoad_RecordsTimeout()
        {
            string work = Path.Combine(Path.GetTempPath(), "sc-lua-loop-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(work);
                WriteWork(work, "function on_load() while true do end end");

                SetupRuntime rt = SetupRuntime.Load(work);
                // 死循环脚本被 2 秒护栏中断，Load 不被卡死，且日志记超时（不中断安装）。
                Assert.Contains("超时", rt.Context.Log);
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        [Fact]
        public void OnPage_FiresWithCurrentPageId_OnNavigation()
        {
            // on_page 钩子在翻页时被调用，收到当前页 id（此前零测试）。
            string work = Path.Combine(Path.GetTempPath(), "sc-lua-page-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(work);
                WriteWorkWithPages(work, "function on_page(id) SetVar('SEEN_PAGE', id or '') end");
                SetupRuntime rt = SetupRuntime.Load(work);
                string before = rt.CurrentPage == null ? string.Empty : rt.CurrentPage.Id;
                Assert.Equal("page0", before);
                rt.Context.NextCommand.Execute(null); // 翻到 page1 → 触发 on_page
                object v = rt.Context.GetVariable("SEEN_PAGE");
                Assert.NotNull(v);
                Assert.Equal("page1", v.ToString()); // on_page 收到的是新页 id
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        [Fact]
        public void OnAfterInstall_FiresWithSuccess_OnCompletion()
        {
            // on_after_install 钩子在安装完成后被调用，收到 "success"/"failed"（此前零测试）。
            string work = Path.Combine(Path.GetTempPath(), "sc-lua-after-" + Guid.NewGuid().ToString("N"));
            string installDir = Path.Combine(Path.GetTempPath(), "sc-lua-after-target-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(work);
                WriteWork(work, "function on_after_install(status) SetVar('AFTER_STATUS', status or '') end", installDir);
                SetupRuntime rt = SetupRuntime.Load(work);
                InstallOutcome outcome = rt.StartInstall();
                Assert.True(outcome.Success, outcome.Error);
                object v = rt.Context.GetVariable("AFTER_STATUS");
                Assert.NotNull(v);
                Assert.Equal("success", v.ToString());
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
                try { Directory.Delete(installDir, true); } catch { }
            }
        }
    }
}
