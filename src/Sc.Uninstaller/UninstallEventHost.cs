using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SetupCraft.Core.Context;
using SetupCraft.Core.Events;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Text;
using SetupCraft.Install;
using SetupCraft.Scripting;

namespace SetupCraft.Uninstaller
{
    /// <summary>
    /// U11：卸载向导事件宿主——与安装向导同构的事件分派、变量回写与 UI 操作 API，
    /// 但不依赖 Sc.Launcher.Wpf（卸载器不引安装器工程）。作用域仅卸载向导页。
    /// 边界：卸载期没有持久 Lua 引擎，OnEvent/Navigate 只登记到日志，不跨事件回调/跳页。
    /// U12：事件派发改为「UI 线程只入队、后台单线程串行执行」——LuaEngine 内部 t.Join
    /// 不会再卡住构建页面的 UI 线程；UI 空闲后 UiGetProp 的 Dispatcher.Invoke 也能真正回值。
    /// </summary>
    public sealed class UninstallEventHost
    {
        private readonly ScPageContext _ctx;
        private readonly Action<string> _log;
        private readonly EventActionDispatcher _dispatcher;
        private readonly Dictionary<string, FrameworkElement> _elements =
            new Dictionary<string, FrameworkElement>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<Action> _queue = new Queue<Action>();
        private readonly object _queueLock = new object();
        private bool _working;
        private readonly Thread _worker;

        public UninstallEventHost(ScPageContext ctx, Action<string> log)
        {
            _ctx = ctx ?? new ScPageContext();
            _log = log ?? delegate(string s) { };
            LuaActionExecutor lua = new LuaActionExecutor();
            lua.BindingConfigurator = ConfigureBindings;
            _dispatcher = new EventActionDispatcher();
            _dispatcher.Register(lua);
            _worker = new Thread(RunQueue);
            _worker.IsBackground = true;
            _worker.Name = "UninstallEventHost";
            _worker.Start();
        }

        private void RunQueue()
        {
            while (true)
            {
                Action work;
                lock (_queueLock)
                {
                    while (_queue.Count == 0) Monitor.Wait(_queueLock);
                    work = _queue.Dequeue();
                    _working = true;
                }
                try { work(); }
                catch (Exception ex) { Say("[事件队列] 异常（已忽略）：" + ex.Message); }
                finally { lock (_queueLock) _working = false; }
            }
        }

        private void Enqueue(Action work)
        {
            lock (_queueLock)
            {
                _queue.Enqueue(work);
                Monitor.Pulse(_queueLock);
            }
        }

        /// <summary>等待已入队事件执行完毕（测试同步点，生产宿主无需调用）。</summary>
        public void WaitForIdle()
        {
            while (true)
            {
                lock (_queueLock)
                    if (_queue.Count == 0 && !_working) return;
                Thread.Sleep(5);
            }
        }

        public PageModel CurrentPage { get; set; }

        private void Say(string line) { _log(line); }

        /// <summary>切页后重建控件索引，脚本按 elementId 操作的一定是当前页控件。</summary>
        public void IndexElements(DependencyObject root)
        {
            lock (_elements)
            {
                _elements.Clear();
                Walk(root);
            }
        }

        private void Walk(DependencyObject o)
        {
            if (o == null) return;
            string id = SetupCraft.UI.Wpf.Builder.ScBuilder.GetElementId(o);
            if (!string.IsNullOrEmpty(id))
            {
                FrameworkElement fe = o as FrameworkElement;
                if (fe != null) _elements[id] = fe;
            }
            // 逻辑树优先：VisualTreeHelper 对尚未挂到 PresentationSource 的树可能返回 0
            // （单测构造的可视树、RenderPage 里刚 Build 还没挂进 ContentControl 的页都会遇到）。
            Panel panel = o as Panel;
            if (panel != null)
            {
                foreach (UIElement child in panel.Children) Walk(child);
                return;
            }
            Decorator decorator = o as Decorator;
            if (decorator != null)
            {
                if (decorator.Child != null) Walk(decorator.Child);
                return;
            }
            ContentControl content = o as ContentControl;
            if (content != null)
            {
                DependencyObject inner = content.Content as DependencyObject;
                if (inner != null) Walk(inner);
                return;
            }
            int n = VisualTreeHelper.GetChildrenCount(o);
            for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(o, i));
        }

