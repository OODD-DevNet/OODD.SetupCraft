using System;
using System.Collections.Generic;
using SetupCraft.Core.Events;

namespace SetupCraft.Scripting
{
    /// <summary>
    /// U4/U5：Lua API 单一真源注册表。
    /// 每个条目声明：名称 / 分类 / 参数签名 / 说明 / 副作用级别 / 实现委托。
    /// 宿主（SetupRuntime / UninstallLua / LuaActionExecutor）统一由 CreateApi(context) 装配，
    /// 取代此前两处手写、语义不一致的 LuaHostApi 注入；新增 API 只在此注册一处。
    /// Exporter（sc lua.api）从此表生成文档，保证代码与文档零漂移。
    /// </summary>
    public sealed class LuaApiDescriptor
    {
        public string Name { get; set; }
        public string Category { get; set; }
        public string Signature { get; set; }
        public string Description { get; set; }
        /// <summary>none/read/write/ui/system —— 副作用级别，文档与权限审计用。</summary>
        public string SideEffect { get; set; }
        public string Example { get; set; }

        public LuaApiDescriptor() { Name = ""; Category = ""; Signature = ""; Description = ""; SideEffect = "none"; Example = ""; }
    }

    /// <summary>API 运行时绑定上下文（宿主实现，注册表把委托接到它上面）。</summary>
    public interface ILuaApiBindings
    {
        void Log(string message);
        string GetVar(string name);
        /// <summary>读取事件附加参数（componentId/interactionType/text/value/checked 等）。</summary>
        string GetArg(string name);
        void SetVar(string name, string value);
        bool Capability(string kind, string parameters);
        void Navigate(string pageId);
        string UiText(string key);
        string GetSystemInfo(string key);
        bool FileExists(string path);
        bool RegExists(string keyPath, string valueName);
        // U4 扩展：UI 操作 / 事件注册 / 数据交互 / 状态查询
        string UiGetProp(string componentId, string prop);
        void UiSetProp(string componentId, string prop, string value);
        void UiSetVisible(string componentId, bool visible);
        void UiSetEnabled(string componentId, bool enabled);
        void OnEvent(string eventName, string handlerName);
        string ReadTag(string tagName);
        void WriteTag(string tagName, string value);
        string GetState(string key);
    }

    public static class LuaApiRegistry
    {
        private static readonly List<LuaApiDescriptor> _descriptors = new List<LuaApiDescriptor>();
        private static readonly Dictionary<string, LuaApiDescriptor> _byName =
            new Dictionary<string, LuaApiDescriptor>(StringComparer.OrdinalIgnoreCase);

        static LuaApiRegistry()
        {
            Add("Log", "基础", "Log(message)", "写日志（进入安装/卸载日志与事件日志）", "none", "Log('开始安装')");
            Add("GetVar", "数据交互", "GetVar(name) -> string", "读取工程变量（不存在返回空串）", "read", "local v = GetVar('InstallPath')");
            Add("GetArg", "数据交互", "GetArg(name) -> string", "读取当前事件附加参数（componentId/interactionType/text/value/checked 等）", "read", "if GetArg('interactionType') == 'click' then ... end");
            Add("SetVar", "数据交互", "SetVar(name, value)", "写工程变量（供 when 条件/后续步骤消费）", "write", "SetVar('Ready','true')");
            Add("Capability", "数据交互", "Capability(kind, jsonParams) -> bool", "请求一个受控能力动作（白名单 17 项）", "write", "Capability('ensureDir','{\"path\":\"C:\\\\tmp\"}')");
            Add("Navigate", "UI 操作", "Navigate(pageId)", "请求页面导航（意图记录，宿主决定是否跳转）", "ui", "Navigate('confirm')");
            Add("UiText", "UI 操作", "UiText(key) -> string", "本地化文本查询", "read", "UiText('install.success')");
            Add("GetSystemInfo", "状态查询", "GetSystemInfo(key) -> string", "只读系统信息（OS/架构/用户名等）", "read", "GetSystemInfo('os')");
            Add("FileExists", "状态查询", "FileExists(path) -> bool", "只读文件/目录存在性探测（不暴露内容）", "read", "if FileExists(p) then ... end");
            Add("RegExists", "状态查询", "RegExists(keyPath, valueName) -> bool", "只读注册表存在性探测（HKLM/HKCU）", "read", "if RegExists('HKLM\\\\Software\\\\X','') then ... end");
            Add("UiGetProp", "UI 操作", "UiGetProp(componentId, prop) -> string", "读取控件属性（文本/启用/可见等）", "read", "UiGetProp('nameBox','Text')");
            Add("UiSetProp", "UI 操作", "UiSetProp(componentId, prop, value)", "设置控件属性（宿主白名单属性集）", "ui", "UiSetProp('statusText','Text','完成')");
            Add("UiSetVisible", "UI 操作", "UiSetVisible(componentId, visible)", "设置控件可见性", "ui", "UiSetVisible('advanced',false)");
            Add("UiSetEnabled", "UI 操作", "UiSetEnabled(componentId, enabled)", "设置控件启用状态", "ui", "UiSetEnabled('nextBtn',true)");
            Add("OnEvent", "事件注册", "OnEvent(eventName, handlerName)", "脚本内动态订阅组件/页面事件（函数名字符串）", "ui", "OnEvent('interacted','on_name_changed')");
            Add("ReadTag", "数据交互", "ReadTag(tagName) -> string", "读取点位/设备数据（安装包无 PLC 点位，等价于读工程变量）", "read", "local v = ReadTag('PLC.T1')");
            Add("WriteTag", "数据交互", "WriteTag(tagName, value)", "写入点位/设备数据（安装包无 PLC 点位，等价于写工程变量）", "write", "WriteTag('PLC.T1','100')");
            Add("GetState", "状态查询", "GetState(key) -> string", "查询宿主状态（阶段/进度/组件状态）", "read", "GetState('phase')");
        }

