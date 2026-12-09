using SetupCraft.Core.Install;
using SetupCraft.Core.Plan;
using SetupCraft.Pack;

namespace SetupCraft.Install
{
    /// <summary>
    /// 文件复制策略聚合（Issue #3 + #43）：把 overwrite / onLocked 及其关联参数从 PlanAction
    /// 解析为一次调用所需的选项对象，避免方法签名爆炸。net40 / C#5。
    /// </summary>
    internal sealed class CopyOptions
    {
        public string Overwrite;
        public string OnLocked;
        /// <summary>v2.1：分号分隔的相对路径前缀排除（如 "docs\\"），命中者不复制。null = 不排除。</summary>
        public string Exclude;
        public int RetryCount;
        public int RetryIntervalMs;
        public string StopProcessName;
        public InstallContext Context;

        public static readonly CopyOptions Default = new CopyOptions();

        static CopyOptions()
        {
            Default.Overwrite = OverwritePolicy.Always;
            Default.OnLocked = LockedFilePolicy.Fail;
        }

        public static CopyOptions From(PlanAction action)
        {
            CopyOptions o = new CopyOptions();
            o.Overwrite = action.Arg("overwrite", OverwritePolicy.Always);
            o.OnLocked = action.Arg("onLocked", LockedFilePolicy.Fail);
            o.Exclude = action.Arg("exclude", null);
            int.TryParse(action.Arg("retry", "0"), out o.RetryCount);
            int.TryParse(action.Arg("retryIntervalMs", "0"), out o.RetryIntervalMs);
            o.StopProcessName = action.Arg("stopProcess", string.Empty);
            return o;
        }

        /// <summary>附上安装上下文（供 pendingReboot 登记）。ExecuteResolved 调用。</summary>
        public CopyOptions With(InstallContext ctx)
        {
            this.Context = ctx;
            return this;
        }
    }
}
