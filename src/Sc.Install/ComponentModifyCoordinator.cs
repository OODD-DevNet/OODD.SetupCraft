using System;
using System.Collections.Generic;
using System.IO;
using SetupCraft.Core.Install;
using SetupCraft.Core.Plan;

namespace SetupCraft.Install
{
    /// <summary>
    /// v2.0 组件级增量修改的编排结果（纯数据）。
    /// </summary>
    public sealed class ComponentModifyBuild
    {
        /// <summary>本次实际执行的增量 plan（仅新增/修复组件动作 + 删除文件动作 + 原钩子）。</summary>
        public InstallPlan IncrementalPlan { get; set; }
        /// <summary>差异诊断（供日志/测试）。</summary>
        public ComponentDiff Diff { get; set; }
    }

    /// <summary>
    /// v2.0 完整版 Modify 的纯逻辑编排（net40、零 UI、可单测）。
    /// 把"已装状态 + 目标组件集 + 完整 plan"变成"增量执行计划"；执行成功后从 ctx 的
    /// __copied_* 实际落盘清单构建下一版组件状态（含哈希），供下次修改做差异判断。
    ///
    /// 关键正确性：
    ///  - 删除动作 target 必须是绝对路径（状态清单存相对路径，DeleteFilesExecutor 按 target 直接删）。
    ///  - 增量 plan 必须保留完整 plan 的生命周期钩子，否则 after_install/run 钩子丢失。
    ///  - 下一版状态必须基于实际落盘文件（ctx.__copied_*），不能用动作的 target（CopyFiles 的 target 是目录）。
    /// </summary>
    public static class ComponentModifyCoordinator
    {
        /// <summary>执行前：组装增量 plan。</summary>
        public static ComponentModifyBuild Build(IList<string> targetFeatures, ComponentState installed,
            InstallPlan fullPlan, string installDir)
        {
            ComponentModifyBuild result = new ComponentModifyBuild();
            if (fullPlan == null) return result;

            ComponentDiff diff = ComponentDiffPlanner.Plan(targetFeatures, installed, fullPlan, installDir);
            result.Diff = diff;

            InstallPlan inc = new InstallPlan();
            // 动作：差异规划选出的（新增+修复组件动作 + 无组件动作），再并入删除文件动作。
            foreach (PlanAction a in diff.ActionsToRun) inc.Actions.Add(a);
            foreach (PlanAction a in diff.BuildDeleteActions(installDir)) inc.Actions.Add(a);
            // 钩子原样保留（差异规划只管动作，钩子生命周期不变）。
            foreach (PlanHook h in fullPlan.Hooks) inc.Hooks.Add(h);
            foreach (string w in fullPlan.Warnings) inc.Warnings.Add(w);
            inc.RequiredBytes = fullPlan.RequiredBytes;
            inc.Seal();

            result.IncrementalPlan = inc;
            return result;
        }

