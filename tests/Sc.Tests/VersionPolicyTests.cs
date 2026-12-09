using System;
using System.IO;
using SetupCraft.Core.Install;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// v1.3.1：字符串版本比较边界（1.10 vs 1.9 / 预发布 / 缺段 / 非法）与升级策略矩阵。
    /// 已装版本检测用临时卸载清单 + 注入委托，不碰真实注册表。
    /// </summary>
    public class VersionPolicyTests
    {
        [Fact]
        public void Compare_NumericSegments_HandlesOneTenVsOneNine()
        {
            Assert.True(VersionComparator.Compare("1.10", "1.9") > 0);
            Assert.True(VersionComparator.Compare("1.9", "1.10") < 0);
            Assert.Equal(0, VersionComparator.Compare("1.9", "1.9.0.0")); // 缺段补 0
            Assert.True(VersionComparator.Compare("2.0", "1.99.99") > 0);
        }

        [Fact]
        public void Compare_PreRelease_IsLowerThanRelease()
        {
            Assert.True(VersionComparator.Compare("2.3.4", "2.3.4-beta") > 0);
            Assert.True(VersionComparator.Compare("2.3.4-beta", "2.3.4") < 0);
            Assert.True(VersionComparator.Compare("2.3.4-beta.2", "2.3.4-beta.10") < 0); // 预发布按字符串序
        }

        [Fact]
        public void Compare_Invalid_ReturnsNull()
        {
            Assert.Null(VersionComparator.Compare("abc", "1.0"));
            Assert.Null(VersionComparator.Compare(null, "1.0"));
            Assert.Null(VersionComparator.Compare("1.0", "xyz"));
        }

        [Fact]
        public void Strategies_Normalize_UnknownFallsBackToUpgrade()
        {
            Assert.Equal(InstallVersionStrategies.Force, InstallVersionStrategies.Normalize("FORCE"));
            Assert.Equal(InstallVersionStrategies.Coexist, InstallVersionStrategies.Normalize("coexist"));
            Assert.Equal(InstallVersionStrategies.Upgrade, InstallVersionStrategies.Normalize("garbage"));
            Assert.Equal(InstallVersionStrategies.Upgrade, InstallVersionStrategies.Normalize(null));
        }

        [Fact]
        public void Evaluate_UpgradePolicy_UpgradeAllowed_DowngradeBlocked_SameRepair()
        {
            Assert.Equal(InstallVersionAction.Upgrade, InstallVersionPolicy.Evaluate("upgrade", "1.0", "2.0"));
            Assert.Equal(InstallVersionAction.Repair, InstallVersionPolicy.Evaluate("upgrade", "1.0", "1.0"));
            Assert.Equal(InstallVersionAction.Block, InstallVersionPolicy.Evaluate("upgrade", "2.0", "1.0"));
        }

        [Fact]
        public void Evaluate_ForcePolicy_AllowsDowngrade()
        {
            Assert.Equal(InstallVersionAction.Downgrade, InstallVersionPolicy.Evaluate("force", "2.0", "1.0"));
            Assert.True(InstallVersionPolicy.AllowsInstall(InstallVersionAction.Downgrade));
        }

        [Fact]
        public void Evaluate_CoexistAndBlockPolicies()
        {
            Assert.Equal(InstallVersionAction.Coexist, InstallVersionPolicy.Evaluate("coexist", "1.0", "2.0"));
            Assert.Equal(InstallVersionAction.Block, InstallVersionPolicy.Evaluate("block", "1.0", "2.0"));
            Assert.False(InstallVersionPolicy.AllowsInstall(InstallVersionAction.Block));
        }

        [Fact]
        public void Evaluate_NotInstalled_IsFresh_RegardlessPolicy()
        {
            Assert.Equal(InstallVersionAction.Fresh, InstallVersionPolicy.Evaluate("block", "", "1.0"));
            Assert.Equal(InstallVersionAction.Fresh, InstallVersionPolicy.Evaluate("upgrade", null, "1.0"));
        }

        [Fact]
        public void Detect_ReadsUninstallManifest_First()
        {
            string d = Path.Combine(Path.GetTempPath(), "sc-ver-detect-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            try
            {
                // 构造最小卸载清单 JSON（含 appVersion）
                string json = "{\"appName\":\"X\",\"appVersion\":\"3.2.1\",\"installDir\":\"" +
                              d.Replace("\\", "\\\\") + "\",\"steps\":[]}";
                File.WriteAllText(Path.Combine(d, InstalledVersionDetector.UninstallFileName), json, new System.Text.UTF8Encoding(false));
                bool registryCalled = false;
                InstalledAppInfo info = InstalledVersionDetector.Detect(d, delegate { registryCalled = true; return "9.9|Z:\\"; }, "X");
                Assert.NotNull(info);
                Assert.Equal("3.2.1", info.Version);
                Assert.Equal("uninstallManifest", info.Source);
                Assert.False(registryCalled); // 清单优先，不查注册表
            }
            finally { try { Directory.Delete(d, true); } catch { } }
        }

        [Fact]
        public void Detect_FallsBackToRegistry_AndIgnoresBadManifest()
        {
            string d = Path.Combine(Path.GetTempPath(), "sc-ver-detect-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            try
            {
                File.WriteAllText(Path.Combine(d, InstalledVersionDetector.UninstallFileName), "{bad json");
                InstalledAppInfo info = InstalledVersionDetector.Detect(d, delegate(string key) { return "4.5|" + d; }, "X");
                Assert.NotNull(info);
                Assert.Equal("4.5", info.Version);
                Assert.Equal("registry", info.Source);
                Assert.Equal(d, info.InstallDir);
            }
            finally { try { Directory.Delete(d, true); } catch { } }
        }

        [Fact]
        public void UpgradePolicy_SerializesRoundTrip_AndOldProjectDefaultsToUpgrade()
        {
            var p = new SetupCraft.Studio.Project.StudioProject();
            p.UpgradePolicy = "force";
            string json = SetupCraft.Studio.Project.ProjectSerializer.Serialize(p);
            Assert.Contains("upgradePolicy", json);
            var q = SetupCraft.Studio.Project.ProjectSerializer.Deserialize(json);
            Assert.Equal("force", q.UpgradePolicy);

            // 旧工程 JSON（无 upgradePolicy）→ 默认 upgrade
            string oldJson = json.Replace("\"upgradePolicy\":\"force\",", "");
            var old = SetupCraft.Studio.Project.ProjectSerializer.Deserialize(oldJson);
            Assert.Equal(InstallVersionStrategies.Upgrade, old.UpgradePolicy);
        }

        [Fact]
        public void UpgradePolicy_Migrator_FillsNull_ToUpgrade()
        {
            var p = new SetupCraft.Studio.Project.StudioProject();
            p.UpgradePolicy = null;
            string[] diags;
            SetupCraft.Studio.Project.ProjectMigrator.Migrate(p, out diags);
            Assert.Equal(InstallVersionStrategies.Upgrade, p.UpgradePolicy);
        }

        [Fact]
        public void UpgradePolicy_ManifestInjection_ExposesToRuntime()
        {
            var p = SetupCraft.Studio.Templates.BuiltinTemplates.Create("standard");
            p.UpgradePolicy = "coexist";
            SetupCraft.Core.Plan.ManifestInput m = SetupCraft.Studio.Project.StudioBuildService.ToManifestInput(p, null);
            string policy;
            Assert.True(m.Variables.TryGetValue("__upgradePolicy", out policy));
            Assert.Equal("coexist", policy);
        }

        [Fact]
        public void VersionBlocked_ErrorCode_HasDescription()
        {
            Assert.Equal(1106, InstallErrorCodes.VersionBlocked);
            Assert.Contains("升级策略", InstallErrorCodes.Describe(InstallErrorCodes.VersionBlocked));
        }

        [Fact]
        public void Detect_ReturnsNull_WhenNothingFound()
        {
            string d = Path.Combine(Path.GetTempPath(), "sc-ver-detect-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            try
            {
                Assert.Null(InstalledVersionDetector.Detect(d, null, "X"));
                Assert.Null(InstalledVersionDetector.Detect(d, delegate { return null; }, "X"));
            }
            finally { try { Directory.Delete(d, true); } catch { } }
        }

        // ---- v1.3.3：Repair 形态决策矩阵 ----

        [Fact]
        public void RepairPlanner_NonRepairActions_ReturnNone()
        {
            foreach (InstallVersionAction a in new[] {
                InstallVersionAction.Fresh, InstallVersionAction.Upgrade,
                InstallVersionAction.Downgrade, InstallVersionAction.Coexist, InstallVersionAction.Block })
            {
                Assert.Equal(RepairPlanner.Mode.None,
                    RepairPlanner.Decide(a, true, false, false));
            }
            Assert.False(RepairPlanner.UsesSnapshot(RepairPlanner.Mode.None));
        }

        [Fact]
        public void RepairPlanner_CleanManifestRepair_UsesSnapshot()
        {
            // 同版本 + 精确清单 + 无残留备份 + 无未完成 journal → 快照式完整重装
            RepairPlanner.Mode mode = RepairPlanner.Decide(InstallVersionAction.Repair, true, false, false);
            Assert.Equal(RepairPlanner.Mode.SnapshotRepair, mode);
            Assert.True(RepairPlanner.UsesSnapshot(mode));
            Assert.Contains("快照", RepairPlanner.Describe(mode));
        }

        [Fact]
        public void RepairPlanner_Priority_ResumeBeforeSnapshotBeforeManifest()
        {
            // 续装优先于 repair（两者不能并发改目录）
            Assert.Equal(RepairPlanner.Mode.ResumeFirst,
                RepairPlanner.Decide(InstallVersionAction.Repair, true, false, true));
            // 残留备份优先于清单（先清残留，避免续装成功却恢复旧版）
            Assert.Equal(RepairPlanner.Mode.SnapshotStale,
                RepairPlanner.Decide(InstallVersionAction.Repair, true, true, false));
            // 续装 > 残留备份（同时存在时先续装）
            Assert.Equal(RepairPlanner.Mode.ResumeFirst,
                RepairPlanner.Decide(InstallVersionAction.Repair, true, true, true));
            // 仅 ARP 检测（无精确清单）→ 降级覆盖
            Assert.Equal(RepairPlanner.Mode.PlainOverwrite,
                RepairPlanner.Decide(InstallVersionAction.Repair, false, false, false));
            Assert.False(RepairPlanner.UsesSnapshot(RepairPlanner.Mode.PlainOverwrite));
        }

        // ---- v1.3.4 务实版 Modify：组件修改安装形态 ----

        [Fact]
        public void RepairPlanner_ModifyRequested_CleanManifest_UsesComponentModify()
        {
            // 显式请求修改 + 同版本 + 精确清单 + 状态干净 → ComponentModify（复用快照原子性）
            RepairPlanner.Mode mode = RepairPlanner.Decide(InstallVersionAction.Repair, true, false, false, true);
            Assert.Equal(RepairPlanner.Mode.ComponentModify, mode);
            Assert.True(RepairPlanner.UsesSnapshot(mode), "ComponentModify 必须走快照式原子重装");
            Assert.Contains("组件", RepairPlanner.Describe(mode));
        }

        [Fact]
        public void RepairPlanner_ModifyRequested_StillRespectsPriorityAndNoManifest()
        {
            // Modify 请求不能越过续装/残留备份/无精确清单的优先级门槛。
            Assert.Equal(RepairPlanner.Mode.ResumeFirst,
                RepairPlanner.Decide(InstallVersionAction.Repair, true, false, true, true));
            Assert.Equal(RepairPlanner.Mode.SnapshotStale,
                RepairPlanner.Decide(InstallVersionAction.Repair, true, true, false, true));
            Assert.Equal(RepairPlanner.Mode.PlainOverwrite,
                RepairPlanner.Decide(InstallVersionAction.Repair, false, false, false, true));
            // 非 Repair 动作即便请求 Modify 也不生效。
            Assert.Equal(RepairPlanner.Mode.None,
                RepairPlanner.Decide(InstallVersionAction.Upgrade, true, false, false, true));
        }

        [Fact]
        public void RepairPlanner_LegacyFourArgOverload_KeepsSnapshotRepair()
        {
            // 向后兼容：旧 4 参数调用（无 Modify 请求）仍返回 SnapshotRepair，零回归。
            Assert.Equal(RepairPlanner.Mode.SnapshotRepair,
                RepairPlanner.Decide(InstallVersionAction.Repair, true, false, false));
            Assert.False(RepairPlanner.UsesSnapshot(RepairPlanner.Mode.PlainOverwrite));
        }

        [Fact]
        public void RepairPlanner_AllModes_HaveDescription()
        {
            foreach (RepairPlanner.Mode m in Enum.GetValues(typeof(RepairPlanner.Mode)))
                Assert.False(string.IsNullOrEmpty(RepairPlanner.Describe(m)), "无描述的形态：" + m);
        }
    }
}
