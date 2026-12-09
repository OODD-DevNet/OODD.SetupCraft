using System;
using System.Collections.Generic;
using SetupCraft.Core.Events;

namespace SetupCraft.Scripting
{
    /// <summary>
    /// U4：ILuaApiBindings 默认实现——把 API 接到 EventContext（变量/参数/日志），
    /// UI/点位/状态等宿主专属能力通过可注入委托提供（null 时安全降级：UI 空操作、读空串）。
    /// SetupRuntime / UninstallLua / LuaActionExecutor 共用此类装配，语义一致。
    /// </summary>
    public sealed class LuaApiBindings : ILuaApiBindings
    {
        private readonly EventContext _ctx;
        public Action<string> LogSink { get; set; }
        /// <summary>SetVar 额外写回宿主（如卸载器 InstallContext），与 EventContext 双写。</summary>
        public Action<string, string> SetVarHook { get; set; }
        public Func<string, string, string> UiGetPropHandler { get; set; }
        public Action<string, string, string> UiSetPropHook { get; set; }
        public Action<string, bool> UiVisibleHook { get; set; }
        public Action<string, bool> UiEnabledHook { get; set; }
        public Action<string, string> EventRegisterHook { get; set; }
        public Func<string, string> TagReader { get; set; }
        public Action<string, string> TagWriter { get; set; }
        public Func<string, string> StateReader { get; set; }
        public Func<string, string, bool> CapabilityHandler { get; set; }
        public Action<string> NavigateHandler { get; set; }
        public Func<string, string> UiTextHandler { get; set; }
        public Func<string, string> SystemInfoHandler { get; set; }
        public Func<string, bool> FileExistsHandler { get; set; }
        public Func<string, string, bool> RegExistsHandler { get; set; }

        public LuaApiBindings(EventContext ctx) { _ctx = ctx ?? new EventContext(); }
        public EventContext Context { get { return _ctx; } }

        public void Log(string message) { if (LogSink != null) LogSink(message); }
        public string GetVar(string name) { return _ctx.Var(name, string.Empty); }
        public string GetArg(string name) { return _ctx.Arg(name, string.Empty); }
        public void SetVar(string name, string value)
        {
            _ctx.Variables[name] = value ?? string.Empty;
            if (SetVarHook != null) SetVarHook(name, value);
        }
        public bool Capability(string kind, string pars)
        {
            if (CapabilityHandler != null) return CapabilityHandler(kind, pars);
            _ctx.Variables[SetupCraft.Core.Install.CapabilityCatalog.PendingVarPrefix + kind] =
                string.IsNullOrEmpty(pars) ? "{}" : pars;
            return SetupCraft.Core.Install.CapabilityCatalog.Find(kind) != null;
        }
        public void Navigate(string pageId)
        {
            if (NavigateHandler != null) NavigateHandler(pageId);
            else _ctx.Args["__navigateRequest"] = pageId ?? string.Empty;
        }
        public string UiText(string key) { return UiTextHandler != null ? UiTextHandler(key) : key; }
        public string GetSystemInfo(string key)
        {
            if (SystemInfoHandler != null) return SystemInfoHandler(key) ?? string.Empty;
            SetupCraft.Core.Install.SystemFacts f = SetupCraft.Core.Install.SystemFacts.Detect();
            string v = f.Get(key);
            return v ?? (string.Equals(key, "osVersion", StringComparison.OrdinalIgnoreCase) ? f.OSVersionString : string.Empty);
        }
        public bool FileExists(string path)
        {
            if (FileExistsHandler != null) return FileExistsHandler(path);
            try { return !string.IsNullOrWhiteSpace(path) && (System.IO.File.Exists(path) || System.IO.Directory.Exists(path)); }
            catch (Exception) { return false; }
        }
        public bool RegExists(string keyPath, string valueName)
        {
            if (RegExistsHandler != null) return RegExistsHandler(keyPath, valueName);
            try
            {
                string p = (keyPath ?? string.Empty).Trim();
                Microsoft.Win32.RegistryKey root = null;
                string sub = string.Empty;
                if (p.StartsWith("HKLM\\", StringComparison.OrdinalIgnoreCase) ||
                    p.StartsWith("HKEY_LOCAL_MACHINE\\", StringComparison.OrdinalIgnoreCase))
                { root = Microsoft.Win32.Registry.LocalMachine; sub = p.Substring(p.IndexOf('\\') + 1); }
                else if (p.StartsWith("HKCU\\", StringComparison.OrdinalIgnoreCase) ||
                         p.StartsWith("HKEY_CURRENT_USER\\", StringComparison.OrdinalIgnoreCase))
                { root = Microsoft.Win32.Registry.CurrentUser; sub = p.Substring(p.IndexOf('\\') + 1); }
                if (root == null) return false;
                using (Microsoft.Win32.RegistryKey k = root.OpenSubKey(sub))
                {
                    if (k == null) return false;
                    return string.IsNullOrWhiteSpace(valueName) || k.GetValue(valueName) != null;
                }
            }
            catch (Exception) { return false; }
        }
        public string UiGetProp(string componentId, string prop)
        {
            return UiGetPropHandler == null ? string.Empty : (UiGetPropHandler(componentId, prop) ?? string.Empty);
        }
        public void UiSetProp(string componentId, string prop, string value) { if (UiSetPropHook != null) UiSetPropHook(componentId, prop, value); }
        public void UiSetVisible(string componentId, bool visible) { if (UiVisibleHook != null) UiVisibleHook(componentId, visible); }
        public void UiSetEnabled(string componentId, bool enabled) { if (UiEnabledHook != null) UiEnabledHook(componentId, enabled); }
        public void OnEvent(string eventName, string handlerName) { if (EventRegisterHook != null) EventRegisterHook(eventName, handlerName); }
        public string ReadTag(string tagName) { return TagReader == null ? string.Empty : (TagReader(tagName) ?? string.Empty); }
        public void WriteTag(string tagName, string value) { if (TagWriter != null) TagWriter(tagName, value); }
        public string GetState(string key)
        {
            // U10：注入优先、默认兜底——此前注入 StateReader 会遮蔽 event/scope/phase/pageId 的默认查询。
            if (StateReader != null)
            {
                string injected = StateReader(key);
                if (injected != null) return injected;
            }
            if (string.Equals(key, "event", StringComparison.OrdinalIgnoreCase)) return _ctx.Event ?? string.Empty;
            if (string.Equals(key, "scope", StringComparison.OrdinalIgnoreCase)) return _ctx.Scope ?? string.Empty;
            if (string.Equals(key, "phase", StringComparison.OrdinalIgnoreCase)) return _ctx.Phase ?? string.Empty;
            if (string.Equals(key, "pageId", StringComparison.OrdinalIgnoreCase)) return _ctx.PageId ?? string.Empty;
            return string.Empty;
        }
    }
}
