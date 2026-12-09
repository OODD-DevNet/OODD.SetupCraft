using System;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// v1.3.3：repair 形态决策（纯函数）。
    ///
    /// v1.3.1 的 InstallVersionPolicy 在"同版本已装"时返回 InstallVersionAction.Repair，
    /// 但运行时此前只把 __versionAction 记为意图、实际按普通覆盖安装走——覆盖安装不删
    /// 新版已移除的旧文件、跨进程丢失 __reg_old_*/__env_old_* 回滚值，修复不彻底。
    ///
    /// 本类把"Repair 到底怎么修"的决策抽成可单测的纯函数：
    /// - 有可靠卸载清单 + 无残留升级备份 + 无未完成 journal → SnapshotRepair（快照式完整重装，
    ///   复用 v1.3.2 UpgradeSnapshot：旧目录整体挪走，成功 Commit / 失败 Rollback）。
    /// - 仅注册表兜底检测到已装（无精确清单）→ PlainOverwrite（降级为覆盖安装，不冒进快照）。
    /// - 有残留升级备份 → SnapshotStale（先清残留再决策，避免"续装成功却恢复旧版"）。
    /// - 有未完成 journal → ResumeFirst（续装优先于 repair，两者不能同时改目录）。
    ///
    /// 不引用运行时/UI，net40 可编译。真实文件/目录是否存在由调用方探测后传入布尔值。
    /// </summary>
    public static class RepairPlanner
    {
        /// <summary>repair/安装形态。</summary>
        public enum Mode
        {
            None,           // 非 repair（全新/升级/降级/共存）——按普通安装走
            SnapshotRepair, // 快照式完整重装（有精确清单、状态干净）
            ComponentModify,// 组件修改安装（v1.3.4 务实版：显式请求修改 + 同版本 + 精确清单，
                            //   复用快照式原子性，按用户当前勾选的组件集重装 → 实现组件增删；
                            //   真正的组件级差异更新/状态持久化属 v2.0，见路线图）
            PlainOverwrite, // 降级为普通覆盖（仅注册表检测，无精确清单）
            SnapshotStale,  // 有残留升级备份，先清理再决策
            ResumeFirst     // 有未完成 journal，先续装
        }

        /// <summary>
        /// 决策 repair 形态（向后兼容重载：不请求修改安装，等同 v1.3.3 行为）。
        /// </summary>
        public static Mode Decide(InstallVersionAction action, bool detectedFromManifest,
                                  bool hasStaleUpgradeBackup, bool hasPendingJournal)
        {
            return Decide(action, detectedFromManifest, hasStaleUpgradeBackup, hasPendingJournal, false);
        }

        /// <summary>
        /// 决策 repair 形态。
        /// </summary>
        /// <param name="action">v1.3.1 版本决策</param>
        /// <param name="detectedFromManifest">已装信息是否来自卸载清单（true=精确，false=仅注册表兜底）</param>
        /// <param name="hasStaleUpgradeBackup">是否存在残留升级备份（UpgradeSnapshot.HasBackup）</param>
        /// <param name="hasPendingJournal">是否存在未完成的安装 journal</param>
        /// <param name="modifyRequested">是否显式请求组件修改安装（v1.3.4：来自 ctx __requestModify，
        ///   由组件选择页/维护入口驱动；不请求时维持 SnapshotRepair 完整重装零回归）</param>
        public static Mode Decide(InstallVersionAction action, bool detectedFromManifest,
                                  bool hasStaleUpgradeBackup, bool hasPendingJournal, bool modifyRequested)
        {
            if (action != InstallVersionAction.Repair) return Mode.None;

            // 续装与 repair 都要改安装目录，两者不能并发：未提交 journal 优先续装。
            if (hasPendingJournal) return Mode.ResumeFirst;
            // 残留升级备份=上次崩溃留下的升级/repair，先清理再决策，避免"续装成功却恢复旧版"。
            if (hasStaleUpgradeBackup) return Mode.SnapshotStale;
            // 无精确清单（仅 ARP）时无从得知要修复哪些文件，冒进快照会把未知状态挪走，降级覆盖。
            if (!detectedFromManifest) return Mode.PlainOverwrite;

            // v1.3.4 务实版 Modify：显式请求修改 + 状态干净 + 精确清单 → 组件修改安装。
            // 仍走快照式原子重装（按当前勾选组件集裁剪 plan），故增删组件后的卸载清单
            // 由 FromPlan(裁剪后 plan) 生成，与磁盘内容一致；不做组件级差异更新（v2.0）。
            if (modifyRequested) return Mode.ComponentModify;

            return Mode.SnapshotRepair;
        }

        /// <summary>决策是否应走快照式原子重装（ComponentModify 复用同一原子性）。</summary>
        public static bool UsesSnapshot(Mode mode)
        {
            return mode == Mode.SnapshotRepair || mode == Mode.ComponentModify;
        }

        /// <summary>人类可读理由，供运行时日志/诊断。</summary>
        public static string Describe(Mode mode)
        {
            switch (mode)
            {
                case Mode.SnapshotRepair: return "同版本修复：快照式完整重装（旧目录备份，失败可回滚）";
                case Mode.ComponentModify: return "同版本修改安装：按选定组件快照式重装（组件增删，失败可回滚）";
                case Mode.PlainOverwrite: return "同版本修复：无精确卸载清单，降级为覆盖安装";
                case Mode.SnapshotStale: return "同版本修复：检测到残留升级备份，先清理再修复";
                case Mode.ResumeFirst: return "同版本修复：检测到未完成安装，先续装再修复";
                default: return "普通安装";
            }
        }
    }
}
