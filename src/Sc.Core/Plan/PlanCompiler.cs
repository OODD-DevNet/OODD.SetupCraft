using System;
using System.Collections.Generic;
using SetupCraft.Core.Install;

namespace SetupCraft.Core.Plan
{
    /// <summary>
    /// PlanCompiler —— 把 MANIFEST + InstallContext 编译成可回滚的 InstallPlan（核心第一原则的中段）。
    /// 只读变量，不受页面结构影响；同一变量序列必得同一 PlanHash（NFR-16）。
    /// 每个副作用动作必须有 rollback（§4.2），这里按动作类型自动生成逆动作。
    /// net40、零 UI 依赖、同步、确定性。
    /// </summary>
    public sealed class PlanCompiler
    {
        public InstallPlan Compile(ManifestInput manifest, InstallContext ctx)
        {
            if (manifest == null) throw new ArgumentNullException("manifest");
            if (ctx == null) throw new ArgumentNullException("ctx");

            InstallPlan plan = new InstallPlan();

            // 组件选择集合（编译期固定，运行时不可变）。
            // ApplyFeatureFilter=false 时不做组件裁剪（旧工程/无组件定义零回归）。
            HashSet<string> selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (manifest.ApplyFeatureFilter)
                foreach (string c in manifest.SelectedComponents)
                    if (!string.IsNullOrEmpty(c)) selected.Add(c);

            // 把清单变量写入上下文（清单默认值；页面写的值应已在 ctx 中，页面优先）
            foreach (KeyValuePair<string, string> kv in manifest.Variables)
                if (!ctx.Contains(kv.Key)) ctx.Set(kv.Key, kv.Value);

            int seq = 0;
            // Issue #2：按阶段（prepare→install→finalize）稳定排序，同级保持原顺序。
            List<ActionInput> ordered = StableSortByPhase(manifest.Actions);
            foreach (ActionInput a in ordered)
            {
                seq++;
                // 组件裁剪：动作声明了 Feature 且该组件未被选中 → 不进计划（对标 Inno/WiX Feature）
                if (manifest.ApplyFeatureFilter && !string.IsNullOrEmpty(a.Feature) && !selected.Contains(a.Feature))
                    continue;
                // 条件为假的动作不进计划（编译期裁剪，运行时不可变）
                if (!PlanCondition.Evaluate(a.When, ctx)) continue;

                PlanAction step = new PlanAction();
                step.Id = string.IsNullOrEmpty(a.Id) ? "act-" + seq.ToString("D3") : a.Id;
                step.Action = a.Kind;
                step.When = a.When ?? string.Empty;
                step.Feature = a.Feature ?? string.Empty; // v2.0 组件级增量：透传归属，供差异规划消费
                step.RequiresElevation = a.RequiresElevation;
                foreach (KeyValuePair<string, string> kv in a.Params)
                {
                    bool resolved;
                    step.Args[kv.Key] = ctx.Expand(kv.Value, out resolved);
                    if (!resolved)
                        plan.Warnings.Add("动作 " + step.Id + " 的参数 " + kv.Key + " 含未解析占位符：" + kv.Value);
                }
                step.IdempotencyKey = step.Action + ":" + step.Arg("target", step.Arg("path", step.Id));

                PlanAction rb = BuildRollback(step);
                if (rb == null)
                {
                    plan.Warnings.Add("动作 " + step.Id + "（" + step.Action + "）无逆动作，标记为不可回滚");
                }
                step.Rollback = rb;
                plan.Actions.Add(step);
            }

            // 编译生命周期钩子：变量展开 + 条件裁剪 + 时机校验（无效时机记警告并跳过）
            seq = 0;
            foreach (HookDef h in manifest.Hooks)
            {
                seq++;
                if (!HookPoints.IsValid(h.Point))
                {
                    plan.Warnings.Add("钩子 " + h.Id + " 的时机无效：" + h.Point);
                    continue;
                }
                if (!PlanCondition.Evaluate(h.When, ctx)) continue;
                bool resolved;
                PlanHook ph = new PlanHook();
                ph.Id = string.IsNullOrEmpty(h.Id) ? "hook-" + seq.ToString("D3") : h.Id;
                ph.Point = h.Point;
                ph.Command = ctx.Expand(h.Command, out resolved);
                if (!resolved) plan.Warnings.Add("钩子 " + ph.Id + " 含未解析占位符：" + h.Command);
                ph.ContinueOnError = h.ContinueOnError;
                ph.ActionFilter = h.ActionFilter ?? string.Empty;
                ph.TimeoutMs = h.TimeoutMs < 0 ? 0 : h.TimeoutMs; // 负数按不限处理
                plan.Hooks.Add(ph);
            }

            plan.Seal();
            return plan;
        }

