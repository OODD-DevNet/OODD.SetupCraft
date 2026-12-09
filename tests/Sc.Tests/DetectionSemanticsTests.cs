using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Launcher.Wpf;
using SetupCraft.Scripting;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// v1.3.4 检测语义：不扩展 PlanCondition（不加 fileExists/regExists），
    /// 由宿主 API 的只读探测函数 + 脚本 SetVar 写变量，when 在运行期 Compile 消费。
    /// 覆盖：沙箱探测 API、宿主未提供时的降级、探测变量贯通 when 裁剪（含断链回归）。
    /// </summary>
    public class DetectionSemanticsTests
    {
        private static LuaHostApi ApiWithProbes(Dictionary<string, string> vars)
        {
            LuaHostApi api = new LuaHostApi();
            api.Log = delegate(string m) { };
            api.GetVar = delegate(string n) { string v; return vars.TryGetValue(n, out v) ? v : string.Empty; };
            api.SetVar = delegate(string n, string v) { vars[n] = v; };
            api.FileExists = delegate(string p) { return p == "C:/marker.txt"; };
            api.RegExists = delegate(string k, string v) { return k == "HKLM\\Software\\Acme" && v == "Installed"; };
            return api;
        }

        [Fact]
        public void LuaProbeApi_FileExistsAndRegExists_WriteBoolToVariable()
        {
            Dictionary<string, string> vars = new Dictionary<string, string>();
            LuaEngine e = new LuaEngine(ApiWithProbes(vars));
            LuaRunResult r = e.Execute(
                "SetVar('f1', tostring(FileExists('C:/marker.txt')));" +
                "SetVar('f2', tostring(FileExists('C:/none.txt')));" +
                "SetVar('r1', tostring(RegExists('HKLM\\\\Software\\\\Acme','Installed')));" +
                "SetVar('r2', tostring(RegExists('HKCU\\\\None','x')))");
            Assert.True(r.Success, r.Error);
            Assert.Equal("true", vars["f1"]);
            Assert.Equal("false", vars["f2"]);
            Assert.Equal("true", vars["r1"]);
            Assert.Equal("false", vars["r2"]);
        }

        [Fact]
        public void LuaProbeApi_WhenHostOmitsProbes_ReturnsFalse_NoThrow()
        {
            // 宿主未提供探测委托时（如纯 Core 调用方）安全返回 false，不崩、不误判为存在。
            Dictionary<string, string> vars = new Dictionary<string, string>();
            LuaHostApi api = new LuaHostApi();
            api.SetVar = delegate(string n, string v) { vars[n] = v; };
            LuaEngine e = new LuaEngine(api);
            LuaRunResult r = e.Execute(
                "SetVar('f', tostring(FileExists('anything')));" +
                "SetVar('r', tostring(RegExists('HKLM\\\\x','y')))");
            Assert.True(r.Success, r.Error);
            Assert.Equal("false", vars["f"]);
            Assert.Equal("false", vars["r"]);
        }

        [Fact]
        public void PlanCondition_HasNoFileOrRegCall_SoBuildMachineIsNeverProbed()
        {
            // 契约护栏：when 解析器只认 osIs/archIs，不含任何 IO 调用——构建机不会被误探测。
            InstallContext ctx = new InstallContext();
            string os = ctx.Sys.Get("os");
            Assert.False(string.IsNullOrEmpty(os), "SystemFacts 应给出 os 值");
            Assert.True(PlanCondition.Evaluate("osIs('" + os + "')", ctx), "白名单内的 osIs 应可用");
            Assert.False(PlanCondition.Evaluate("fileExists('C:/x')", ctx));
            Assert.False(PlanCondition.Evaluate("regExists('HKLM\\\\x')", ctx));
        }

        private static string ToJsonString(string s)
        {
            return "\"" + (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"")
                .Replace("\r", "\\r").Replace("\n", "\\n") + "\"";
        }

        private static bool DepActionKept(bool markerPresent, out InstallContext outCtx)
        {
            outCtx = null;
            string work = Path.Combine(Path.GetTempPath(), "sc-detect-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(work);
                string marker = Path.Combine(work, "marker.txt").Replace('\\', '/');
                if (markerPresent) File.WriteAllText(marker, "x");

                StudioProject p = new StudioProject();
                p.AppName = "DetectDemo"; p.AppVersion = "1.0"; p.Publisher = "Acme";
                PageModel pg = new PageModel();
                pg.Id = "welcome"; pg.Title = "W"; pg.DesignWidth = 640; pg.DesignHeight = 440;
                p.Pages.Add(pg);
                Prerequisite pr = new Prerequisite();
                pr.Id = "dep"; pr.Name = "Dep";
                pr.When = "DepMissing == true";
                pr.InstallCommand = "cmd /c echo dep > C:/dep-ran.txt"; // PrepareInstall 只 Compile，不真执行
                p.Prerequisites.Add(pr);
                File.WriteAllText(Path.Combine(work, "MANIFEST.json"),
                    StudioBuildService.BuildManifestForTest(p), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "PAGES.json"),
                    StudioBuildService.PagesJsonForTest(p), new UTF8Encoding(false));
                string lua = "function on_before_install() " +
                    "if FileExists('" + marker + "') then SetVar('DepMissing','true') " +
                    "else SetVar('DepMissing','false') end end";
                string scripts = "{\"scripts\":[{\"name\":\"s\",\"source\":" + ToJsonString(lua) + "}]}";
                File.WriteAllText(Path.Combine(work, "SCRIPTS.json"), scripts, new UTF8Encoding(false));

                SetupRuntime rt = SetupRuntime.Load(work);
                MethodInfo mi = typeof(SetupRuntime).GetMethod("PrepareInstall",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(mi);
                object[] args = new object[2];
                bool ok = (bool)mi.Invoke(rt, args);
                Assert.True(ok);
                InstallPlan plan = (InstallPlan)args[0];
                outCtx = (InstallContext)args[1];
                bool kept = false;
                foreach (PlanAction a in plan.Actions) if (a.Id == "prereq-dep") kept = true;
                return kept;
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        [Fact]
        public void Runtime_DetectedVariable_FlowsIntoWhen_AtCompileTime()
        {
            // on_before_install 用 FileExists 探测真实文件 → SetVar → 运行期 Compile 消费 when。
            InstallContext ctx1;
            InstallContext ctx2;
            bool keptWithMarker = DepActionKept(true, out ctx1);
            bool keptWithoutMarker = DepActionKept(false, out ctx2);

            Assert.Equal("true", ctx1.Get("DepMissing", null));
            Assert.Equal("false", ctx2.Get("DepMissing", null));
            Assert.True(keptWithMarker, "文件存在 → DepMissing=true → dep-check 应保留");
            Assert.False(keptWithoutMarker, "文件不存在 → DepMissing=false → dep-check 应裁剪");
        }
    }
}