        private void ConfigureBindings(LuaApiBindings b)
        {
            b.UiTextHandler = delegate(string key)
            {
                string v = ScLocalization.T(key);
                return string.IsNullOrEmpty(v) ? (key ?? string.Empty) : v;
            };
            b.StateReader = delegate(string key)
            {
                if (string.Equals(key, "progress", StringComparison.OrdinalIgnoreCase))
                    return _ctx.Progress.ToString(CultureInfo.InvariantCulture);
                if (string.Equals(key, "licenseAccepted", StringComparison.OrdinalIgnoreCase))
                    return _ctx.LicenseAccepted ? "true" : "false";
                if (string.Equals(key, "currentPage", StringComparison.OrdinalIgnoreCase))
                    return CurrentPage == null ? string.Empty : (CurrentPage.Id ?? string.Empty);
                return null; // 交回内建 event/scope/phase/pageId
            };
            b.TagReader = delegate(string name)
            {
                lock (_ctx)
                {
                    object v = _ctx.GetVariable(name);
                    return v == null ? string.Empty : Convert.ToString(v, CultureInfo.InvariantCulture);
                }
            };
            b.TagWriter = delegate(string name, string value)
            {
                if (string.IsNullOrEmpty(name)) return;
                lock (_ctx) _ctx.SetVariable(name, value);
            };
            b.UiGetPropHandler = GetProp;
            b.UiSetPropHook = SetProp;
            b.UiVisibleHook = SetVisible;
            b.UiEnabledHook = SetEnabled;
            b.EventRegisterHook = delegate(string e, string h)
            { Say("[事件注册] " + e + " -> " + h + "（卸载期无持久 Lua 引擎，仅登记）"); };
            b.NavigateHandler = delegate(string p)
            { Say("[导航请求] " + p + "（卸载页导航由宿主按钮控制）"); };
        }

        private FrameworkElement Find(string id)
        {
            lock (_elements)
            {
                FrameworkElement el;
                return id != null && _elements.TryGetValue(id, out el) ? el : null;
            }
        }

        private static string ReadProp(FrameworkElement el, string prop)
        {
            if (el == null || string.IsNullOrEmpty(prop)) return string.Empty;
            string key = prop.ToLowerInvariant();
            if (key == "text")
            {
                TextBox tb = el as TextBox;
                if (tb != null) return tb.Text ?? string.Empty;
                PasswordBox pb = el as PasswordBox;
                if (pb != null) return pb.Password ?? string.Empty;
                ContentControl cc = el as ContentControl;
                if (cc != null) return cc.Content == null ? string.Empty : Convert.ToString(cc.Content, CultureInfo.InvariantCulture);
                TextBlock blk = el as TextBlock;
                return blk == null ? string.Empty : (blk.Text ?? string.Empty);
            }
            if (key == "isenabled") return el.IsEnabled ? "true" : "false";
            if (key == "isvisible" || key == "visibility")
                return el.Visibility == Visibility.Visible ? "true" : "false";
            if (key == "ischecked")
            {
                ToggleButton t = el as ToggleButton;
                return t == null || t.IsChecked != true ? "false" : "true";
            }
            if (key == "value")
            {
                Selector s = el as Selector;
                if (s != null && s.SelectedItem != null) return Convert.ToString(s.SelectedItem, CultureInfo.InvariantCulture);
                Slider sl = el as Slider;
                return sl == null ? string.Empty : sl.Value.ToString(CultureInfo.InvariantCulture);
            }
            return string.Empty;
        }

        // Lua 跑在 LuaEngine 的后台线程，WPF 依赖属性属控件所属 Dispatcher：
        // 读必须同步封送（要把值回给 Lua），与安装向导 WizardWindow.GetUiProp 同构。
        private string GetProp(string id, string prop)
        {
            FrameworkElement el = Find(id);
            if (el == null) return string.Empty;
            if (el.Dispatcher.CheckAccess()) return ReadProp(el, prop);
            string result = string.Empty;
            el.Dispatcher.Invoke(new Action(delegate { result = ReadProp(el, prop); }));
            return result;
        }

        private static void WriteProp(FrameworkElement el, string prop, string value)
        {
            if (el == null || string.IsNullOrEmpty(prop)) return;
            bool flag;
            double d;
            string key = prop.ToLowerInvariant();
            if (key == "text")
            {
                TextBox tb = el as TextBox;
                if (tb != null) { tb.Text = value ?? string.Empty; return; }
                PasswordBox pb = el as PasswordBox;
                if (pb != null) { pb.Password = value ?? string.Empty; return; }
                TextBlock blk = el as TextBlock;
                if (blk != null) { blk.Text = value ?? string.Empty; return; }
                ContentControl cc = el as ContentControl;
                if (cc != null) cc.Content = value ?? string.Empty;
                return;
            }
            if (key == "isenabled" && bool.TryParse(value, out flag)) el.IsEnabled = flag;
            else if ((key == "isvisible" || key == "visibility") && bool.TryParse(value, out flag))
                el.Visibility = flag ? Visibility.Visible : Visibility.Collapsed;
            else if (key == "ischecked")
            {
                ToggleButton t = el as ToggleButton;
                if (t != null && bool.TryParse(value, out flag)) t.IsChecked = flag;
            }
            else if (key == "value")
            {
                Selector s = el as Selector;
                Slider sl = el as Slider;
                if (s != null)
                {
                    for (int i = 0; i < s.Items.Count; i++)
                        if (string.Equals(Convert.ToString(s.Items[i], CultureInfo.InvariantCulture), value, StringComparison.OrdinalIgnoreCase))
                        { s.SelectedIndex = i; break; }
                }
                else if (sl != null && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) sl.Value = d;
            }
        }

