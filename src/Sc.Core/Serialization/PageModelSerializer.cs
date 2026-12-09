using System;
using System.Collections.Generic;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;

namespace SetupCraft.Core.Serialization
{
    /// <summary>
    /// 页面模型 <-> JSON（PAGES 区段内容）。核心逻辑之一，零 UI 依赖。
    /// Studio 画布与 Launcher 共用同一份序列化 => 确定性（W11 ③）。
    /// 反序列化时按 O44 拒绝白名单外元素类型。
    /// </summary>
    public static class PageModelSerializer
    {
        public static string Serialize(PageModel page)
        {
            if (page == null) throw new ArgumentNullException("page");
            JsonValue root = JsonValue.OfObject();
            root.Set("id", JsonValue.OfString(page.Id));
            root.Set("title", JsonValue.OfString(page.Title));
            root.Set("designWidth", JsonValue.OfNumber(page.DesignWidth));
            root.Set("designHeight", JsonValue.OfNumber(page.DesignHeight));

            JsonValue arr = JsonValue.OfArray();
            foreach (PageElement e in page.Elements)
            {
                JsonValue j = JsonValue.OfObject();
                j.Set("id", JsonValue.OfString(e.Id));
                j.Set("type", JsonValue.OfString(e.Type));
                j.Set("x", JsonValue.OfNumber(e.X));
                j.Set("y", JsonValue.OfNumber(e.Y));
                j.Set("width", JsonValue.OfNumber(e.Width));
                j.Set("height", JsonValue.OfNumber(e.Height));
                j.Set("text", JsonValue.OfString(e.Text));
                j.Set("binding", JsonValue.OfString(e.Binding));
                j.Set("writeVar", JsonValue.OfString(e.WriteVar));
                j.Set("variant", JsonValue.OfString(e.Variant));
                j.Set("toolTip", JsonValue.OfString(e.ToolTip));
                j.Set("enabled", JsonValue.OfBool(e.IsEnabled));
                j.Set("visible", JsonValue.OfBool(e.IsVisible));
                j.Set("cornerRadius", JsonValue.OfString(e.CornerRadius ?? string.Empty));
                j.Set("fontSize", JsonValue.OfString(e.FontSize ?? string.Empty));
                j.Set("fontWeight", JsonValue.OfString(e.FontWeight ?? string.Empty));
                j.Set("background", JsonValue.OfString(e.Background ?? string.Empty));
                j.Set("foreground", JsonValue.OfString(e.Foreground ?? string.Empty));
                j.Set("borderBrush", JsonValue.OfString(e.BorderBrush ?? string.Empty));
                j.Set("borderThickness", JsonValue.OfString(e.BorderThickness ?? string.Empty));
                j.Set("padding", JsonValue.OfString(e.Padding ?? string.Empty));
                if (e.Props != null && e.Props.Count > 0)
                {
                    JsonValue props = JsonValue.OfObject();
                    foreach (KeyValuePair<string, string> kv in e.Props)
                        props.Set(kv.Key, JsonValue.OfString(kv.Value ?? string.Empty));
                    j.Set("props", props);
                }
                JsonValue events = EventsToJson(e.Events);
                if (events != null) j.Set("events", events);
                arr.Add(j);
            }
            root.Set("elements", arr);

            // U9：页面级事件（pageEntered/pageLeft）与组件事件共用同一 JSON 契约。
            JsonValue pageEvents = EventsToJson(page.Events);
            if (pageEvents != null) root.Set("events", pageEvents);

            JsonValue hooks = JsonValue.OfArray();
            foreach (PageHook h in page.Hooks)
            {
                JsonValue j = JsonValue.OfObject();
                j.Set("id", JsonValue.OfString(h.Id));
                j.Set("point", JsonValue.OfString(h.Point));
                j.Set("command", JsonValue.OfString(h.Command));
                j.Set("kind", JsonValue.OfString(h.Kind ?? "cmd"));
                j.Set("scriptRef", JsonValue.OfString(h.ScriptRef ?? string.Empty));
                j.Set("when", JsonValue.OfString(h.When));
                j.Set("continueOnError", JsonValue.OfBool(h.ContinueOnError));
                hooks.Add(j);
            }
            root.Set("hooks", hooks);
            return JsonWriter.ToJson(root);
        }

