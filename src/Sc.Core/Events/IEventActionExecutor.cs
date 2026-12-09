namespace SetupCraft.Core.Events
{
    /// <summary>
    /// 统一事件动作执行器契约（Core 定义、各层实现、可注入替身）。
    /// Kind 由实现自报；派发器按 EventAction.Kind 查表分派。
    /// 变量写入通过 ctx.Variables 回传（派发器负责同步回宿主变量字典）。
    /// </summary>
    public interface IEventActionExecutor
    {
        string Kind { get; }
        EventActionResult Execute(EventAction action, EventContext ctx);
    }
}
