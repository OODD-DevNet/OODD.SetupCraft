using System;
using System.Collections.Generic;
using System.IO;
using SetupCraft.Core.Install;
using SetupCraft.Core.Plan;
using SetupCraft.Install;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// v2.0 完整版 Modify 编排单测：增量 plan 构建 + 执行后状态构建。
    /// </summary>
    public class ComponentModifyCoordinatorTests
    {
        private static PlanAction Act(string id, string feature, string target)
        {
            PlanAction a = new PlanAction { Id = id, Feature = feature, Action = ActionIds.CopyFiles };
            a.Args["target"] = target;
            a.IdempotencyKey = "CopyFiles:" + target;
            return a;
        }

        [Fact]
        public void Build_DeleteActionTarget_IsAbsolute()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc-mod-" + Guid.NewGuid().ToString("N"));
            try
            {
                ComponentState installed = new ComponentState();
                installed.InstalledFeatures.Add("feat-a");
                installed.InstalledFeatures.Add("feat-b");
                installed.SetFiles("feat-a", new List<ComponentFile>());
                installed.SetFiles("feat-b", new List<ComponentFile> {
                    new ComponentFile { Path = "res/b.txt", Sha256 = "x", Size = 1 } });

                InstallPlan full = new InstallPlan();
                full.Actions.Add(Act("a1", "feat-a", Path.Combine(dir, "a.txt")));
                full.Actions.Add(Act("core", "", Path.Combine(dir, "core.txt")));

                ComponentModifyBuild build = ComponentModifyCoordinator.Build(new[] { "feat-a" }, installed, full, dir);
                Assert.Equal(1, build.Diff.Removed.Count);

                PlanAction del = null;
                foreach (PlanAction a in build.IncrementalPlan.Actions)
                    if (a.Action == ActionIds.DeleteFiles) del = a;
                Assert.NotNull(del);
                Assert.Equal(Path.Combine(dir, "res", "b.txt"), del.Arg("target", ""));
                Assert.True(Path.IsPathRooted(del.Arg("target", "")), "删除动作 target 必须是绝对路径");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void Build_PreservesHooks_FromFullPlan()
        {
            InstallPlan full = new InstallPlan();
            full.Actions.Add(Act("a1", "feat-a", "C:/App/a.txt"));
            PlanHook h = new PlanHook { Id = "h1", Point = "afterInstall", Command = "echo done" };
            full.Hooks.Add(h);

            ComponentModifyBuild build = ComponentModifyCoordinator.Build(
                new[] { "feat-a" }, null, full, "C:/App");
            Assert.Equal(1, build.IncrementalPlan.Hooks.Count);
            Assert.Equal("h1", build.IncrementalPlan.Hooks[0].Id);
        }

        [Fact]
        public void BuildFullState_FromFreshInstall_CollectsAllFeatureFiles()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc-mod-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string a = Path.Combine(dir, "a.txt");
                string b = Path.Combine(dir, "b.txt");
                File.WriteAllText(a, "A"); File.WriteAllText(b, "B");

                InstallPlan full = new InstallPlan();
                PlanAction a1 = Act("a1", "feat-a", a);
                PlanAction b1 = Act("b1", "feat-b", b);
                full.Actions.Add(a1); full.Actions.Add(b1);

                InstallContext ctx = new InstallContext();
                ctx.Set("__copied_" + a1.IdempotencyKey, a);
                ctx.Set("__copied_" + b1.IdempotencyKey, b);

                ComponentState s = ComponentModifyCoordinator.BuildFullState(
                    new[] { "feat-a", "feat-b" }, full, ctx, "App", "1.0", dir);
                Assert.NotNull(s);
                Assert.True(s.HasFeature("feat-a"));
                Assert.True(s.HasFeature("feat-b"));
                Assert.Equal(1, s.FilesOf("feat-a").Count);
                Assert.Equal(1, s.FilesOf("feat-b").Count);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void BuildFullState_NoFeature_ReturnsNull()
        {
            InstallPlan full = new InstallPlan();
            full.Actions.Add(Act("core", "", "C:/App/core.txt"));
            Assert.Null(ComponentModifyCoordinator.BuildFullState(null, full, new InstallContext(), "App", "1.0", "C:/App"));
        }

        [Fact]
        public void BuildNextState_UsesCopiedManifest_AndInheritsUnchanged()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc-mod-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string addedFile = Path.Combine(dir, "added.txt");
                File.WriteAllText(addedFile, "NEW");

                // 已装 A（不变）+ B（本轮新增）
                ComponentState installed = new ComponentState();
                installed.InstalledFeatures.Add("feat-a");
                installed.InstalledFeatures.Add("feat-b");
                installed.SetFiles("feat-a", new List<ComponentFile> {
                    new ComponentFile { Path = "keep.txt", Sha256 = "OLD_HASH", Size = 10 } });

                InstallPlan full = new InstallPlan();
                PlanAction a1 = Act("a1", "feat-a", Path.Combine(dir, "keep.txt"));
                PlanAction b1 = Act("b1", "feat-b", addedFile);
                full.Actions.Add(a1); full.Actions.Add(b1);

                ComponentDiff diff = new ComponentDiff();
                diff.Unchanged.Add("feat-a");
                diff.Added.Add("feat-b");

                // ctx 中只有 feat-b 的落盘清单（feat-a 未变，本轮没执行）
                InstallContext ctx = new InstallContext();
                ctx.Set("__copied_" + b1.IdempotencyKey, addedFile);

                ComponentState next = ComponentModifyCoordinator.BuildNextState(
                    new[] { "feat-a", "feat-b" }, installed, full, diff, ctx, "App", "1.0", dir);

                Assert.True(next.HasFeature("feat-a"));
                Assert.True(next.HasFeature("feat-b"));
                Assert.Equal("OLD_HASH", next.FilesOf("feat-a")[0].Sha256); // 未变组件继承旧清单
                Assert.Equal(1, next.FilesOf("feat-b").Count);
                Assert.Equal("added.txt", next.FilesOf("feat-b")[0].Path);
                Assert.Equal(InstallManifestSha.ComputeSha256(addedFile), next.FilesOf("feat-b")[0].Sha256);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }
}
