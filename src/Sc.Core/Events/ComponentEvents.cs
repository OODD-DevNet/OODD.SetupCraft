using System;
using System.Collections.Generic;

namespace SetupCraft.Core.Events
{
    /// <summary>
    /// UI 组件生命周期事件（参考 WinForms 事件模型）。
    /// 顺序约定（同一组件）：Created → Loaded → Shown → (Interacted*) → Hidden → Destroyed。
    /// Interacted 可多次（点击/变更）；Shown/Hidden 随可见性翻转可成对多次（切页会重复触发）；
    /// Created/Loaded/Destroyed 每个组件实例至多一次。
    /// 页面级生命周期与组件级共用本枚举，通过 EventContext.Scope 区分。
    /// </summary>
    public static class ComponentLifecycle
    {
        public const string Created = "created";
        public const string Loaded = "loaded";
        public const string Shown = "shown";
        public const string Interacted = "interacted";
        public const string Hidden = "hidden";
        public const string Destroyed = "destroyed";

        /// <summary>页面级：进入页面 / 离开页面（与组件级并存，Scope=page）。</summary>
        public const string PageEntered = "pageEntered";
        public const string PageLeft = "pageLeft";

        public static readonly string[] All = new string[]
        {
            Created, Loaded, Shown, Interacted, Hidden, Destroyed, PageEntered, PageLeft
        };

        /// <summary>组件规范顺序（用于解释器保证触发顺序、文档生成、测试）。</summary>
        public static readonly string[] ComponentOrder = new string[]
        {
            Created, Loaded, Shown, Interacted, Hidden, Destroyed
        };

