using System;
using System.Collections.Generic;
using System.Text;
using SetupCraft.Core.Install;

namespace SetupCraft.Core.Plan
{
    /// <summary>
    /// 一个计划动作（§4.2 PlanAction）。有序、带条件、带逆动作、可幂等。
    /// 所有副作用动作必须声明 Rollback，或由 PlanCompiler 自动生成逆动作。
    /// 参数是已展开的确定性字符串字典（不含 UI/页面结构信息）。
    /// </summary>
    public sealed class PlanAction
    {
        public string Id { get; set; }
        public string Action { get; set; }
        public string When { get; set; }          // 条件表达式，空=always
        /// <summary>
        /// v2.0 组件级增量：动作归属的 Feature Id（空=不属于任何组件=总是安装）。
        /// 编译期由 ActionInput.Feature 透传，运行期据此做组件增删改差异；
        /// 不参与 PlanHash（见 Seal），故不影响确定性/旧工程。
        /// </summary>
        public string Feature { get; set; }
        public bool RequiresElevation { get; set; }
        public Dictionary<string, string> Args { get; set; }
        public PlanAction Rollback { get; set; }
        public string IdempotencyKey { get; set; }

        public PlanAction()
        {
            Id = string.Empty;
            Action = string.Empty;
            When = string.Empty;
            Feature = string.Empty;
            Args = new Dictionary<string, string>(StringComparer.Ordinal);
            IdempotencyKey = string.Empty;
        }

        public string Arg(string key, string def)
        {
            string v;
            return Args.TryGetValue(key, out v) ? v : def;
        }
    }

    /// <summary>
    /// 安装计划（编译期确定，运行时不可被 UI 修改）。
    /// PlanHash = 动作序列（含参数、条件、逆动作）的确定性 SHA-256 => 同一变量序列必得同一 hash（NFR-16）。
    /// </summary>
    public sealed class InstallPlan
    {
        public string PlanHash { get; private set; }
        public List<PlanAction> Actions { get; private set; }
        public long RequiredBytes { get; set; }
        public bool NeedsElevation { get; private set; }
        public List<string> Warnings { get; private set; }
        /// <summary>已编译的生命周期钩子（按时机分组执行，纳入 PlanHash）。</summary>
        public List<PlanHook> Hooks { get; private set; }

        public InstallPlan()
        {
            Actions = new List<PlanAction>();
            Warnings = new List<string>();
            Hooks = new List<PlanHook>();
            PlanHash = string.Empty;
        }

        /// <summary>计算并固化 PlanHash（编译完成后调用一次）。</summary>
        public string RecomputeHash()
        {
            StringBuilder sb = new StringBuilder();
            foreach (PlanAction a in Actions) AppendAction(sb, a);
            foreach (PlanHook h in Hooks)
                sb.Append("HOOK|").Append(h.Point).Append('|').Append(h.Id).Append('|')
                  .Append(h.Command).Append('|').Append(h.ActionFilter).Append('|')
                  .Append(h.ContinueOnError ? '1' : '0').Append('\n');
            PlanHash = Sha256Hex(sb.ToString());
            return PlanHash;
        }

        private static void AppendAction(StringBuilder sb, PlanAction a)
        {
            sb.Append(a.Action).Append('|');
            sb.Append(a.When).Append('|');
            sb.Append(a.RequiresElevation ? '1' : '0').Append('|');
            List<string> keys = new List<string>(a.Args.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string k in keys) sb.Append(k).Append('=').Append(a.Args[k]).Append(';');
            sb.Append('|');
            if (a.Rollback != null) AppendAction(sb, a.Rollback);
            sb.Append('\n');
        }

        public bool NeedsElevationFlag()
        {
            foreach (PlanAction a in Actions) if (a.RequiresElevation) return true;
            return false;
        }

        public void Seal()
        {
            NeedsElevation = NeedsElevationFlag();
            RecomputeHash();
        }

        internal static string Sha256Hex(string text)
        {
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                byte[] hash = sha.ComputeHash(bytes);
                StringBuilder sb = new StringBuilder();
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