        private static void Add(string name, string cat, string sig, string desc, string side, string example)
        {
            LuaApiDescriptor d = new LuaApiDescriptor();
            d.Name = name; d.Category = cat; d.Signature = sig;
            d.Description = desc; d.SideEffect = side; d.Example = example;
            _descriptors.Add(d);
            _byName[name] = d;
        }

        public static IList<LuaApiDescriptor> All() { return _descriptors.AsReadOnly(); }
        public static LuaApiDescriptor Find(string name)
        {
            LuaApiDescriptor d;
            return name != null && _byName.TryGetValue(name, out d) ? d : null;
        }
        public static int Count { get { return _descriptors.Count; } }

        /// <summary>按注册表把 API 委托绑到宿主 bindings，生成 LuaHostApi（唯一装配入口）。</summary>
        public static LuaHostApi CreateApi(ILuaApiBindings b)
        {
            LuaHostApi api = new LuaHostApi();
            if (b == null) return api;
            api.Log = delegate(string m) { Safe(() => b.Log(m)); };
            api.GetVar = delegate(string n) { return SafeGet(() => b.GetVar(n), ""); };
            api.SetVar = delegate(string n, string v) { Safe(() => b.SetVar(n, v)); };
            api.Capability = delegate(string k, string p) { return SafeGet(() => b.Capability(k, p), false); };
            api.Navigate = delegate(string p) { Safe(() => b.Navigate(p)); };
            api.UiText = delegate(string k) { return SafeGet(() => b.UiText(k), k); };
            api.GetSystemInfo = delegate(string k) { return SafeGet(() => b.GetSystemInfo(k), ""); };
            api.FileExists = delegate(string p) { return SafeGet(() => b.FileExists(p), false); };
            api.RegExists = delegate(string k, string v) { return SafeGet(() => b.RegExists(k, v), false); };
            // 扩展 API 通过 LuaHostApi.Extensions 暴露（见 LuaEngine），宿主按需消费。
            api.Extensions = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            api.Extensions["UiGetProp"] = (Func<string, string, string>)((id, p) => SafeGet(() => b.UiGetProp(id, p), ""));
            api.Extensions["UiSetProp"] = (Action<string, string, string>)((id, p, v) => Safe(() => b.UiSetProp(id, p, v)));
            api.Extensions["UiSetVisible"] = (Action<string, bool>)((id, v) => Safe(() => b.UiSetVisible(id, v)));
            api.Extensions["UiSetEnabled"] = (Action<string, bool>)((id, v) => Safe(() => b.UiSetEnabled(id, v)));
            api.Extensions["OnEvent"] = (Action<string, string>)((e, h) => Safe(() => b.OnEvent(e, h)));
            api.Extensions["ReadTag"] = (Func<string, string>)((t) => SafeGet(() => b.ReadTag(t), ""));
            api.Extensions["WriteTag"] = (Action<string, string>)((t, v) => Safe(() => b.WriteTag(t, v)));
            api.Extensions["GetState"] = (Func<string, string>)((k) => SafeGet(() => b.GetState(k), ""));
            api.Extensions["GetArg"] = (Func<string, string>)((n) => SafeGet(() => b.GetArg(n), ""));
            return api;
        }

        private static void Safe(Action a) { try { a(); } catch (Exception) { } }
        private static T SafeGet<T>(Func<T> f, T def) { try { return f(); } catch (Exception) { return def; } }
    }
}