        /// <summary>
        /// 执行成功后：构建下一版组件状态。
        /// 未变组件继承旧清单；新增/修复组件从 ctx.__copied_* 收集本轮实际落盘文件并算哈希。
        /// </summary>
        public static ComponentState BuildNextState(IList<string> targetFeatures, ComponentState installed,
            InstallPlan fullPlan, ComponentDiff diff, InstallContext ctx,
            string appName, string appVersion, string installDir)
        {
            ComponentState next = new ComponentState();
            next.AppName = appName ?? string.Empty;
            next.AppVersion = appVersion ?? string.Empty;
            next.InstallDir = installDir ?? string.Empty;
            if (targetFeatures != null)
                foreach (string f in targetFeatures)
                    if (!string.IsNullOrEmpty(f) && !next.InstalledFeatures.Contains(f))
                        next.InstalledFeatures.Add(f);
            next.InstalledFeatures.Sort(StringComparer.Ordinal);

            if (fullPlan == null) return next;

            // 先继承未变组件的旧清单（本轮没执行其动作，文件没动）。
            if (installed != null && diff != null)
                foreach (string f in diff.Unchanged)
                {
                    List<ComponentFile> old = installed.FilesOf(f);
                    if (old != null) next.SetFiles(f, new List<ComponentFile>(old));
                }

            // 收集本轮实际落盘文件：按动作的 Feature 归类。
            Dictionary<string, Dictionary<string, ComponentFile>> byFeature =
                new Dictionary<string, Dictionary<string, ComponentFile>>(StringComparer.OrdinalIgnoreCase);
            foreach (PlanAction a in fullPlan.Actions)
            {
                if (a.Action != ActionIds.CopyFiles && a.Action != ActionIds.ExtractFiles && a.Action != ActionIds.WriteConfig)
                    continue;
                // 优先按 action.Id 取（不受 target 派生 IdempotencyKey 碰撞影响）；
                // 回退旧 key 兼容历史/测试构造（测试里直接 Set __copied_<IdempotencyKey>）。
                string wrote = ctx == null ? null : ctx.Get("__copied_id_" + a.Id, null);
                if (string.IsNullOrEmpty(wrote)) wrote = ctx.Get("__copied_" + a.IdempotencyKey, null);
                if (string.IsNullOrEmpty(wrote)) continue;
                string feat = a.Feature ?? string.Empty;
                Dictionary<string, ComponentFile> files;
                if (!byFeature.TryGetValue(feat, out files)) { files = new Dictionary<string, ComponentFile>(StringComparer.OrdinalIgnoreCase); byFeature[feat] = files; }
                foreach (string p in wrote.Split(';'))
                {
                    if (string.IsNullOrEmpty(p) || !File.Exists(p) || files.ContainsKey(p)) continue;
                    string sha = InstallManifestSha.ComputeSha256(p);
                    files[p] = new ComponentFile
                    {
                        Path = ToRelative(p, installDir),
                        Sha256 = sha,
                        Size = new FileInfo(p).Length
                    };
                }
            }
            foreach (KeyValuePair<string, Dictionary<string, ComponentFile>> kv in byFeature)
            {
                List<ComponentFile> list = new List<ComponentFile>(kv.Value.Values);
                list.Sort(delegate(ComponentFile x, ComponentFile y) { return StringComparer.Ordinal.Compare(x.Path, y.Path); });
                // 本轮有落盘的组件覆盖旧清单；否则保留上面继承的未变清单。
                next.SetFiles(kv.Key, list);
            }
            return next;
        }

        /// <summary>
        /// 全新安装/普通覆盖/修复成功后写初始组件状态（有组件定义时）。
        /// 等价于"所有目标组件都是新增"，复用 BuildNextState 从 ctx.__copied_* 收集实际落盘文件。
        /// 这是让"第一次同版本 Modify 就能走增量"的关键——状态文件不能晚一轮才写。
        /// </summary>
        public static ComponentState BuildFullState(IList<string> targetFeatures, InstallPlan fullPlan,
            InstallContext ctx, string appName, string appVersion, string installDir)
        {
            if (fullPlan == null) return null;
            bool hasFeature = false;
            foreach (PlanAction a in fullPlan.Actions)
                if (!string.IsNullOrEmpty(a.Feature)) { hasFeature = true; break; }
            if (!hasFeature) return null; // 无组件工程不写状态文件（零回归）

            ComponentDiff allAdded = new ComponentDiff();
            if (targetFeatures != null)
                foreach (string f in targetFeatures)
                    if (!string.IsNullOrEmpty(f)) allAdded.Added.Add(f);
            return BuildNextState(targetFeatures, null, fullPlan, allAdded, ctx, appName, appVersion, installDir);
        }

        private static string ToRelative(string full, string root)
        {
            if (string.IsNullOrEmpty(root)) return full;
            try
            {
                string f = Path.GetFullPath(full);
                string r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (f.StartsWith(r, StringComparison.OrdinalIgnoreCase) && f.Length > r.Length)
                    return f.Substring(r.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch { }
            return full;
        }
    }
}
