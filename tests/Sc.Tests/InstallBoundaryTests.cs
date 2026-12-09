using System;
using System.IO;
using SetupCraft.Core.Install;
using SetupCraft.Install;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 批次 C（Issue #7/#8/#10/#31/#38/#39/#40/#41）纯逻辑回归。
    /// 全部为确定性纯函数/内存操作，不依赖真实系统副作用。
    /// </summary>
    public class InstallBoundaryTests
    {
        // ---------- #10 安装后 SHA256 清单 ----------
        [Fact]
        public void InstallManifestSha_BuildAndVerify()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc_sha_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string sub = Path.Combine(dir, "bin");
                Directory.CreateDirectory(sub);
                string f1 = Path.Combine(sub, "a.dll");
                string f2 = Path.Combine(dir, "readme.txt");
                File.WriteAllText(f1, "binary-content");
                File.WriteAllText(f2, "hello");
                string manifest = InstallManifestSha.Build(new[] { f1, f2 }, dir);
                Assert.Contains("bin/a.dll", manifest);
                Assert.Contains("readme.txt", manifest);
                Assert.Empty(InstallManifestSha.Verify(manifest, dir));
                // 篡改文件 → 校验报差异
                File.WriteAllText(f1, "TAMPERED");
                Assert.Single(InstallManifestSha.Verify(manifest, dir));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        // ---------- #38 系统要求 ----------
        [Fact]
        public void SystemRequirement_OsVersionAndArch()
        {
            Assert.True(SystemRequirementPolicy.IsOsAtLeast("Microsoft Windows NT 10.0.19041.0", "10.0"));
            Assert.False(SystemRequirementPolicy.IsOsAtLeast("Microsoft Windows NT 6.1.7600.0", "10.0"));
            Assert.True(SystemRequirementPolicy.IsOsAtLeast("anything", "")); // 未声明=不限制
            Assert.True(SystemRequirementPolicy.IsArchAllowed("x64", new[] { "x64", "arm64" }));
            Assert.False(SystemRequirementPolicy.IsArchAllowed("x86", new[] { "x64" }));
            Assert.True(SystemRequirementPolicy.IsArchAllowed("x86", new string[0])); // 空=不限制
        }

        // ---------- #40 长路径 ----------
        [Fact]
        public void LongPath_ExtendedPrefix()
        {
            Assert.True(LongPathUtil.IsTooLong(new string('a', 261)));
            Assert.False(LongPathUtil.IsTooLong(new string('a', 260)));
            Assert.Equal(@"\\?\C:\a\b.txt", LongPathUtil.EnsureExtended(@"C:\a\b.txt"));
            Assert.Equal(@"\\?\UNC\server\share\x", LongPathUtil.EnsureExtended(@"\\server\share\x"));
            Assert.Equal(@"\\?\C:\a.txt", LongPathUtil.EnsureExtended(@"\\?\C:\a.txt")); // 幂等
        }

        // ---------- #41 卸载排除序列化 ----------
        [Fact]
        public void UninstallManifest_ExcludeRoundTrip()
        {
            UninstallManifest m = new UninstallManifest();
            m.Exclude.Add("config/*.json");
            m.Exclude.Add("data/**");
            string json = m.ToJson();
            Assert.Contains("exclude", json);
            UninstallManifest m2 = UninstallManifest.FromJson(json);
            Assert.Equal(2, m2.Exclude.Count);
            Assert.Contains("config/*.json", m2.Exclude);
        }

        [Fact]
        public void Project_UninstallAndBoundaryFieldsRoundTrip()
        {
            StudioProject p = new StudioProject();
            p.UninstallExclude.Add("config/*.json");
            p.MinOsVersion = "10.0";
            p.Architectures.Add("x64");
            p.UpgradeUninstallCommand = "app.exe /uninstall";
            p.UninstallKeepDataText = "保留数据？";
            Prerequisite pr = new Prerequisite();
            pr.Id = "vc"; pr.InstallCommand = "vc.exe /install"; pr.When = "VcMissing == true";
            p.Prerequisites.Add(pr);
            string json = ProjectSerializer.Serialize(p);
            StudioProject p2 = ProjectSerializer.Deserialize(json);
            Assert.Contains("config/*.json", p2.UninstallExclude);
            Assert.Equal("10.0", p2.MinOsVersion);
            Assert.Contains("x64", p2.Architectures);
            Assert.Equal("app.exe /uninstall", p2.UpgradeUninstallCommand);
            Assert.Single(p2.Prerequisites);
            Assert.Equal("vc.exe /install", p2.Prerequisites[0].InstallCommand);
        }

        [Fact]
        public void Prerequisite_RequiresRestart_编译为run动作forceRestartOnSuccess参数()
        {
            // v1.3.4：RequiresRestart 死字段修复——声明需重启的依赖，
            // 编译期展开为带 forceRestartOnSuccess 的 run 动作，供 RunExecutor 成功时标记重启。
            StudioProject p = new StudioProject();
            Prerequisite pr = new Prerequisite();
            pr.Id = "dotnet";
            pr.InstallCommand = "dotnet-runtime.exe /quiet";
            pr.RequiresRestart = true;
            p.Prerequisites.Add(pr);
            Prerequisite normal = new Prerequisite();
            normal.Id = "vc";
            normal.InstallCommand = "vc.exe /quiet";
            normal.RequiresRestart = false;
            p.Prerequisites.Add(normal);

            SetupCraft.Core.Plan.ManifestInput m = StudioBuildService.ToManifestInput(p, null);
            SetupCraft.Core.Plan.ActionInput dotnetRun = null, vcRun = null;
            foreach (SetupCraft.Core.Plan.ActionInput a in m.Actions)
            {
                if (a.Id == "prereq-dotnet") dotnetRun = a;
                if (a.Id == "prereq-vc") vcRun = a;
            }
            Assert.NotNull(dotnetRun);
            Assert.NotNull(vcRun);
            Assert.Equal("true", dotnetRun.Params.ContainsKey("forceRestartOnSuccess") ? dotnetRun.Params["forceRestartOnSuccess"] : null);
            Assert.False(vcRun.Params.ContainsKey("forceRestartOnSuccess"));
        }

        [Fact]
        public void Prerequisite_PayloadPath_GeneratesPrepareExtractBeforeRun()
        {
            // v1.3.4 载荷时序修复：PayloadPath 此前只写死变量无人读取，run 命令引用路径悬空。
            // 现在为每个有 PayloadPath 的依赖生成 prepare 阶段带 include 的 extractFiles，
            // 编译后必须排在 run 之前（phase 排序），include=依赖包相对路径。
            StudioProject p = new StudioProject();
            Prerequisite pr = new Prerequisite();
            pr.Id = "vc";
            pr.InstallCommand = @"{PayloadDir}\redist\vc.exe /install /quiet";
            pr.PayloadPath = @"redist\vc.exe";
            // 不设 When：空条件永真，动作才会进编译后 plan（带 when 的动作在空 ctx 下被裁剪，
            // 那是"检测 when 构建期求值"的既有语义，本测试专注验证 extract/run 排序）。
            p.Prerequisites.Add(pr);
            // 无载荷依赖不应生成 extract
            Prerequisite noPayload = new Prerequisite();
            noPayload.Id = "plain";
            noPayload.InstallCommand = "plain.exe /install";
            p.Prerequisites.Add(noPayload);

            SetupCraft.Core.Plan.ManifestInput m = StudioBuildService.ToManifestInput(p, null);
            SetupCraft.Core.Plan.ActionInput extract = null, vcRun = null;
            foreach (SetupCraft.Core.Plan.ActionInput a in m.Actions)
            {
                if (a.Id == "prereq-extract-vc") extract = a;
                if (a.Id == "prereq-vc") vcRun = a;
            }
            Assert.NotNull(extract);
            Assert.NotNull(vcRun);
            Assert.Equal(SetupCraft.Core.Plan.ActionIds.ExtractFiles, extract.Kind);
            Assert.Equal("prepare", extract.Phase);
            Assert.Equal(@"redist\vc.exe", extract.Params.ContainsKey("include") ? extract.Params["include"] : null);
            Assert.Equal("payload", extract.Params.ContainsKey("source") ? extract.Params["source"] : null);
            Assert.Equal("{payloadDir}", extract.Params.ContainsKey("target") ? extract.Params["target"] : null);
            Assert.Equal(string.Empty, extract.When ?? string.Empty); // 与 run 同条件（此处均空=永真）
            // 无 PayloadPath 的依赖不生成 extract
            Assert.DoesNotContain(m.Actions, a => a.Id == "prereq-extract-plain");
            // 物理顺序：extract 在 run 之前
            Assert.True(m.Actions.IndexOf(extract) < m.Actions.IndexOf(vcRun),
                "prepare extract 应物理排在 run 之前（执行顺序另由 phase 保证）");
            // phase 编译排序：prepare 在 install 之前
            SetupCraft.Core.Plan.InstallPlan plan = new SetupCraft.Core.Plan.PlanCompiler().Compile(
                m, new SetupCraft.Core.Install.InstallContext());
            int extractIdx = -1, runIdx = -1;
            for (int i = 0; i < plan.Actions.Count; i++)
            {
                if (plan.Actions[i].Id == "prereq-extract-vc") extractIdx = i;
                if (plan.Actions[i].Id == "prereq-vc") runIdx = i;
            }
            Assert.True(extractIdx >= 0 && runIdx >= 0 && extractIdx < runIdx,
                "编译后 prepare extract 必须排在 run 之前，实际 extractIdx=" + extractIdx + " runIdx=" + runIdx);

            // extract 的 When 必须与 run 一致（已装则连释放也跳过）——用带条件的工程检查，不编译。
            StudioProject cond = new StudioProject();
            Prerequisite cpr = new Prerequisite();
            cpr.Id = "cond"; cpr.InstallCommand = "x.exe /i"; cpr.PayloadPath = "tools\\x.exe";
            cpr.When = "VcMissing == true";
            cond.Prerequisites.Add(cpr);
            SetupCraft.Core.Plan.ManifestInput cm = StudioBuildService.ToManifestInput(cond, null);
            SetupCraft.Core.Plan.ActionInput ce = null, cr = null;
            foreach (SetupCraft.Core.Plan.ActionInput a in cm.Actions)
            {
                if (a.Id == "prereq-extract-cond") ce = a;
                if (a.Id == "prereq-cond") cr = a;
            }
            Assert.NotNull(ce); Assert.NotNull(cr);
            Assert.Equal(cr.When, ce.When);
        }

        // ---------- #31 自删除脚本 ----------
        [Fact]
        public void SelfDelete_ScriptContainsTargetAndSelfRemoval()
        {
            string script = SelfDeleteHelper.BuildScript(@"C:\App\uninstall.exe", @"C:\App");
            Assert.Contains(@"C:\App\uninstall.exe", script);
            Assert.Contains("rmdir", script);
            Assert.Contains("%~f0", script); // 删自身
            Assert.Contains("ping", script); // 等待宿主退出
        }

        [Fact]
        public void SelfDelete_ScriptIncludesExtraDependencyDlls()
        {
            // v1.1：随包打入的卸载器依赖 DLL 必须一并删除，避免卸载后残留。
            string[] deps = new string[] { @"C:\App\Sc.Core.dll", @"C:\App\Sc.Install.dll", @"C:\App\Sc.Pack.dll" };
            string script = SelfDeleteHelper.BuildScript(@"C:\App\uninstall.exe", @"C:\App", deps);
            Assert.Contains(@"C:\App\Sc.Core.dll", script);
            Assert.Contains(@"C:\App\Sc.Install.dll", script);
            Assert.Contains(@"C:\App\Sc.Pack.dll", script);
            Assert.Contains(@"C:\App\uninstall.exe", script);
            Assert.Contains("%~f0", script);

            // 两参重载零回归（extraFiles=null）
            string old = SelfDeleteHelper.BuildScript(@"C:\App\uninstall.exe", @"C:\App");
            Assert.DoesNotContain("Sc.Core.dll", old);
        }

        [Fact]
        public void SelfDelete_PsScript_HandlesCjkPathAndQuote()
        {
            // v1.1 S11：PowerShell 自删脚本须支持中文路径与单引号转义（.cmd 因 ANSI 代码页删不掉中文）。
            string cjkDir = @"C:\Temp\sc verify " + (char)0x5B89 + (char)0x88C5 + (char)0x6D4B + (char)0x8BD5;
            string[] deps = new string[] { System.IO.Path.Combine(cjkDir, "Sc.Core.dll") };
            string ps = SelfDeleteHelper.BuildPsScript(System.IO.Path.Combine(cjkDir, "uninstall.exe"), cjkDir, deps);
            Assert.Contains("Remove-Item -LiteralPath", ps);
            Assert.Contains((char)0x5B89 + "" + (char)0x88C5, ps); // 中文保留
            Assert.Contains("Start-Sleep", ps);

            // 单引号路径转义（'' 翻倍）
            string quoted = SelfDeleteHelper.BuildPsScript(@"C:\O'Brien\uninstall.exe", null, null);
            Assert.Contains("O''Brien", quoted);
        }

        // ---------- #39 prerequisite 默认值 ----------
        [Fact]
        public void Prerequisite_DefaultSuccessCodes()
        {
            Prerequisite p = new Prerequisite();
            Assert.Equal("0,3010", p.SuccessCodes);
            Assert.False(p.RequiresRestart);
        }
    }
}
