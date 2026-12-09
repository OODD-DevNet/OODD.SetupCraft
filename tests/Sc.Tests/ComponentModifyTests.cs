using System;
using System.Collections.Generic;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// v1.3.4 务实版 Modify（组件修改安装）语义闭环：
    /// 同版本 + 显式请求修改 → ComponentModify（复用快照原子性）；
    /// 按用户当前勾选的组件集裁剪 plan；卸载清单基于裁剪后 plan 生成 → 增删组件后清单与磁盘一致。
    /// 真正的组件级状态持久化/差异更新属 v2.0（见路线图），此处锁定务实版边界。
    /// </summary>
    public class ComponentModifyTests
    {
        private static StudioProject ProjectWithTwoFeatures()
        {
            StudioProject p = new StudioProject();
            p.AppName = "ModifyDemo"; p.AppVersion = "1.0"; p.Publisher = "Acme";
            p.CreateUninstaller = false; // 排除自动卸载动作干扰，专测组件增删
            p.Actions.Add(new InstallAction { Id = "core", Kind = ActionKinds.CopyFiles });
            p.Actions.Add(new InstallAction { Id = "feat-a-copy", Kind = ActionKinds.CopyFiles, Feature = "feat-a" });
            p.Actions.Add(new InstallAction { Id = "feat-b-copy", Kind = ActionKinds.CopyFiles, Feature = "feat-b" });
            p.Features.Add(new FeatureModel { Id = "feat-a", Name = "A", SelectedByDefault = true });
            p.Features.Add(new FeatureModel { Id = "feat-b", Name = "B", SelectedByDefault = true });
            return p;
        }

        private static PlanAction FindAction(InstallPlan plan, string id)
        {
            foreach (PlanAction a in plan.Actions) if (a.Id == id) return a;
            return null;
        }

        private static UninstallManifest.UninstallStep FindStep(UninstallManifest m, string id)
        {
            foreach (UninstallManifest.UninstallStep s in m.Steps) if (s.SourceActionId == id) return s;
            return null;
        }

        [Fact]
        public void Modify_AddComponent_NewComponentActionEntersPlan()
        {
            // 原来只装 A，修改时勾选 A+B → B 的动作进 plan（新增组件生效）。
            StudioProject p = ProjectWithTwoFeatures();
            InstallPlan plan = StudioBuildService.CompilePlan(p, new List<string> { "feat-a", "feat-b" });
            Assert.NotNull(FindAction(plan, "feat-b-copy"));
            Assert.NotNull(FindAction(plan, "feat-a-copy"));
            Assert.NotNull(FindAction(plan, "core"));
        }

        [Fact]
        public void Modify_RemoveComponent_UnselectedActionDroppedFromPlan()
        {
            // 原来装 A+B，修改时只勾 A → B 动作被裁剪（删除组件生效）。
            StudioProject p = ProjectWithTwoFeatures();
            InstallPlan plan = StudioBuildService.CompilePlan(p, new List<string> { "feat-a" });
            Assert.NotNull(FindAction(plan, "feat-a-copy"));
            Assert.Null(FindAction(plan, "feat-b-copy"));
            Assert.NotNull(FindAction(plan, "core"));
        }

        [Fact]
        public void Modify_UninstallManifest_MatchesCroppedPlan_NoStaleComponentSteps()
        {
            // 关键正确性：增删组件后，卸载清单只包含本次实际安装的组件逆动作，
            // 不含被删除组件的残留卸载步骤（否则卸载会去删一个已不存在的组件，或反过来漏删）。
            StudioProject p = ProjectWithTwoFeatures();
            InstallPlan plan = StudioBuildService.CompilePlan(p, new List<string> { "feat-a" });
            InstallContext ctx = new InstallContext();
            ctx.Set("AppName", p.AppName);
            ctx.Set("AppVersion", p.AppVersion);
            ctx.Set("InstallPath", "C:/ModifyDemo");

            UninstallManifest manifest = UninstallManifest.FromPlan(plan, ctx);
            Assert.NotNull(FindStep(manifest, "feat-a-copy"));
            Assert.Null(FindStep(manifest, "feat-b-copy"));
            Assert.Equal(plan.Actions.Count, manifest.Steps.Count);
        }

        [Fact]
        public void Modify_ModeDecision_IsSnapshotBacked_ForRollbackSafety()
        {
            // 务实版 Modify 必须复用快照式原子重装：失败可整体回滚，避免组件级半装状态。
            RepairPlanner.Mode mode = RepairPlanner.Decide(
                InstallVersionAction.Repair, true, false, false, true);
            Assert.Equal(RepairPlanner.Mode.ComponentModify, mode);
            Assert.True(RepairPlanner.UsesSnapshot(mode));
            Assert.True(RepairPlanner.Describe(mode).IndexOf("差异", StringComparison.Ordinal) < 0,
                "务实版不做组件级差异更新；文案不应误导为增量差异语义");
        }
    }
}