        /// <summary>
        /// 按动作类型自动生成逆动作（§7.2 补偿动作表）。
        /// 返回 null 表示该动作不可自动回滚（如 Run 且无 compensatingAction）。
        /// </summary>
        private static PlanAction BuildRollback(PlanAction a)
        {
            switch (a.Action)
            {
                case ActionIds.EnsureDir:
                    // 仅当目录为空才删除（由执行器判定），逆动作携带 same flag
                    return Make(a, ActionIds.RemoveDirIfEmpty, "path", a.Arg("path", string.Empty));
                case ActionIds.CopyFiles:
                case ActionIds.ExtractFiles:
                    return Make(a, ActionIds.DeleteFiles, "target", a.Arg("target", string.Empty));
                case ActionIds.WriteRegistry:
                    return Make(a, ActionIds.DeleteRegistryValue,
                        "key", a.Arg("key", string.Empty), "name", a.Arg("name", string.Empty));
                case ActionIds.CreateShortcut:
                    return Make(a, ActionIds.DeleteShortcut, "path", a.Arg("path", string.Empty));
                case ActionIds.SetEnvVar:
                    return Make(a, ActionIds.RestoreEnvVar,
                        "name", a.Arg("name", string.Empty), "oldValue", a.Arg("oldValue", string.Empty));
                case ActionIds.RegisterService:
                    return Make(a, ActionIds.UnregisterService, "name", a.Arg("name", string.Empty));
                case ActionIds.FileAssociation:
                    return Make(a, ActionIds.RemoveFileAssociation, "ext", a.Arg("ext", string.Empty));
                case ActionIds.RegisterUninstall:
                    return Make(a, ActionIds.UnregisterUninstall, "id", a.Arg("id", string.Empty));
                case ActionIds.WriteConfig:
                    return Make(a, ActionIds.DeleteFiles, "target", a.Arg("target", string.Empty));
                case ActionIds.DeleteFiles: // 幂等的删除动作本身不需要逆（简化）
                case ActionIds.RemoveDirIfEmpty:
                case ActionIds.DeleteRegistryValue:
                case ActionIds.DeleteShortcut:
                case ActionIds.RestoreEnvVar:
                    return null; // 逆动作本身不可再逆（避免无限递归）
                default:
                    // Run 等自定义动作：若声明了 compensatingAction 则采用
                    string comp = a.Arg("compensatingAction", null);
                    return comp == null ? null : Make(a, comp, "command", a.Arg("compensation", string.Empty));
            }
        }

        /// <summary>Issue #2：阶段 rank（prepare=0/install=1/finalize=2），未知按 install。</summary>
        private static int PhaseRank(string phase)
        {
            if (string.Equals(phase, "prepare", StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.Equals(phase, "finalize", StringComparison.OrdinalIgnoreCase)) return 2;
            return 1;
        }

        /// <summary>按阶段稳定排序（不用 OrderBy 以兼容 net40 Linq 稳定性顾虑，显式分桶）。</summary>
        private static List<ActionInput> StableSortByPhase(List<ActionInput> actions)
        {
            List<ActionInput> result = new List<ActionInput>();
            for (int r = 0; r <= 2; r++)
                foreach (ActionInput a in actions)
                    if (PhaseRank(a.Phase) == r) result.Add(a);
            return result;
        }

        private static PlanAction Make(PlanAction src, string action, params string[] kv)
        {
            PlanAction r = new PlanAction();
            r.Id = "rb-" + src.Id;
            r.Action = action;
            r.RequiresElevation = src.RequiresElevation;
            r.IdempotencyKey = "rb:" + src.IdempotencyKey;
            for (int i = 0; i + 1 < kv.Length; i += 2) r.Args[kv[i]] = kv[i + 1] ?? string.Empty;
            return r;
        }
    }

