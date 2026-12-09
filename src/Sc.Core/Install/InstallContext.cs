using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// 安装上下文 —— UI 与引擎的唯一接口（ADR-005）。
    /// 页面只能往这里写变量（无副作用）；PlanCompiler 只读这里，不受页面结构影响。
    /// 同一变量序列必得同一 PlanHash（NFR-16），因此变量求值必须是确定性的。
    /// net40、零 UI 依赖、同步。
    /// </summary>
    public sealed class InstallContext
    {
        private readonly Dictionary<string, string> _values;

        public SystemFacts Sys { get; private set; }

        public InstallContext()
        {
            _values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Sys = SystemFacts.Detect();
        }

        private InstallContext(Dictionary<string, string> values, SystemFacts sys)
        {
            _values = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
            Sys = sys;
        }

        public void Set(string name, string value)
        {
            if (name == null) throw new ArgumentNullException("name");
            _values[name] = value ?? string.Empty;
        }

        public string Get(string name, string def)
        {
            string v;
            if (name != null && _values.TryGetValue(name, out v)) return v;
            return def;
        }

        public bool Contains(string name)
        {
            return name != null && _values.ContainsKey(name);
        }

        /// <summary>已排序的变量快照（确定性）。PlanHash 只取这些，不取系统探测值的漂移字段。</summary>
        public KeyValuePair<string, string>[] SnapshotValues()
        {
            List<string> keys = new List<string>(_values.Keys);
            keys.Sort(StringComparer.Ordinal);
            KeyValuePair<string, string>[] arr = new KeyValuePair<string, string>[keys.Count];
            for (int i = 0; i < keys.Count; i++) arr[i] = new KeyValuePair<string, string>(keys[i], _values[keys[i]]);
            return arr;
        }

        public InstallContext Snapshot()
        {
            return new InstallContext(_values, Sys);
        }

        public void Restore(InstallContext snapshot)
        {
            if (snapshot == null) return;
            _values.Clear();
            foreach (KeyValuePair<string, string> kv in snapshot.SnapshotValues()) _values[kv.Key] = kv.Value;
        }

        /// <summary>
        /// 展开 {Var} 占位符：优先变量，其次系统事实（installDir 等）。
        /// 未解析的占位符原样保留并记录 warning（由调用方决定），这里不抛。
        /// </summary>
        public string Expand(string template, out bool allResolved)
        {
            allResolved = true;
            if (string.IsNullOrEmpty(template)) return template ?? string.Empty;
            string s = template;
            int guard = 0;
            while (guard++ < 64)
            {
                int open = s.IndexOf('{');
                if (open < 0) break;
                int close = s.IndexOf('}', open + 1);
                if (close < 0) break;
                string key = s.Substring(open + 1, close - open - 1);
                string val = Get(key, null) ?? Sys.Get(key);
                if (val == null)
                {
                    allResolved = false;
                    return s; // 保留剩余占位符
                }
                s = s.Substring(0, open) + val + s.Substring(close + 1);
            }
            return s;
        }

        public string Expand(string template)
        {
            bool ignored;
            return Expand(template, out ignored);
        }
    }

    /// <summary>
    /// 系统探测事实（只读）。用于条件求值与路径展开。
    /// 值确定化：只放派生自环境且相对稳定的字段，不放时间戳等漂移值。
    /// </summary>
    public sealed class SystemFacts
    {
        private readonly Dictionary<string, string> _facts;

        public bool IsWindows { get { return Environment.OSVersion.Platform == PlatformID.Win32NT; } }
        public bool Is64BitProcess { get { return IntPtr.Size == 8; } }
        public string OSVersionString { get { return Environment.OSVersion.VersionString; } }

        public SystemFacts()
        {
            _facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        public static SystemFacts Detect()
        {
            SystemFacts f = new SystemFacts();
            f._facts["os"] = f.IsWindows ? "windows" : "other";
            f._facts["arch"] = f.Is64BitProcess ? "x64" : "x86";
            f._facts["userProfile"] = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) ?? string.Empty;
            f._facts["programFiles"] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) ?? string.Empty;
            f._facts["newLine"] = Environment.NewLine;
            // Issue #32：架构条件变量（供 when/when 表达式 osArch/is64Bit/processArch 使用）。
            f._facts["osArch"] = f._facts["arch"];
            f._facts["is64Bit"] = f.Is64BitProcess ? "true" : "false";
            f._facts["processArch"] = f._facts["arch"];
            // Issue #44：架构感知路径变量。ProgramFilesX86 在 32 位系统回退到 ProgramFiles。
            string pfX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (string.IsNullOrEmpty(pfX86)) pfX86 = f._facts["programFiles"];
            f._facts["programFilesX86"] = pfX86;
            f._facts["ProgramFilesX86"] = pfX86;
            f._facts["SystemNative"] = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86) == null
                ? (Environment.GetFolderPath(Environment.SpecialFolder.System) ?? string.Empty)
                : (f.Is64BitProcess ? Environment.GetFolderPath(Environment.SpecialFolder.System)
                                    : Environment.GetFolderPath(Environment.SpecialFolder.SystemX86)) ?? string.Empty;
            return f;
        }

        public string Get(string name)
        {
            string v;
            if (name != null && _facts.TryGetValue(name, out v)) return v;
            return null;
        }
    }
}
