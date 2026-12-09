using System;
using System.Collections.Generic;
using SetupCraft.Core.Plan;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// v2.0 组件级增量：差异规划器（纯函数，net40、零 IO、确定性）。
    /// 输入：目标组件集 + 已装状态 + 本次（已按目标组件集裁剪的）完整 plan。
    /// 输出：组件级差异（新增/删除/修复/不变）+ 增量执行计划。
    ///
    /// 语义：
    ///  - 新增组件（目标有、已装无）：其动作全部执行。
    ///  - 删除组件（已装有、目标无）：其文件从状态清单中收集，产出"待删除文件"指令。
    ///  - 修复组件（两方都有）：用 InstallManifestSha 校验已装文件哈希，损坏则重跑该组件动作；
    ///    无状态记录（旧版/首次）按需修复处理，保守全量重跑。
    ///  - 不变组件：不产出动作。
    ///  - 无 Feature 的动作（空=始终安装）始终执行。
    ///
    /// 本轮只做"差异决策 + 文件校验"；覆盖前精确备份/组件级回滚留待下一轮，
    /// 失败安全网仍是整目录 UpgradeSnapshot（由 SetupRuntime 兜底）。
    /// </summary>
    public sealed class ComponentDiff
    {
        public List<string> Added { get; set; }
        public List<string> Removed { get; set; }
        public List<string> Repaired { get; set; }
        public List<string> Unchanged { get; set; }
        /// <summary>本次应执行的动作（新增+修复组件的动作 + 无组件动作）。</summary>
        public List<PlanAction> ActionsToRun { get; set; }
        /// <summary>应删除的文件绝对路径或相对路径（来自被删除组件的状态清单）。</summary>
        public List<string> FilesToDelete { get; set; }

        public ComponentDiff()
        {
            Added = new List<string>();
            Removed = new List<string>();
            Repaired = new List<string>();
            Unchanged = new List<string>();
            ActionsToRun = new List<PlanAction>();
            FilesToDelete = new List<string>();
        }

        /// <summary>
        /// 把待删文件转为可执行的 DeleteFiles 动作（供接线合并进增量 plan）。
        /// 状态清单里存的是相对安装目录路径，这里解析为绝对路径——DeleteFilesExecutor 直接按 target
        /// 调用 File.Exists/File.Delete，相对路径会错误地相对当前工作目录。
        /// </summary>
        public List<PlanAction> BuildDeleteActions(string installDir)
        {
            List<PlanAction> result = new List<PlanAction>();
            for (int i = 0; i < FilesToDelete.Count; i++)
            {
                string rel = (FilesToDelete[i] ?? string.Empty).Replace('/', System.IO.Path.DirectorySeparatorChar);
                bool rooted;
                try { rooted = System.IO.Path.IsPathRooted(rel); } catch { rooted = false; }
                string full = rooted ? rel : System.IO.Path.Combine(installDir ?? string.Empty, rel);
                PlanAction a = new PlanAction();
                a.Id = "cmp-del-" + i.ToString("D3");
                a.Action = ActionIds.DeleteFiles;
                a.Feature = string.Empty;
                a.Args["target"] = full;
                a.IdempotencyKey = "cmp-del:" + full;
                result.Add(a);
            }
            return result;
        }

        /// <summary>保留旧签名（相对路径原样，供既有单测零改动）。</summary>
        public List<PlanAction> BuildDeleteActions()
        {
            List<PlanAction> result = new List<PlanAction>();
            for (int i = 0; i < FilesToDelete.Count; i++)
            {
                PlanAction a = new PlanAction();
                a.Id = "cmp-del-" + i.ToString("D3");
                a.Action = ActionIds.DeleteFiles;
                a.Feature = string.Empty;
                a.Args["target"] = FilesToDelete[i];
                a.IdempotencyKey = "cmp-del:" + FilesToDelete[i];
                result.Add(a);
            }
            return result;
        }
    }

    public static class ComponentDiffPlanner
    {
        /// <summary>
        /// 规划组件增量差异。
        /// </summary>
        /// <param name="targetFeatures">本次目标组件集（已勾选，含必选）。</param>
        /// <param name="installed">已装组件状态（null 或空=首次安装，全部按新增）。</param>
        /// <param name="fullPlan">本次已按目标组件集裁剪的完整 plan。</param>
        /// <param name="installDir">安装目录（用于校验已装文件哈希）。</param>
        public static ComponentDiff Plan(IList<string> targetFeatures, ComponentState installed,
                                         InstallPlan fullPlan, string installDir)
        {
            ComponentDiff diff = new ComponentDiff();
            if (fullPlan == null) return diff;

            HashSet<string> target = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (targetFeatures != null)
                foreach (string f in targetFeatures)
                    if (!string.IsNullOrEmpty(f)) target.Add(f);

            bool hasInstalledState = installed != null && installed.InstalledFeatures.Count > 0;

            // 1) 组件分类
            foreach (string f in target)
            {
                if (!hasInstalledState || !installed.HasFeature(f)) { diff.Added.Add(f); continue; }
                // 两方都有：校验该组件文件哈希
                List<ComponentFile> files = installed.FilesOf(f);
                bool damaged = files == null || HasDamagedFile(files, installDir);
                if (damaged) diff.Repaired.Add(f); else diff.Unchanged.Add(f);
            }
            if (hasInstalledState)
                foreach (string f in installed.InstalledFeatures)
                    if (!target.Contains(f)) diff.Removed.Add(f);

            Sort(diff.Added); Sort(diff.Removed); Sort(diff.Repaired); Sort(diff.Unchanged);

            // 2) 收集被删组件的文件
            if (hasInstalledState)
                foreach (string f in diff.Removed)
                {
                    List<ComponentFile> files = installed.FilesOf(f);
                    if (files == null) continue;
                    foreach (ComponentFile cf in files)
                        if (cf != null && !string.IsNullOrEmpty(cf.Path) && !diff.FilesToDelete.Contains(cf.Path))
                            diff.FilesToDelete.Add(cf.Path);
                }
            Sort(diff.FilesToDelete);

            // 3) 选动作：无组件动作始终执行；组件动作仅当该组件属于新增/修复时执行
            HashSet<string> needRun = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in diff.Added) needRun.Add(f);
            foreach (string f in diff.Repaired) needRun.Add(f);

            foreach (PlanAction a in fullPlan.Actions)
            {
                if (string.IsNullOrEmpty(a.Feature) || needRun.Contains(a.Feature))
                    diff.ActionsToRun.Add(a);
            }
            return diff;
        }

        /// <summary>该组件是否有损坏文件：缺文件或 SHA256 不符（空哈希视为未知=损坏，保守重跑）。</summary>
        private static bool HasDamagedFile(List<ComponentFile> files, string installDir)
        {
            if (files == null || files.Count == 0) return false;
            foreach (ComponentFile cf in files)
            {
                if (cf == null || string.IsNullOrEmpty(cf.Path) || string.IsNullOrEmpty(cf.Sha256)) return true;
                string full = PathIsRooted(cf.Path) ? cf.Path : System.IO.Path.Combine(installDir ?? string.Empty, cf.Path);
                if (!System.IO.File.Exists(full)) return true;
                if (!string.Equals(InstallManifestSha.ComputeSha256(full), cf.Sha256, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool PathIsRooted(string p)
        {
            try { return System.IO.Path.IsPathRooted(p); } catch { return false; }
        }

        private static void Sort(List<string> list) { list.Sort(StringComparer.Ordinal); }

        /// <summary>
        /// 从执行完成的 plan + 安装目录构建"本次已装组件状态"（供提交后写状态文件）。
        /// 文件清单来自 plan 中带 Feature 的动作的 target/path 参数，哈希现算。
        /// </summary>
        public static ComponentState Snapshot(InstallPlan plan, IList<string> targetFeatures,
                                               string appName, string appVersion, string installDir)
        {
            ComponentState s = new ComponentState();
            s.AppName = appName ?? string.Empty;
            s.AppVersion = appVersion ?? string.Empty;
            s.InstallDir = installDir ?? string.Empty;
            if (targetFeatures != null)
                foreach (string f in targetFeatures)
                    if (!string.IsNullOrEmpty(f) && !s.InstalledFeatures.Contains(f)) s.InstalledFeatures.Add(f);
            Sort(s.InstalledFeatures);

            // 按 Feature 分组收集带 target/path 的动作产物文件
            Dictionary<string, List<string>> byFeature = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (plan != null)
                foreach (PlanAction a in plan.Actions)
                {
                    if (a.Action != ActionIds.CopyFiles && a.Action != ActionIds.ExtractFiles && a.Action != ActionIds.WriteConfig)
                        continue;
                    string path = a.Arg("target", a.Arg("path", string.Empty));
                    if (string.IsNullOrEmpty(path)) continue;
                    string feat = a.Feature ?? string.Empty;
                    List<string> list;
                    if (!byFeature.TryGetValue(feat, out list)) { list = new List<string>(); byFeature[feat] = list; }
                    if (!list.Contains(path)) list.Add(path);
                }
            foreach (KeyValuePair<string, List<string>> kv in byFeature)
            {
                List<ComponentFile> files = new List<ComponentFile>();
                foreach (string p in kv.Value)
                {
                    if (string.IsNullOrEmpty(p) || !System.IO.File.Exists(p)) continue;
                    files.Add(new ComponentFile { Path = ToRelative(p, installDir), Sha256 = InstallManifestSha.ComputeSha256(p), Size = new System.IO.FileInfo(p).Length });
                }
                s.SetFiles(kv.Key, files);
            }
            return s;
        }

        private static string ToRelative(string full, string root)
        {
            if (string.IsNullOrEmpty(root)) return full;
            try
            {
                string f = System.IO.Path.GetFullPath(full);
                string r = System.IO.Path.GetFullPath(root);
                if (f.StartsWith(r, StringComparison.OrdinalIgnoreCase) && f.Length > r.Length)
                    return f.Substring(r.Length).TrimStart(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            }
            catch { }
            return full;
        }
    }
}