        public static PageModel Deserialize(string json)
        {
            JsonValue root = JsonParser.Parse(json);
            PageModel page = new PageModel();
            page.Id = root.GetString("id", string.Empty);
            page.Title = root.GetString("title", string.Empty);
            page.DesignWidth = root.GetNumber("designWidth", 640);
            page.DesignHeight = root.GetNumber("designHeight", 440);

            JsonValue arr = root.Get("elements");
            if (arr != null && arr.Kind == JsonValue.JsonKind.Array)
            {
                foreach (JsonValue j in arr.ArrayValue)
                {
                    string type = j.GetString("type", string.Empty);
                    if (!ElementTypes.IsAllowed(type))
                        throw new UnsupportedElementException(type);

                    PageElement e = new PageElement();
                    e.Id = j.GetString("id", string.Empty);
                    e.Type = type;
                    e.X = j.GetNumber("x", 0);
                    e.Y = j.GetNumber("y", 0);
                    e.Width = j.GetNumber("width", 120);
                    e.Height = j.GetNumber("height", 32);
                    e.Text = j.GetString("text", string.Empty);
                    e.Binding = j.GetString("binding", string.Empty);
                    e.WriteVar = j.GetString("writeVar", string.Empty);
                    e.Variant = j.GetString("variant", string.Empty);
                    e.ToolTip = j.GetString("toolTip", string.Empty);
                    e.IsEnabled = j.GetBool("enabled", true);
                    e.IsVisible = j.GetBool("visible", true);
                    e.CornerRadius = j.GetString("cornerRadius", string.Empty);
                    e.FontSize = j.GetString("fontSize", string.Empty);
                    e.FontWeight = j.GetString("fontWeight", string.Empty);
                    e.Background = j.GetString("background", string.Empty);
                    e.Foreground = j.GetString("foreground", string.Empty);
                    e.BorderBrush = j.GetString("borderBrush", string.Empty);
                    e.BorderThickness = j.GetString("borderThickness", string.Empty);
                    e.Padding = j.GetString("padding", string.Empty);
                    JsonValue props = j.Get("props");
                    if (props != null && props.Kind == JsonValue.JsonKind.Object)
                        foreach (KeyValuePair<string, JsonValue> kv in props.ObjectValue)
                            if (kv.Value != null && kv.Value.Kind == JsonValue.JsonKind.String)
                                e.SetProp(kv.Key, kv.Value.StringValue);
                    EventsFromJson(j.Get("events"), e.Events);
                    page.Elements.Add(e);
                }
            }

            EventsFromJson(root.Get("events"), page.Events);

            JsonValue hooks = root.Get("hooks");
            if (hooks != null && hooks.Kind == JsonValue.JsonKind.Array)
            {
                foreach (JsonValue j in hooks.ArrayValue)
                {
                    PageHook h = new PageHook();
                    h.Id = j.GetString("id", string.Empty);
                    h.Point = j.GetString("point", string.Empty);
                    h.Command = j.GetString("command", string.Empty);
                    h.Kind = j.GetString("kind", "cmd");
                    h.ScriptRef = j.GetString("scriptRef", string.Empty);
                    h.When = j.GetString("when", string.Empty);
                    h.ContinueOnError = j.GetBool("continueOnError", false);
                    page.Hooks.Add(h);
                }
            }
            return page;
        }

        // U6：组件事件绑定（生命周期动作）JSON 往返——Core 单一真源，Studio ProjectSerializer 也复用。
        public static JsonValue EventsToJson(List<SetupCraft.Core.Events.EventBinding> bindings)
        {
            if (bindings == null || bindings.Count == 0) return null;
            JsonValue arr = JsonValue.OfArray();
            foreach (SetupCraft.Core.Events.EventBinding b in bindings)
            {
                if (b == null) continue;
                JsonValue bj = JsonValue.OfObject();
                bj.Set("event", JsonValue.OfString(b.Event ?? string.Empty));
                JsonValue acts = JsonValue.OfArray();
                foreach (SetupCraft.Core.Events.EventAction a in b.Actions)
                {
                    if (a == null) continue;
                    JsonValue aj = JsonValue.OfObject();
                    aj.Set("id", JsonValue.OfString(a.Id ?? string.Empty));
                    aj.Set("kind", JsonValue.OfString(a.Kind ?? string.Empty));
                    aj.Set("content", JsonValue.OfString(a.Content ?? string.Empty));
                    aj.Set("scriptRef", JsonValue.OfString(a.ScriptRef ?? string.Empty));
                    aj.Set("timeoutMs", JsonValue.OfNumber(a.TimeoutMs));
                    aj.Set("continueOnError", JsonValue.OfBool(a.ContinueOnError));
                    aj.Set("rollbackOnFailure", JsonValue.OfBool(a.RollbackOnFailure));
                    aj.Set("rollback", JsonValue.OfString(a.Rollback ?? string.Empty));
                    aj.Set("when", JsonValue.OfString(a.When ?? string.Empty));
                    acts.Add(aj);
                }
                bj.Set("actions", acts);
                arr.Add(bj);
            }
            return arr.ArrayValue.Count == 0 ? null : arr;
        }

        public static void EventsFromJson(JsonValue j, List<SetupCraft.Core.Events.EventBinding> target)
        {
            if (j == null || j.Kind != JsonValue.JsonKind.Array || target == null) return;
            foreach (JsonValue bj in j.ArrayValue)
            {
                SetupCraft.Core.Events.EventBinding b = new SetupCraft.Core.Events.EventBinding();
                b.Event = bj.GetString("event", string.Empty);
                JsonValue acts = bj.Get("actions");
                if (acts != null && acts.Kind == JsonValue.JsonKind.Array)
                    foreach (JsonValue aj in acts.ArrayValue)
                    {
                        SetupCraft.Core.Events.EventAction a = new SetupCraft.Core.Events.EventAction();
                        a.Id = aj.GetString("id", string.Empty);
                        a.Kind = aj.GetString("kind", SetupCraft.Core.Events.EventActionKinds.Cmd);
                        a.Content = aj.GetString("content", string.Empty);
                        a.ScriptRef = aj.GetString("scriptRef", string.Empty);
                        a.TimeoutMs = (int)aj.GetNumber("timeoutMs", 0);
                        a.ContinueOnError = aj.GetBool("continueOnError", true);
                        a.RollbackOnFailure = aj.GetBool("rollbackOnFailure", false);
                        a.Rollback = aj.GetString("rollback", string.Empty);
                        a.When = aj.GetString("when", string.Empty);
                        b.Actions.Add(a);
                    }
                target.Add(b);
            }
        }
    }

    /// <summary>O44：白名单外元素类型，构建期与运行期都据此拒绝。</summary>
    public sealed class UnsupportedElementException : Exception
    {
        public string ElementType { get; private set; }
        public UnsupportedElementException(string type)
            : base("Unsupported page element type: " + type)
        {
            ElementType = type;
        }
    }
}