    /// <summary>动作类型 id（编译期/执行期共用的字面量，零 UI 依赖）。</summary>
    public static class ActionIds
    {
        public const string EnsureDir = "EnsureDir";
        public const string CopyFiles = "CopyFiles";
        public const string ExtractFiles = "ExtractFiles";
        public const string CreateShortcut = "CreateShortcut";
        public const string WriteRegistry = "WriteRegistry";
        public const string SetEnvVar = "SetEnvVar";
        public const string RegisterService = "RegisterService";
        public const string FileAssociation = "FileAssociation";
        public const string RegisterUninstall = "RegisterUninstall";
        public const string WriteConfig = "WriteConfig";
        public const string Run = "Run";

        // 逆动作
        public const string RemoveDirIfEmpty = "RemoveDirIfEmpty";
        public const string DeleteFiles = "DeleteFiles";
        public const string DeleteShortcut = "DeleteShortcut";
        public const string DeleteRegistryValue = "DeleteRegistryValue";
        public const string RestoreEnvVar = "RestoreEnvVar";
        public const string UnregisterService = "UnregisterService";
        public const string RemoveFileAssociation = "RemoveFileAssociation";
        public const string UnregisterUninstall = "UnregisterUninstall";

        public static bool TryMapStudioKind(string studioKind, out string actionId)
        {
            if (string.Equals(studioKind, "copyFiles", StringComparison.OrdinalIgnoreCase)) { actionId = CopyFiles; return true; }
            if (string.Equals(studioKind, "writeRegistry", StringComparison.OrdinalIgnoreCase)) { actionId = WriteRegistry; return true; }
            if (string.Equals(studioKind, "createShortcut", StringComparison.OrdinalIgnoreCase)) { actionId = CreateShortcut; return true; }
            if (string.Equals(studioKind, "setEnvVar", StringComparison.OrdinalIgnoreCase)) { actionId = SetEnvVar; return true; }
            if (string.Equals(studioKind, "registerService", StringComparison.OrdinalIgnoreCase)) { actionId = RegisterService; return true; }
            if (string.Equals(studioKind, "fileAssociation", StringComparison.OrdinalIgnoreCase)) { actionId = FileAssociation; return true; }
            if (string.Equals(studioKind, "registerUninstall", StringComparison.OrdinalIgnoreCase)) { actionId = RegisterUninstall; return true; }
            if (string.Equals(studioKind, "ensureDir", StringComparison.OrdinalIgnoreCase)) { actionId = EnsureDir; return true; }
            if (string.Equals(studioKind, "extractFiles", StringComparison.OrdinalIgnoreCase)) { actionId = ExtractFiles; return true; }
            if (string.Equals(studioKind, "deleteFiles", StringComparison.OrdinalIgnoreCase)) { actionId = DeleteFiles; return true; }
            if (string.Equals(studioKind, "writeConfig", StringComparison.OrdinalIgnoreCase)) { actionId = WriteConfig; return true; }
            if (string.Equals(studioKind, "run", StringComparison.OrdinalIgnoreCase)) { actionId = Run; return true; }
            // 删除/注销类：执行器已注册，放开给用户显式编排（与回滚逆动作共用同一 ActionId）。
            if (string.Equals(studioKind, "deleteRegistryValue", StringComparison.OrdinalIgnoreCase)) { actionId = DeleteRegistryValue; return true; }
            if (string.Equals(studioKind, "deleteShortcut", StringComparison.OrdinalIgnoreCase)) { actionId = DeleteShortcut; return true; }
            if (string.Equals(studioKind, "restoreEnvVar", StringComparison.OrdinalIgnoreCase)) { actionId = RestoreEnvVar; return true; }
            if (string.Equals(studioKind, "unregisterService", StringComparison.OrdinalIgnoreCase)) { actionId = UnregisterService; return true; }
            if (string.Equals(studioKind, "unregisterUninstall", StringComparison.OrdinalIgnoreCase)) { actionId = UnregisterUninstall; return true; }
            actionId = null;
            return false;
        }
    }
}
