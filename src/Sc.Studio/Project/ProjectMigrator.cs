using System;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;

namespace SetupCraft.Studio.Project
{
    /// <summary>
    /// 工程 schema 迁移管线（Issue #46）。按 schemaVersion 分级升级，每级显式处理字段默认值/
    /// 结构变化。加载时若版本高于当前支持，明确拒绝（抛 ProjectVersionTooNewException）而非静默按默认值打开。
    /// net40 / C#5。
    /// </summary>
    public static class ProjectMigrator
    {
        /// <summary>当前支持的最高 schema 版本。</summary>
        public const int CurrentVersion = 1;

        /// <summary>
        /// 把工程从旧版本迁移到 CurrentVersion。返回是否发生了迁移（供日志/诊断）。
        /// 版本过高 → 抛 ProjectVersionTooNewException；版本 ≤0 → 按 1 处理（兼容异常数据）。
        /// </summary>
        public static bool Migrate(StudioProject p, out string[] diagnostics)
        {
            System.Collections.Generic.List<string> diags = new System.Collections.Generic.List<string>();
            int v = p.SchemaVersion;
            if (v <= 0) { diags.Add("schemaVersion=" + v + " 非法，按 1 处理"); v = 1; p.SchemaVersion = 1; }
            if (v > CurrentVersion)
                throw new ProjectVersionTooNewException(v, CurrentVersion);

            // 逐级迁移（当前仅 v1，未来在此添加 if (v < 2) { ...; v = 2; } 等）。
            while (v < CurrentVersion)
            {
                // 预留：每一级迁移显式处理字段改名/默认值/结构变化。
                v++;
                diags.Add("已迁移到 schemaVersion=" + v);
            }
            p.SchemaVersion = CurrentVersion;

            // 版本无关的兜底：集合字段为 null 时补空（区分"老版本合法缺失"与数据损坏由调用方决定）。
            if (p.Pages == null) p.Pages = new System.Collections.Generic.List<PageModel>();
            if (p.UninstallPages == null) p.UninstallPages = new System.Collections.Generic.List<PageModel>();
            if (p.Actions == null) p.Actions = new System.Collections.Generic.List<InstallAction>();
            if (p.Features == null) p.Features = new System.Collections.Generic.List<FeatureModel>();
            if (p.Hooks == null) p.Hooks = new System.Collections.Generic.List<HookDef>();
            if (p.Variables == null) p.Variables = new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal);
            if (p.I18n == null) p.I18n = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            if (p.PayloadSources == null) p.PayloadSources = new System.Collections.Generic.List<string>();
            if (p.PayloadInclude == null) p.PayloadInclude = new System.Collections.Generic.List<string>();
            if (p.PayloadExclude == null) p.PayloadExclude = new System.Collections.Generic.List<string>();
            if (p.UninstallExclude == null) p.UninstallExclude = new System.Collections.Generic.List<string>();
            if (p.Architectures == null) p.Architectures = new System.Collections.Generic.List<string>();
            if (p.MinOsVersion == null) p.MinOsVersion = string.Empty;
            if (p.UpgradeUninstallCommand == null) p.UpgradeUninstallCommand = string.Empty;
            if (p.UninstallKeepDataText == null) p.UninstallKeepDataText = string.Empty;
            if (p.Prerequisites == null) p.Prerequisites = new System.Collections.Generic.List<Prerequisite>();
            if (p.RunAfterFinishPath == null) p.RunAfterFinishPath = string.Empty;
            if (p.RunAfterFinishArgs == null) p.RunAfterFinishArgs = string.Empty;
            if (p.RunAfterFinishWorkDir == null) p.RunAfterFinishWorkDir = string.Empty;
            if (p.PayloadByArch == null) p.PayloadByArch = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (p.Scripts == null) p.Scripts = new System.Collections.Generic.List<SetupCraft.Core.Install.ScriptEntry>();
            if (p.Resources == null) p.Resources = new System.Collections.Generic.List<ResourceEntry>();
            if (p.UpgradePolicy == null) p.UpgradePolicy = SetupCraft.Core.Install.InstallVersionStrategies.Upgrade;

            diagnostics = diags.ToArray();
            return diags.Count > 0;
        }
    }

    /// <summary>工程版本高于当前 Studio 支持时抛出，携带版本信息供 CLI/UI 给出升级提示。</summary>
    public sealed class ProjectVersionTooNewException : Exception
    {
        public int FoundVersion { get; private set; }
        public int SupportedVersion { get; private set; }
        public ProjectVersionTooNewException(int found, int supported)
            : base("工程 schemaVersion=" + found + " 高于当前 Studio 支持的版本 " + supported +
                   "。请升级 SetupCraft Studio 后重试，勿用旧版打开（可能丢失字段）。")
        {
            FoundVersion = found;
            SupportedVersion = supported;
        }
    }
}
