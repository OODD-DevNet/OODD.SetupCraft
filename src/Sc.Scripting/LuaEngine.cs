using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using MoonSharp.Interpreter;

namespace SetupCraft.Scripting
{
    /// <summary>脚本执行结果：成功/错误/是否超时跑飞，供宿主决定日志与是否降级。</summary>
    public sealed class LuaRunResult
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public bool LimitHit { get; set; }
    }

    /// <summary>
    /// 宿主暴露给 Lua 的白名单 API（用户要求的"强绑定互操作"）：
    /// Lua 只能通过这些委托访问宿主，任何未列出的系统访问都不可用（标准库已裁剪）。
    /// </summary>
    public sealed class LuaHostApi
    {
        public Action<string> Log;
        public Func<string, string> GetVar;
        public Action<string, string> SetVar;
        public Func<string, string, bool> Capability;
        public Action<string> Navigate;
        public Func<string, string> UiText;
        /// <summary>Issue #14：只读系统信息查询（key → value），宿主未提供时回落到 SystemFacts。</summary>
        public Func<string, string> GetSystemInfo;
        /// <summary>
        /// v1.3.4 检测语义：只读存在性探测（文件/目录），仅返回 bool——宿主用 BCL 实现，
        /// 沙箱脚本拿不到文件内容/路径枚举，边界与 GetSystemInfo 一致。宿主未提供时返回 false。
        /// </summary>
        public Func<string, bool> FileExists;
        /// <summary>
        /// v1.3.4 检测语义：注册表存在性探测（keyPath 支持 HKLM\ / HKCU\ 前缀，
        /// valueName 为空=检查键本身，非空=检查该键下的值）。仅返回 bool，宿主未提供时返回 false。
        /// </summary>
        public Func<string, string, bool> RegExists;
        /// <summary>U4：扩展 API 袋（名称→委托），由 LuaApiRegistry 装配、LuaEngine 注入沙箱全局；
        /// 不替代上面的强类型字段（保留既有调用零回归）。</summary>
        public System.Collections.Generic.Dictionary<string, object> Extensions;
    }

    /// <summary>内部执行参数（线程委托用，避免闭包里捕获过多状态）。</summary>
    internal sealed class RunJob
    {
        public string Source;
        public string Hook;
        public string[] Args;
        public LuaHostApi Api;
        public Script ExistingScript; // 非 null 时在其上执行（钩子/已加载脚本），否则新建
        public bool LoadOnly;         // true=仅 DoString 到新 Script 并回传，供 Load 持久化
        public Script ProducedScript; // LoadOnly 回传的 Script
        public Exception Error;
        public int TimeoutMs;         // 本段脚本超时（ms），<=0 用引擎默认
        public int MaxMemoryMb;       // 本段脚本内存上限（MB），<0=不限，0 用引擎默认
        public long StartHeapBytes;   // 启动前托管堆，供内存增量检测
    }

    /// <summary>
    /// 受约束 Lua 引擎：裁剪 io/os/package/debug 标准库（MoonSharp Preset_SoftSandbox）
    /// + 独立线程超时 Abort 护栏（防死循环，MoonSharp 2.0 无内建步数限制）
    /// + 白名单宿主 API 双向互操作。每段脚本独立 Script 实例，一个跑飞不影响其它。
    /// </summary>
    public sealed class LuaEngine
    {
        // 护栏默认值（用户可在每段脚本/构造时覆盖）：超时 2s、托管堆增量 128MB。
        // 保留静态 Timeout 兼容既有调用方（LuaEngineTests 等直接引用）。
        public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);
        public const int DefaultMaxMemoryMbValue = 128;

        private readonly LuaHostApi _api;
        private int _defaultTimeoutMs = (int)Timeout.TotalMilliseconds;
        private int _defaultMaxMemoryMb = DefaultMaxMemoryMbValue;
        // 持久 Script 列表：每段脚本独立实例，其定义的钩子供后续多次调用。
        // 多脚本工程必须逐段保留——旧版单个 _loaded 会被最后一段覆盖，前段钩子静默失效（Issue: 多脚本覆盖）。
        private readonly List<Script> _loaded = new List<Script>();

        public LuaEngine(LuaHostApi api)
        {
            _api = api ?? new LuaHostApi();
        }

        /// <summary>默认脚本超时（ms），<=0 恢复为 2000。每段脚本可用 Load 重载覆盖。</summary>
        public int DefaultTimeoutMs
        {
            get { return _defaultTimeoutMs; }
            set { _defaultTimeoutMs = value > 0 ? value : (int)Timeout.TotalMilliseconds; }
        }

        /// <summary>默认脚本内存上限（MB），<0=不限、0 恢复为 128。每段脚本可用 Load 重载覆盖。</summary>
        public int DefaultMaxMemoryMb
        {
            get { return _defaultMaxMemoryMb; }
            set { _defaultMaxMemoryMb = value == 0 ? DefaultMaxMemoryMbValue : value; }
        }

        // 每段脚本的护栏（按 Script 实例关联），CallHook 时用对应脚本自己的上限。
        private sealed class ScriptLimits { public int TimeoutMs; public int MaxMemoryMb; }
        private readonly Dictionary<Script, ScriptLimits> _limits = new Dictionary<Script, ScriptLimits>();

        /// <summary>建立受约束的 Script：软沙箱库 + 宿主 API 注入 Globals。</summary>
        private static Script CreateSandbox(LuaHostApi api)
        {
            Script s = new Script(CoreModules.Preset_SoftSandbox);
            s.Globals["Log"] = new Action<string>(delegate(string m) { SafeLog(api, m); });
            s.Globals["GetVar"] = new Func<string, string>(delegate(string n) { return Call<string>(api.GetVar, n, string.Empty); });
            s.Globals["SetVar"] = new Action<string, string>(delegate(string n, string v) { CallVoid<string, string>(api.SetVar, n, v); });
            s.Globals["Capability"] = new Func<string, string, bool>(delegate(string k, string p) { return Call<string, string, bool>(api.Capability, false, k, p); });
            s.Globals["Navigate"] = new Action<string>(delegate(string p) { CallVoid<string>(api.Navigate, p); });
            s.Globals["UiText"] = new Func<string, string>(delegate(string k) { return Call<string>(api.UiText, k, k); });
            // Issue #14：只读系统 API GetSystemInfo("os"/"arch"/"is64Bit"/"userProfile"/"programFiles"…)
            s.Globals["GetSystemInfo"] = new Func<string, string>(delegate(string key)
            {
                if (api.GetSystemInfo != null)
                {
                    string v = Call<string>(api.GetSystemInfo, key, null);
                    if (v != null) return v;
                }
                SetupCraft.Core.Install.SystemFacts f = SetupCraft.Core.Install.SystemFacts.Detect();
                string fallback = f.Get(key);
                if (fallback != null) return fallback;
                if (string.Equals(key, "osVersion", StringComparison.OrdinalIgnoreCase)) return f.OSVersionString;
                return string.Empty;
            });
            // v1.3.4 检测语义：只读存在性探测白名单（仅 bool，无内容枚举，沙箱边界不变）。
            s.Globals["FileExists"] = new Func<string, bool>(delegate(string path)
            {
                if (api.FileExists == null) return false;
                try { return api.FileExists(path); } catch (Exception) { return false; }
            });
            s.Globals["RegExists"] = new Func<string, string, bool>(delegate(string keyPath, string valueName)
            {
                if (api.RegExists == null) return false;
                try { return api.RegExists(keyPath, valueName); } catch (Exception) { return false; }
            });
            // U4：把注册表扩展 API 注入沙箱全局（委托类型已确定，MoonSharp 可直接包装）。
            if (api.Extensions != null)
            {
                foreach (KeyValuePair<string, object> kv in api.Extensions)
                {
                    if (string.IsNullOrEmpty(kv.Key) || kv.Value == null) continue;
                    s.Globals[kv.Key] = kv.Value;
                }
            }
            return s;
        }

        private static void SafeLog(LuaHostApi api, string m)
        {
            if (api.Log != null)
                try { api.Log(m); } catch (Exception) { }
        }

        private static T Call<T>(Func<string, T> f, string arg, T fallback)
        {
            if (f == null) return fallback;
            try { return f(arg); } catch (Exception) { return fallback; }
        }

        private static TResult Call<T1, T2, TResult>(Func<T1, T2, TResult> f, TResult fallback, T1 a, T2 b)
        {
            if (f == null) return fallback;
            try { return f(a, b); } catch (Exception) { return fallback; }
        }

        private static void CallVoid<T>(Action<T> f, T arg)
        {
            if (f == null) return;
            try { f(arg); } catch (Exception) { }
        }

        private static void CallVoid<T1, T2>(Action<T1, T2> f, T1 a, T2 b)
        {
            if (f == null) return;
            try { f(a, b); } catch (Exception) { }
        }

        private static void RunThread(object state)
        {
            RunJob job = (RunJob)state;
            try
            {
                Script s = job.ExistingScript ?? CreateSandbox(job.Api);
                if (job.Hook != null)
                {
                    DynValue fn = s.Globals.Get(job.Hook);
                    if (fn == null || fn.Type != DataType.Function) return; // 钩子未定义，零开销
                    DynValue[] a = new DynValue[job.Args == null ? 0 : job.Args.Length];
                    for (int i = 0; a.Length > 0 && i < job.Args.Length; i++) a[i] = DynValue.NewString(job.Args[i]);
                    s.Call(fn, a);
                }
                else
                {
                    s.DoString(job.Source);
                    if (job.LoadOnly) job.ProducedScript = s;
                }
            }
            catch (ThreadAbortException)
            {
                // 超时护栏触发：线程被 Abort，不在这里重置（由外层 Join 判定 LimitHit）。
            }
            catch (Exception ex)
            {
                job.Error = ex;
            }
        }

        /// <summary>
        /// 在独立线程跑一段脚本，轮询检测超时与托管堆增量超限，超了 Abort。
        /// timeoutMs/maxMemoryMb：0=用引擎默认，内存<0=不限。soft limit（进程内托管堆增量），非 OS 硬隔离。
        /// </summary>
        private LuaRunResult RunGuarded(string source, string hook, string[] args, Script existing, bool loadOnly,
            int timeoutMs = 0, int maxMemoryMb = 0)
        {
            LuaRunResult r = new LuaRunResult { Success = true };
            if (hook == null && string.IsNullOrWhiteSpace(source)) return r;

            int limitMs = timeoutMs > 0 ? timeoutMs : _defaultTimeoutMs;
            int memMb = maxMemoryMb == 0 ? _defaultMaxMemoryMb : maxMemoryMb;
            long startHeap = GC.GetTotalMemory(false);
            RunJob job = new RunJob
            {
                Source = source, Hook = hook, Args = args, Api = _api,
                ExistingScript = existing, LoadOnly = loadOnly,
                TimeoutMs = limitMs, MaxMemoryMb = memMb, StartHeapBytes = startHeap
            };
            Thread t = new Thread(new ParameterizedThreadStart(RunThread));
            t.IsBackground = true;
            t.Start(job);

            // 轮询：每 50ms 检查一次，兼顾超时与内存增量，任一超限即 Abort。
            const int PollMs = 50;
            Stopwatch sw = Stopwatch.StartNew();
            bool finished = false;
            string limitReason = null;
            while (!finished)
            {
                finished = t.Join(PollMs);
                if (finished) break;
                if (sw.ElapsedMilliseconds >= limitMs)
                {
                    limitReason = "执行超时（" + limitMs + "ms），可能存在死循环";
                    break;
                }
                if (memMb >= 0)
                {
                    long delta = GC.GetTotalMemory(false) - startHeap;
                    if (delta > (long)memMb * 1024L * 1024L)
                    {
                        limitReason = "内存超限（" + memMb + "MB），已强制中断";
                        break;
                    }
                }
            }
            sw.Stop();
            if (limitReason != null)
            {
                try { t.Abort(); } catch (Exception) { }
                try { t.Join(200); } catch (Exception) { }
                r.Success = false;
                r.LimitHit = true;
                r.Error = "脚本" + limitReason;
                return r;
            }
            if (job.Error != null)
            {
                r.Success = false;
                r.Error = job.Error.Message;
            }
            if (loadOnly && r.Success && job.ProducedScript != null)
            {
                _loaded.Add(job.ProducedScript);
                _limits[job.ProducedScript] = new ScriptLimits { TimeoutMs = limitMs, MaxMemoryMb = memMb };
            }
            return r;
        }

        /// <summary>
        /// 加载脚本源码到持久 Script（其定义的钩子供后续 CallHook 用），带超时护栏。
        /// </summary>
        public LuaRunResult Load(string source)
        {
            return Load(source, 0, 0);
        }

        /// <summary>加载脚本，可指定本段的超时(ms)与内存上限(MB)。0=用引擎默认，内存&lt;0=不限。</summary>
        public LuaRunResult Load(string source, int timeoutMs, int maxMemoryMb)
        {
            return RunGuarded(source, null, null, null, true, timeoutMs, maxMemoryMb);
        }

        /// <summary>执行一段临时脚本（独立于持久脚本，不会注册钩子），带护栏。</summary>
        public LuaRunResult Execute(string source)
        {
            return Execute(source, 0, 0);
        }

        public LuaRunResult Execute(string source, int timeoutMs, int maxMemoryMb)
        {
            return RunGuarded(source, null, null, null, false, timeoutMs, maxMemoryMb);
        }

        /// <summary>
        /// 调用所有已加载脚本导出的同名钩子（存在才调，缺席零开销）。
        /// 多脚本工程里每个脚本各调一次：任一失败/超时都会合并到结果，fail-soft 由宿主决定。
        /// </summary>
        public LuaRunResult CallHook(string hookName, params string[] args)
        {
            LuaRunResult all = new LuaRunResult { Success = true };
            // 快照，避免脚本加载与回调并发时集合被修改。
            Script[] scripts = _loaded.ToArray();
            foreach (Script s in scripts)
            {
                ScriptLimits lim;
                int to = 0, mem = 0;
                if (_limits.TryGetValue(s, out lim)) { to = lim.TimeoutMs; mem = lim.MaxMemoryMb; }
                LuaRunResult one = RunGuarded(null, hookName, args, s, false, to, mem);
                if (!one.Success)
                {
                    all.Success = false;
                    all.LimitHit = all.LimitHit || one.LimitHit;
                    all.Error = string.IsNullOrEmpty(all.Error)
                        ? one.Error
                        : all.Error + " | " + one.Error;
                }
            }
            return all;
        }
    }
}
