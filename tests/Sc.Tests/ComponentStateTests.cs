using System;
using System.Collections.Generic;
using System.IO;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// v2.0 完整版 Modify 地基单测：
    /// ① 已装组件状态文件确定性往返；② PlanAction.Feature 编译期透传；
    /// ③ 差异规划矩阵（新增/删除/损坏修复/不变/无组件动作始终执行）。
    /// </summary>
    public class ComponentStateTests
    {
        private static string FeatureOf(InstallPlan plan, string id)
        {
            foreach (PlanAction a in plan.Actions) if (a.Id == id) return a.Feature;
            return null;
        }

        // ---------- ① 状态文件往返 ----------
        [Fact]
        public void ComponentState_RoundTrip_PreservesFeaturesAndFiles()
        {
            ComponentState s = new ComponentState();
            s.AppName = "Demo"; s.AppVersion = "1.0"; s.InstallDir = "C:/App";
            s.InstalledFeatures.Add("core"); s.InstalledFeatures.Add("extra");
            s.SetFiles("core", new List<ComponentFile> {
                new ComponentFile { Path = "bin/a.exe", Sha256 = "aaa", Size = 123 }
            });
            s.SetFiles("extra", new List<ComponentFile> {
                new ComponentFile { Path = "res/b.txt", Sha256 = "bbb", Size = 4 }
            });

            string json = s.ToJson();
            ComponentState r = ComponentState.FromJson(json);
            Assert.Equal("Demo", r.AppName);
            Assert.Equal("1.0", r.AppVersion);
            Assert.True(r.HasFeature("core"));
            Assert.True(r.HasFeature("extra"));
            Assert.Equal(1, r.FilesOf("core").Count);
            Assert.Equal("bin/a.exe", r.FilesOf("core")[0].Path);
            Assert.Equal("aaa", r.FilesOf("core")[0].Sha256);
            Assert.Equal(123L, r.FilesOf("core")[0].Size);
        }

        [Fact]
        public void ComponentState_ToJson_IsDeterministic()
        {
            ComponentState s = new ComponentState();
            s.AppName = "Demo";
            s.InstalledFeatures.Add("b"); s.InstalledFeatures.Add("a"); // 乱序输入
            string j1 = s.ToJson();
            ComponentState s2 = ComponentState.FromJson(j1);
            string j2 = s2.ToJson();
            Assert.True(j1 == j2, "确定性序列化：往返后字节一致");
            Assert.True(j1.IndexOf("\"a\"", StringComparison.Ordinal) < j1.IndexOf("\"b\"", StringComparison.Ordinal),
                "组件集应排序");
        }

        [Fact]
        public void ComponentState_FromJson_EmptyOrBad_ReturnsEmpty()
        {
            Assert.Equal(0, ComponentState.FromJson("").InstalledFeatures.Count);
            Assert.Equal(0, ComponentState.FromJson("not json").InstalledFeatures.Count);
        }

        [Fact]
        public void ComponentState_LoadSaveToDisk_RoundTrip()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc-state-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                ComponentState s = new ComponentState();
                s.AppName = "Demo"; s.AppVersion = "2.0";
                s.InstalledFeatures.Add("feat-a");
                s.SetFiles("feat-a", new List<ComponentFile> { new ComponentFile { Path = "a.txt", Sha256 = "abc", Size = 3 } });
                s.SaveTo(dir);
                Assert.True(File.Exists(Path.Combine(dir, ComponentState.FileName)));
                ComponentState r = ComponentState.LoadFrom(dir);
                Assert.Equal("Demo", r.AppName);
                Assert.True(r.HasFeature("feat-a"));
                Assert.Equal("abc", r.FilesOf("feat-a")[0].Sha256);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        // ---------- ② Feature 透传 ----------
        [Fact]
        public void PlanCompiler_TranspassesFeature_ToPlanAction()
        {
            StudioProject p = new StudioProject();
            p.AppName = "Demo"; p.AppVersion = "1.0";
            p.Features.Add(new FeatureModel { Id = "feat-a", Name = "A", SelectedByDefault = true });
            p.Features.Add(new FeatureModel { Id = "feat-b", Name = "B", SelectedByDefault = true });
            p.Actions.Add(new InstallAction { Id = "a1", Kind = ActionKinds.CopyFiles, Feature = "feat-a" });
            p.Actions.Add(new InstallAction { Id = "b1", Kind = ActionKinds.CopyFiles, Feature = "feat-b" });
            p.Actions.Add(new InstallAction { Id = "core", Kind = ActionKinds.CopyFiles });

            InstallPlan plan = StudioBuildService.CompilePlan(p);
            Assert.Equal("feat-a", FeatureOf(plan, "a1"));
            Assert.Equal("feat-b", FeatureOf(plan, "b1"));
            Assert.Equal(string.Empty, FeatureOf(plan, "core"));
        }

        // ---------- ③ 差异规划矩阵 ----------
        private static PlanAction Act(string id, string feature)
        {
            PlanAction a = new PlanAction { Id = id, Feature = feature, Action = ActionIds.CopyFiles };
            a.Args["target"] = "C:/App/" + id + ".txt";
            return a;
        }

        [Fact]
        public void Diff_FirstInstall_AllAdded_AllActionsRun()
        {
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(Act("a1", "feat-a"));
            plan.Actions.Add(Act("b1", "feat-b"));
            plan.Actions.Add(Act("core", ""));

            ComponentDiff d = ComponentDiffPlanner.Plan(new[] { "feat-a", "feat-b" }, null, plan, "C:/App");
            Assert.Equal(2, d.Added.Count);
            Assert.Equal(0, d.Unchanged.Count);
            Assert.True(d.ActionsToRun.Count == 3, "首次安装：两组件动作 + 无组件动作全执行");
            Assert.Equal(0, d.FilesToDelete.Count);
        }

        [Fact]
        public void Diff_RemoveComponent_FilesCollectedForDeletion_OtherComponentIntact()
        {
            // 已装 A+B，目标只留 A：B 进 Removed，B 的文件进待删清单，A 不受影响
            ComponentState installed = new ComponentState();
            installed.InstalledFeatures.Add("feat-a"); installed.InstalledFeatures.Add("feat-b");
            installed.SetFiles("feat-a", new List<ComponentFile>()); // A 无文件记录 → 无损坏 → 不变
            installed.SetFiles("feat-b", new List<ComponentFile> { new ComponentFile { Path = "b.txt", Sha256 = "y", Size = 1 } });

            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(Act("a1", "feat-a"));
            plan.Actions.Add(Act("core", ""));

            ComponentDiff d = ComponentDiffPlanner.Plan(new[] { "feat-a" }, installed, plan, "C:/App");
            Assert.Equal(0, d.Added.Count);
            Assert.Equal(1, d.Removed.Count);
            Assert.Equal("feat-b", d.Removed[0]);
            Assert.Equal(1, d.FilesToDelete.Count);
            Assert.Equal("b.txt", d.FilesToDelete[0]);
            Assert.True(d.ActionsToRun.Count == 1, "只剩无组件动作执行（A 不变不重跑）");
            List<PlanAction> dels = d.BuildDeleteActions();
            Assert.Equal(1, dels.Count);
            Assert.Equal(ActionIds.DeleteFiles, dels[0].Action);
            Assert.Equal("b.txt", dels[0].Arg("target", ""));
        }

        [Fact]
        public void Diff_NoChange_NoActions()
        {
            // 已装 A 且文件哈希匹配 → 不变，无动作
            string dir = Path.Combine(Path.GetTempPath(), "sc-diff-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "a.txt");
                File.WriteAllText(file, "hello");
                string hash = InstallManifestSha.ComputeSha256(file);
                ComponentState installed = new ComponentState();
                installed.InstalledFeatures.Add("feat-a");
                installed.SetFiles("feat-a", new List<ComponentFile> { new ComponentFile { Path = "a.txt", Sha256 = hash, Size = 5 } });

                InstallPlan plan = new InstallPlan();
                plan.Actions.Add(Act("a1", "feat-a"));
                ComponentDiff d = ComponentDiffPlanner.Plan(new[] { "feat-a" }, installed, plan, dir);
                Assert.Equal(1, d.Unchanged.Count);
                Assert.Equal(0, d.ActionsToRun.Count);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void Diff_DamagedFile_Repaired_ComponentActionsRun()
        {
            // 已装 A 但文件哈希不符（损坏）→ 修复，A 的动作重跑
            string dir = Path.Combine(Path.GetTempPath(), "sc-diff-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "a.txt");
                File.WriteAllText(file, "corrupted");
                ComponentState installed = new ComponentState();
                installed.InstalledFeatures.Add("feat-a");
                installed.SetFiles("feat-a", new List<ComponentFile> { new ComponentFile { Path = "a.txt", Sha256 = "EXPECTED_NOT_MATCH", Size = 5 } });

                InstallPlan plan = new InstallPlan();
                plan.Actions.Add(Act("a1", "feat-a"));
                ComponentDiff d = ComponentDiffPlanner.Plan(new[] { "feat-a" }, installed, plan, dir);
                Assert.Equal(1, d.Repaired.Count);
                Assert.True(d.ActionsToRun.Count == 1, "损坏组件动作重跑");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void Diff_Mixed_AddRemoveRepair_Unchanged()
        {
            // A 不变、B 删除、C 新增
            string dir = Path.Combine(Path.GetTempPath(), "sc-diff-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string af = Path.Combine(dir, "a.txt");
                File.WriteAllText(af, "ok");
                string ah = InstallManifestSha.ComputeSha256(af);
                ComponentState installed = new ComponentState();
                installed.InstalledFeatures.Add("feat-a"); installed.InstalledFeatures.Add("feat-b");
                installed.SetFiles("feat-a", new List<ComponentFile> { new ComponentFile { Path = "a.txt", Sha256 = ah, Size = 2 } });
                installed.SetFiles("feat-b", new List<ComponentFile> { new ComponentFile { Path = "b.txt", Sha256 = "y", Size = 1 } });

                InstallPlan plan = new InstallPlan();
                plan.Actions.Add(Act("a1", "feat-a"));
                plan.Actions.Add(Act("c1", "feat-c"));

                ComponentDiff d = ComponentDiffPlanner.Plan(new[] { "feat-a", "feat-c" }, installed, plan, dir);
                Assert.Equal(1, d.Added.Count); Assert.Equal("feat-c", d.Added[0]);
                Assert.Equal(1, d.Removed.Count); Assert.Equal("feat-b", d.Removed[0]);
                Assert.Equal(1, d.Unchanged.Count); Assert.Equal("feat-a", d.Unchanged[0]);
                Assert.True(d.ActionsToRun.Count == 1, "只跑新增 C 的动作");
                Assert.Equal(1, d.FilesToDelete.Count); Assert.Equal("b.txt", d.FilesToDelete[0]);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void Snapshot_BuildsStateFromPlan_WithHashes()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc-snap-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string f = Path.Combine(dir, "a.txt");
                File.WriteAllText(f, "content");
                InstallPlan plan = new InstallPlan();
                PlanAction a = Act("a1", "feat-a");
                a.Args["target"] = f;
                plan.Actions.Add(a);

                ComponentState s = ComponentDiffPlanner.Snapshot(plan, new[] { "feat-a" }, "Demo", "1.0", dir);
                Assert.True(s.HasFeature("feat-a"));
                Assert.Equal(1, s.FilesOf("feat-a").Count);
                Assert.Equal("a.txt", s.FilesOf("feat-a")[0].Path);
                Assert.Equal(InstallManifestSha.ComputeSha256(f), s.FilesOf("feat-a")[0].Sha256);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }
}
