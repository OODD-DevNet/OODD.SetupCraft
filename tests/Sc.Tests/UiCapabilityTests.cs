using System;
using System.Collections.Generic;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Core.Text;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>批次 D（Issue #2/#5/#6/#13/#29/#32/#42）纯逻辑回归。</summary>
    public class UiCapabilityTests
    {
        // ---------- #2 阶段编排 ----------
        [Fact]
        public void Phase_NormalizeRankAndStableSort()
        {
            Assert.Equal(PhasePolicy.Install, PhasePolicy.Normalize(null));
            Assert.Equal(PhasePolicy.Install, PhasePolicy.Normalize("bogus"));
            Assert.Equal(0, PhasePolicy.Rank("prepare"));
            Assert.Equal(1, PhasePolicy.Rank("install"));
            Assert.Equal(2, PhasePolicy.Rank("finalize"));

            List<string> items = new List<string> { "i1", "f1", "p1", "i2", "p2" };
            List<string> sorted = PhasePolicy.StableSort(items, delegate(string s)
            {
                if (s.StartsWith("p")) return "prepare";
                if (s.StartsWith("f")) return "finalize";
                return "install";
            });
            Assert.Equal(new[] { "p1", "p2", "i1", "i2", "f1" }, sorted.ToArray());
        }

        [Fact]
        public void Phase_PlanCompilerSortsActions()
        {
            ManifestInput m = new ManifestInput();
            m.Actions.Add(new ActionInput { Id = "install-1", Kind = ActionIds.EnsureDir, Phase = "install",
                Params = { { "path", "C:\\a" } } });
            m.Actions.Add(new ActionInput { Id = "final-1", Kind = ActionIds.EnsureDir, Phase = "finalize",
                Params = { { "path", "C:\\c" } } });
            m.Actions.Add(new ActionInput { Id = "prep-1", Kind = ActionIds.EnsureDir, Phase = "prepare",
                Params = { { "path", "C:\\b" } } });
            InstallPlan plan = new PlanCompiler().Compile(m, new InstallContext());
            Assert.Equal("prep-1", plan.Actions[0].Id);
            Assert.Equal("install-1", plan.Actions[1].Id);
            Assert.Equal("final-1", plan.Actions[2].Id);
        }

        // ---------- #29 语言检测 ----------
        [Fact]
        public void Language_DetectPreferred()
        {
            Assert.Equal("en", ScLocalization.DetectPreferredCode("en-US"));
            Assert.Equal("zh-CN", ScLocalization.DetectPreferredCode("zh-CN"));
            Assert.Equal("zh-CN", ScLocalization.DetectPreferredCode("zh-Hans-CN"));
            Assert.Equal("zh-TW", ScLocalization.DetectPreferredCode("zh-Hant-TW"));
            Assert.Equal("de", ScLocalization.DetectPreferredCode("de-DE"));
            Assert.Equal(ScLocalization.DefaultCode, ScLocalization.DetectPreferredCode("xx-YY"));
            Assert.Equal(ScLocalization.DefaultCode, ScLocalization.DetectPreferredCode(null));
        }

        // ---------- #6 磁盘空间 ----------
        [Fact]
        public void DiskSpace_Check()
        {
            DiskSpacePolicy.CheckResult ok = DiskSpacePolicy.Check(100 * 1024 * 1024, 500 * 1024 * 1024);
            Assert.True(ok.Enough);
            Assert.Equal(200 * 1024 * 1024, ok.RequiredBytes); // ×2 安全系数
            DiskSpacePolicy.CheckResult bad = DiskSpacePolicy.Check(100 * 1024 * 1024, 50 * 1024 * 1024);
            Assert.False(bad.Enough);
            Assert.Contains("不足", bad.Message);
        }

        // ---------- #32 架构 payload ----------
        [Fact]
        public void Arch_NormalizeAndResolve()
        {
            Assert.Equal("x64", ArchPayloadResolver.NormalizeArch("amd64"));
            Assert.Equal("x86", ArchPayloadResolver.NormalizeArch("i386"));
            Dictionary<string, string> map = new Dictionary<string, string>();
            map["x64"] = "bin64;common";
            map["x86"] = "bin32";
            List<string> r = ArchPayloadResolver.Resolve(map, "x64");
            Assert.Equal(new[] { "bin64", "common" }, r.ToArray());
            Assert.Equal("bin32", ArchPayloadResolver.Resolve(map, "x86")[0]);
            Assert.Null(ArchPayloadResolver.Resolve(null, "x64")); // 未声明=通用源
        }

        // ---------- #5/#32 序列化 ----------
        [Fact]
        public void Project_RunAfterFinishAndArchRoundTrip()
        {
            StudioProject p = new StudioProject();
            p.RunAfterFinishPath = "{InstallDir}\\app.exe";
            p.RunAfterFinishArgs = "--mini";
            p.PayloadByArch["x64"] = "bin64";
            string json = ProjectSerializer.Serialize(p);
            StudioProject p2 = ProjectSerializer.Deserialize(json);
            Assert.Equal("{InstallDir}\\app.exe", p2.RunAfterFinishPath);
            Assert.Equal("--mini", p2.RunAfterFinishArgs);
            Assert.Equal("bin64", p2.PayloadByArch["x64"]);
        }

        // ---------- #13 目录选择控件 ----------
        [Fact]
        public void ElementTypes_FolderPickerAllowed()
        {
            Assert.True(ElementTypes.IsAllowed(ElementTypes.FolderPicker));
            Assert.True(ElementTypes.IsScControl(ElementTypes.FolderPicker));
        }
    }
}