        // 写用 BeginInvoke 异步封送：LuaActionExecutor 在后台线程等脚本返回，
        // 若同步 Invoke 回 UI 线程会与「UI 线程等 Lua 结束」形成死锁。
        // 写入异常在此处落日志——LuaApiRegistry.Safe 会吞异常，否则 UI 失效完全不可观测。
        private void UiWrite(FrameworkElement el, Action write, string what)
        {
            if (el.Dispatcher.CheckAccess())
            {
                try { write(); }
                catch (Exception ex) { Say("[UI 写入失败] " + what + "：" + ex.Message); }
                return;
            }
            el.Dispatcher.BeginInvoke(new Action(delegate
            {
                try { write(); }
                catch (Exception ex) { Say("[UI 写入失败] " + what + "：" + ex.Message); }
            }));
        }

        private void SetProp(string id, string prop, string value)
        {
            FrameworkElement el = Find(id);
            if (el != null) UiWrite(el, delegate { WriteProp(el, prop, value); }, prop);
        }
        private void SetVisible(string id, bool visible)
        {
            FrameworkElement el = Find(id);
            if (el != null) UiWrite(el,
                delegate { el.Visibility = visible ? Visibility.Visible : Visibility.Collapsed; }, "Visibility");
        }
        private void SetEnabled(string id, bool enabled)
        {
            FrameworkElement el = Find(id);
            if (el != null) UiWrite(el, delegate { el.IsEnabled = enabled; }, "IsEnabled");
        }

        public void DispatchElementEvent(string evt, PageElement element, Dictionary<string, string> args)
        {
            if (element == null || element.Events == null) return;
            foreach (EventBinding b in element.Events)
            {
                EventBinding binding = b; // C#5 闭包需局部副本，否则全部捕获同一迭代变量
                if (binding == null || !string.Equals(binding.Event, evt, StringComparison.OrdinalIgnoreCase)) continue;
                Enqueue(delegate
                {
                    DispatchOneBinding(evt, binding, "component", element.Id, element.Type,
                        CurrentPage == null ? string.Empty : CurrentPage.Id, args, "事件");
                });
            }
        }

        public void DispatchPageEvent(string evt, PageModel page)
        {
            if (page == null || page.Events == null) return;
            Dictionary<string, string> args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            args["pageId"] = page.Id ?? string.Empty;
            args["pageTitle"] = page.Title ?? string.Empty;
            foreach (EventBinding b in page.Events)
            {
                EventBinding binding = b;
                if (binding == null || !string.Equals(binding.Event, evt, StringComparison.OrdinalIgnoreCase)) continue;
                Enqueue(delegate
                {
                    DispatchOneBinding(evt, binding, "page", string.Empty, "page", page.Id, args, "页面事件");
                });
            }
        }

        public void NotifyFirstPageEntered()
        {
            DispatchPageEvent(ComponentLifecycle.PageEntered, CurrentPage);
        }

        private void DispatchOneBinding(string evt, EventBinding binding, string scope, string componentId,
            string componentType, string pageId, Dictionary<string, string> args, string prefix)
        {
            if (binding == null || binding.Actions == null || binding.Actions.Count == 0) return;
            try
            {
                InstallContext installCtx = new InstallContext();
                installCtx.Set("InstallDir", _ctx.InstallPath);
                installCtx.Set("InstallPath", _ctx.InstallPath);
                installCtx.Set("AppName", _ctx.AppName);
                installCtx.Set("AppVersion", _ctx.AppVersion);
                KeyValuePair<string, object>[] snapshot;
                lock (_ctx) snapshot = _ctx.SnapshotVariables();
                foreach (KeyValuePair<string, object> kv in snapshot)
                    installCtx.Set(kv.Key, kv.Value == null ? string.Empty : kv.Value.ToString());

                EventContext c = new EventContext();
                foreach (KeyValuePair<string, string> kv in installCtx.SnapshotValues()) c.Variables[kv.Key] = kv.Value;
                c.Event = evt;
                c.Scope = scope;
                c.ComponentId = componentId ?? string.Empty;
                c.ComponentType = componentType ?? string.Empty;
                c.Phase = "uninstall";
                c.PageId = pageId ?? string.Empty;
                if (args != null)
                    foreach (KeyValuePair<string, string> kv in args) c.Args[kv.Key] = kv.Value;

                EventDispatchResult r = _dispatcher.Dispatch(binding.Actions, c);
                foreach (string line in r.Log) Say("[" + prefix + " " + evt + "] " + line);
                lock (_ctx)
                    foreach (KeyValuePair<string, string> kv in c.Variables) _ctx.SetVariable(kv.Key, kv.Value);
            }
            catch (Exception ex) { Say("[" + prefix + " " + evt + "] 异常（已忽略）：" + ex.Message); }
        }
    }
}