        public static bool IsValid(string evt)
        {
            if (string.IsNullOrEmpty(evt)) return false;
            foreach (string e in All) if (string.Equals(e, evt, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>U18：事件名的人话解释（Studio 下拉/列表展示单一真源，避免各面板各写一份）。</summary>
        public static string Describe(string evt)
        {
            if (string.Equals(evt, Created, StringComparison.OrdinalIgnoreCase))
                return "组件创建时（构建向导页面时触发，每个控件一次）";
            if (string.Equals(evt, Loaded, StringComparison.OrdinalIgnoreCase))
                return "组件加载完成（页面显示前触发，每个控件一次）";
            if (string.Equals(evt, Shown, StringComparison.OrdinalIgnoreCase))
                return "组件变为可见（切回该页面会再次触发）";
            if (string.Equals(evt, Interacted, StringComparison.OrdinalIgnoreCase))
                return "用户交互：点击 / 输入 / 选择等（可多次触发）";
            if (string.Equals(evt, Hidden, StringComparison.OrdinalIgnoreCase))
                return "组件变为不可见（切走页面或隐藏控件时触发）";
            if (string.Equals(evt, Destroyed, StringComparison.OrdinalIgnoreCase))
                return "组件销毁时（页面关闭 / 向导结束，每个控件一次）";
            if (string.Equals(evt, PageEntered, StringComparison.OrdinalIgnoreCase))
                return "进入该页面（导航到此页时触发）";
            if (string.Equals(evt, PageLeft, StringComparison.OrdinalIgnoreCase))
                return "离开该页面（导航到其它页时触发）";
            return "自定义事件（请确认运行时有对应的派发点）";
        }
    }

    /// <summary>
    /// 事件上下文：事件触发时宿主传给动作执行器的统一参数载体（零 UI 类型依赖，放 Core）。
    /// 变量快照在派发前由宿主采集，动作内 SetVar 的写入通过宿主回调回写（见 EventActionDispatcher）。
    /// </summary>
    public sealed class EventContext
    {
        public string Event { get; set; }
        /// <summary>component=组件级；page=页面级；install/uninstall=生命周期钩子级。</summary>
        public string Scope { get; set; }
        public string ComponentId { get; set; }
        public string ComponentType { get; set; }
        public string PageId { get; set; }
        /// <summary>安装/卸载阶段标识（对应 HookPoints，可空）。</summary>
        public string Phase { get; set; }
        /// <summary>事件触发时间戳（UTC，ISO-8601）。</summary>
        public string TimestampUtc { get; set; }
        /// <summary>只读变量快照（大小写不敏感）。</summary>
        public Dictionary<string, string> Variables { get; set; }
        /// <summary>附加参数（如 interacted 的控件文本、page 的页码）。</summary>
        public Dictionary<string, string> Args { get; set; }

        public EventContext()
        {
            Event = string.Empty;
            Scope = "component";
            ComponentId = string.Empty;
            ComponentType = string.Empty;
            PageId = string.Empty;
            Phase = string.Empty;
            TimestampUtc = DateTime.UtcNow.ToString("o");
            Variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        public string Arg(string key, string def)
        {
            string v;
            return key != null && Args.TryGetValue(key, out v) ? v : def;
        }

        public string Var(string key, string def)
        {
            string v;
            return key != null && Variables.TryGetValue(key, out v) ? v : def;
        }
    }

    /// <summary>动作类型（统一执行器按 kind 分派到对应 IEventActionExecutor）。</summary>
    public static class EventActionKinds
    {
        public const string Lua = "lua";
        public const string Cmd = "cmd";
        public const string PowerShell = "powershell";

        public static readonly string[] All = new string[] { Lua, Cmd, PowerShell };

        public static bool IsValid(string kind)
        {
            if (string.IsNullOrEmpty(kind)) return false;
            foreach (string k in All) if (string.Equals(k, kind, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    /// <summary>
    /// 挂载在事件节点上的单个可执行动作。
    /// 命令式字段（Command/Script）同时承载 Lua 源码 / cmd 命令行 / PowerShell 脚本路径或内联。
    /// </summary>
    public sealed class EventAction
    {
        public string Id { get; set; }
        public string Kind { get; set; }
        /// <summary>Lua 源码 / cmd 命令行 / PowerShell 脚本（或 -File 路径，由执行器解析）。</summary>
        public string Content { get; set; }
        /// <summary>
        /// 引用的工程脚本名（ScriptEntry.Name）。Studio 里事件可「引用脚本」而非内联源码：
        /// 工程 JSON 保留本字段，出包时由 StudioBuildService 按名字查脚本 Source 展开到 Content，
        /// 运行时执行器只读 Content 无需改动；脚本改一次所有引用它的事件自动同步。空=内联 Content。
        /// </summary>
        public string ScriptRef { get; set; }
        /// <summary>超时毫秒，0=执行器默认。</summary>
        public int TimeoutMs { get; set; }
        /// <summary>失败是否继续后续动作；false=中止本事件剩余动作（But 不回滚已成功动作之外的系统）。</summary>
        public bool ContinueOnError { get; set; }
        /// <summary>失败时是否整体回滚本事件已成功的动作（逆序执行各自 Rollback）。</summary>
        public bool RollbackOnFailure { get; set; }
        /// <summary>本动作的回滚命令（同 Kind 解释，逆序执行）。</summary>
        public string Rollback { get; set; }
        /// <summary>条件表达式（PlanCondition 语法，空=总是执行）。</summary>
        public string When { get; set; }

        public EventAction()
        {
            Id = string.Empty;
            Kind = EventActionKinds.Cmd;
            Content = string.Empty;
            ScriptRef = string.Empty;
            TimeoutMs = 0;
            ContinueOnError = true;
            RollbackOnFailure = false;
            Rollback = string.Empty;
            When = string.Empty;
        }
    }

    /// <summary>单个动作执行结果（U3：结构化，含耗时与回滚状态）。</summary>
    public sealed class EventActionResult
    {
        public string ActionId { get; set; }
        public bool Success { get; set; }
        public string Message { get; set; }
        public long ElapsedMs { get; set; }
        public bool RolledBack { get; set; }
        public string Log { get; set; }

        public EventActionResult()
        {
            ActionId = string.Empty;
            Message = string.Empty;
            Log = string.Empty;
        }
    }

    /// <summary>一次事件派发的汇总结果。</summary>
    public sealed class EventDispatchResult
    {
        public string Event { get; set; }
        public bool Success { get; set; }
        public List<EventActionResult> Results { get; set; }
        public List<string> Log { get; set; }

        public EventDispatchResult()
        {
            Event = string.Empty;
            Results = new List<EventActionResult>();
            Log = new List<string>();
        }
    }

    /// <summary>
    /// 事件节点：事件名 + 挂载的动作序列（按列表顺序执行）。
    /// </summary>
    public sealed class EventBinding
    {
        public string Event { get; set; }
        public List<EventAction> Actions { get; set; }

        public EventBinding()
        {
            Event = string.Empty;
            Actions = new List<EventAction>();
        }
    }
}
