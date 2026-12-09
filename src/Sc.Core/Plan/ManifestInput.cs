using System;
using System.Collections.Generic;

namespace SetupCraft.Core.Plan
{
    /// <summary>
    /// 编译输入（MANIFEST 的纯数据投影，Core 层类型）。
    /// Studio 的 StudioProject / Launcher 的 setupcraft.json 都映射成这个结构再交给 PlanCompiler。
    /// 关键：这里只有变量与安装动作，绝无任何页面/视觉字段（显示≠安装的物理边界）。
    /// </summary>
    public sealed class ManifestInput
    {
        public Dictionary<string, string> Variables { get; set; }
        public List<ActionInput> Actions { get; set; }
        /// <summary>
        /// 用户选中的组件 Id 集合（来自页面 SelectedComponents）。
        /// 带 Feature 标记的动作仅在 Feature ∈ 本集合时进 Plan；空集合=不按组件裁剪（向后兼容）。
        /// </summary>
        public List<string> SelectedComponents { get; set; }
        /// <summary>是否按 SelectedComponents 裁剪带 Feature 的动作。false=兼容旧行为（全部编译）。</summary>
        public bool ApplyFeatureFilter { get; set; }
        /// <summary>生命周期钩子声明（安装前/后、每步前后、失败、回滚等时机）。</summary>
        public List<HookDef> Hooks { get; set; }

        public ManifestInput()
        {
            Variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Actions = new List<ActionInput>();
            SelectedComponents = new List<string>();
            ApplyFeatureFilter = false;
            Hooks = new List<HookDef>();
        }
    }

    /// <summary>一个安装动作声明（编译前的形态，参数可含 {Var} 占位符）。</summary>
    public sealed class ActionInput
    {
        public string Id { get; set; }
        public string Kind { get; set; }
        public string When { get; set; }
        public bool RequiresElevation { get; set; }
        /// <summary>所属组件 Id；空=不属于任何组件（总是安装）。</summary>
        public string Feature { get; set; }
        /// <summary>Issue #2：执行阶段 prepare/install/finalize（默认 install）。</summary>
        public string Phase { get; set; }
        public Dictionary<string, string> Params { get; set; }

        public ActionInput()
        {
            Id = string.Empty;
            Kind = string.Empty;
            When = string.Empty;
            RequiresElevation = false;
            Feature = string.Empty;
            Phase = "install";
            Params = new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }
}
