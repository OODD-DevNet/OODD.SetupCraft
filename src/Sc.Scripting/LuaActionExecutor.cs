using System;
using System.Diagnostics;
using SetupCraft.Core.Events;

namespace SetupCraft.Scripting
{
    /// <summary>
    /// U2：把 Lua 作为统一事件动作执行器（IEventActionExecutor.Kind="lua"）。
    /// 与 SetupRuntime.CallLuaHook 的区别：这里 Execute 的是动作自带的完整脚本内容，
    /// 宿主 API 直接绑定到 EventContext 的变量字典/日志，因此脚本 SetVar/Log 立即生效——
    /// 不再依赖"写 pending 变量 → 安装计划 Consume"这条只在安装期存在的链路，
    /// 从根本上解决卸载期/UI 事件期 Capability 无消费者的问题。
    /// U5：API 统一由 LuaApiRegistry 装配（与 SetupRuntime/UninstallLua 同源）。
    /// </summary>
    public sealed class LuaActionExecutor : IEventActionExecutor
    {
        public string Kind { get { return EventActionKinds.Lua; } }

        /// <summary>可选：宿主注入的 UI/点位/状态能力（扩展 API 目标）。</summary>
        public LuaApiBindings Bindings { get; set; }

        /// <summary>
        /// U7：宿主能力配置器。每次执行都基于当前 EventContext 构造 bindings 后立即调用，
        /// 保证注入的 UI/点位 handlers 不会被"Context 不匹配→重建 bindings"静默丢弃。
        /// </summary>
        public Action<LuaApiBindings> BindingConfigurator { get; set; }

        public EventActionResult Execute(EventAction action, EventContext ctx)
        {
            EventActionResult result = new EventActionResult();
            result.ActionId = action == null ? string.Empty : (action.Id ?? string.Empty);
            Stopwatch sw = Stopwatch.StartNew();
            if (action == null)
            {
                result.Success = false;
                result.Message = "动作为空";
                return result;
            }
            try
            {
                EventContext c = ctx ?? new EventContext();
                System.Text.StringBuilder logs = new System.Text.StringBuilder();
                LuaApiBindings b = (Bindings != null && object.ReferenceEquals(Bindings.Context, c))
                    ? Bindings : new LuaApiBindings(c);
                if (BindingConfigurator != null) BindingConfigurator(b);
                b.LogSink = delegate(string m) { logs.Append(m).Append(Environment.NewLine); };
                LuaHostApi api = LuaApiRegistry.CreateApi(b);

                LuaEngine engine = new LuaEngine(api);
                LuaRunResult r = engine.Execute(action.Content, action.TimeoutMs, 0);
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                result.Success = r.Success;
                result.Message = r.Success ? (string.IsNullOrEmpty(r.Error) ? "OK" : r.Error) : r.Error;
                result.Log = logs.ToString();
                if (r.LimitHit) result.Message = "（护栏中断）" + result.Message;
            }
            catch (Exception ex)
            {
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                result.Success = false;
                result.Message = "Lua 动作异常：" + ex.Message;
            }
            return result;
        }
    }
}
