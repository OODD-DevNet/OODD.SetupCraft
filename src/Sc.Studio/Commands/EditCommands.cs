using System;
using System.Collections.Generic;
using SetupCraft.Core.Events;
using SetupCraft.Core.Model;
using SetupCraft.Studio.Project;

namespace SetupCraft.Studio.Commands
{
    /// <summary>可撤销编辑命令（O33：粒度=一个可撤销命令，而非文件级）。</summary>
    public interface IEditCommand
    {
        string Name { get; }
        string MergeKey { get; }
        void Do();
        void Undo();
    }

    /// <summary>撤销栈：Do 时压入，支持同 MergeKey 的连续操作合并（如拖动/搓数）。</summary>
    public sealed class UndoStack
    {
        private readonly List<IEditCommand> _undo = new List<IEditCommand>();
        private readonly List<IEditCommand> _redo = new List<IEditCommand>();
        private const int MaxSteps = 100;

        public int UndoCount { get { return _undo.Count; } }
        public int RedoCount { get { return _redo.Count; } }
        public bool CanUndo { get { return _undo.Count > 0; } }
        public bool CanRedo { get { return _redo.Count > 0; } }

        public void Execute(IEditCommand cmd)
        {
            if (cmd == null) return;
            cmd.Do();
            // 连续同键合并（拖动/文本输入不灌满撤销栈）
            if (!string.IsNullOrEmpty(cmd.MergeKey) && _undo.Count > 0 &&
                string.Equals(_undo[_undo.Count - 1].MergeKey, cmd.MergeKey, StringComparison.Ordinal))
                return; // 已执行，但不新增条目
            _undo.Add(cmd);
            while (_undo.Count > MaxSteps) _undo.RemoveAt(0);
            _redo.Clear();
        }

        public bool Undo()
        {
            if (_undo.Count == 0) return false;
            IEditCommand cmd = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            cmd.Undo();
            _redo.Add(cmd);
            return true;
        }

        public bool Redo()
        {
            if (_redo.Count == 0) return false;
            IEditCommand cmd = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            cmd.Do();
            _undo.Add(cmd);
            return true;
        }

        public void Clear()
        {
            _undo.Clear();
            _redo.Clear();
        }
    }

    /// <summary>移动元素命令（拖动松开后提交，带 MergeKey 合并连续拖动）。</summary>
    public sealed class MoveElementCommand : IEditCommand
    {
        private readonly PageElement _element;
        private readonly double _oldX, _oldY, _newX, _newY;
        public string Name { get { return "移动元素"; } }
        public string MergeKey { get { return "move:" + _element.Id; } }

        public MoveElementCommand(PageElement e, double nx, double ny)
            : this(e, e.X, e.Y, nx, ny) { }

        /// <summary>带显式旧值：拖拽结束时模型已是终值，旧值由画布在拖动开始处记录，避免 old==new 空撤销。</summary>
        public MoveElementCommand(PageElement e, double ox, double oy, double nx, double ny)
        {
            _element = e;
            _oldX = ox; _oldY = oy;
            _newX = nx; _newY = ny;
        }

        public void Do() { _element.X = _newX; _element.Y = _newY; }
        public void Undo() { _element.X = _oldX; _element.Y = _oldY; }
    }

    /// <summary>缩放元素命令。</summary>
    public sealed class ResizeElementCommand : IEditCommand
    {
        private readonly PageElement _element;
        private readonly double _ox, _oy, _ow, _oh, _nx, _ny, _nw, _nh;
        public string Name { get { return "缩放元素"; } }
        public string MergeKey { get { return "resize:" + _element.Id; } }

        public ResizeElementCommand(PageElement e, double nx, double ny, double nw, double nh)
            : this(e, e.X, e.Y, e.Width, e.Height, nx, ny, nw, nh) { }

        /// <summary>带显式旧值：拖拽结束时模型已是终值，旧值由画布记录。</summary>
        public ResizeElementCommand(PageElement e, double ox, double oy, double ow, double oh,
            double nx, double ny, double nw, double nh)
        {
            _element = e;
            _ox = ox; _oy = oy; _ow = ow; _oh = oh;
            _nx = nx; _ny = ny; _nw = nw; _nh = nh;
        }

        public void Do() { _element.X = _nx; _element.Y = _ny; _element.Width = _nw; _element.Height = _nh; }
        public void Undo() { _element.X = _ox; _element.Y = _oy; _element.Width = _ow; _element.Height = _oh; }
    }

    /// <summary>属性修改命令（文本/绑定/变体等，带旧值快照）。</summary>
    public sealed class SetPropertyCommand : IEditCommand
    {
        private readonly PageElement _element;
        private readonly string _prop;
        private readonly string _old, _new;
        public string Name { get { return "修改属性"; } }
        public string MergeKey { get { return "prop:" + _element.Id + ":" + _prop; } }

        public SetPropertyCommand(PageElement e, string prop, string value)
        {
            _element = e; _prop = prop; _old = Get(e, prop); _new = value;
        }

        public void Do() { Set(_element, _prop, _new); }
        public void Undo() { Set(_element, _prop, _old); }

        private static string Get(PageElement e, string p)
        {
            // 通用属性袋：prop:<key> 走 Props 字典，新增属性零命令改动。
            if (p != null && p.StartsWith("prop:", StringComparison.Ordinal))
                return e.GetProp(p.Substring("prop:".Length), string.Empty);
            switch (p)
            {
                case "Text": return e.Text;
                case "Binding": return e.Binding;
                case "WriteVar": return e.WriteVar;
                case "Variant": return e.Variant;
                case "ToolTip": return e.ToolTip;
                case "Type": return e.Type;
                case "Id": return e.Id;
                // 样式覆盖字段（空串=继承主题）
                case "CornerRadius": return e.CornerRadius;
                case "FontSize": return e.FontSize;
                case "FontWeight": return e.FontWeight;
                case "Background": return e.Background;
                case "Foreground": return e.Foreground;
                case "BorderBrush": return e.BorderBrush;
                case "BorderThickness": return e.BorderThickness;
                case "Padding": return e.Padding;
                // bool 字段以 "true"/"false" 字符串承载（命令接口是 string）
                case "IsEnabled": return e.IsEnabled ? "true" : "false";
                case "IsVisible": return e.IsVisible ? "true" : "false";
                default: return string.Empty;
            }
        }

        private static void Set(PageElement e, string p, string v)
        {
            if (p != null && p.StartsWith("prop:", StringComparison.Ordinal))
            {
                e.SetProp(p.Substring("prop:".Length), v);
                return;
            }
            switch (p)
            {
                case "Text": e.Text = v; break;
                case "Binding": e.Binding = v; break;
                case "WriteVar": e.WriteVar = v; break;
                case "Variant": e.Variant = v; break;
                case "ToolTip": e.ToolTip = v; break;
                case "Type": e.Type = v; break;
                case "Id": e.Id = v; break;
                case "CornerRadius": e.CornerRadius = v; break;
                case "FontSize": e.FontSize = v; break;
                case "FontWeight": e.FontWeight = v; break;
                case "Background": e.Background = v; break;
                case "Foreground": e.Foreground = v; break;
                case "BorderBrush": e.BorderBrush = v; break;
                case "BorderThickness": e.BorderThickness = v; break;
                case "Padding": e.Padding = v; break;
                case "IsEnabled": e.IsEnabled = ParseBool(v); break;
                case "IsVisible": e.IsVisible = ParseBool(v); break;
            }
        }

        private static bool ParseBool(string v)
        {
            bool b;
            return bool.TryParse(v, out b) ? b : false;
        }
    }

    /// <summary>新增元素命令。</summary>
    public sealed class AddElementCommand : IEditCommand
    {
        private readonly PageModel _page;
        private readonly PageElement _element;
        public string Name { get { return "新增元素"; } }
        public string MergeKey { get { return null; } }
        public PageElement Element { get { return _element; } }

        public AddElementCommand(PageModel page, PageElement e) { _page = page; _element = e; }
        public void Do() { if (!_page.Elements.Contains(_element)) _page.Elements.Add(_element); }
        public void Undo() { _page.Elements.Remove(_element); }
    }

    /// <summary>层级调整：列表顺序即层级（末尾=顶层），四种操作只改列表位置，可撤销。</summary>
    public enum ElementZOrderAction { BringToFront, SendToBack, BringForward, SendBackward }

    public sealed class ReorderElementCommand : IEditCommand
    {
        private readonly PageModel _page;
        private readonly PageElement _element;
        private readonly int _from;
        private readonly int _to;

        public string Name { get { return "调整层级"; } }
        public string MergeKey { get { return null; } }

        public ReorderElementCommand(PageModel page, PageElement element, ElementZOrderAction action)
        {
            _page = page;
            _element = element;
            _from = page == null || element == null ? -1 : page.Elements.IndexOf(element);
            int last = page == null ? -1 : page.Elements.Count - 1;
            int to = _from;
            if (_from >= 0)
            {
                switch (action)
                {
                    case ElementZOrderAction.BringToFront: to = last; break;
                    case ElementZOrderAction.SendToBack: to = 0; break;
                    case ElementZOrderAction.BringForward: to = Math.Min(last, _from + 1); break;
                    case ElementZOrderAction.SendBackward: to = Math.Max(0, _from - 1); break;
                }
            }
            _to = to;
        }

        public void Do()
        {
            if (_from < 0 || _to < 0 || _from == _to) return;
            _page.Elements.Remove(_element);
            _page.Elements.Insert(_to, _element);
        }

        public void Undo()
        {
            if (_from < 0 || _to < 0 || _from == _to) return;
            _page.Elements.Remove(_element);
            _page.Elements.Insert(_from, _element);
        }
    }

    /// <summary>删除元素命令。</summary>
    public sealed class DeleteElementCommand : IEditCommand
    {
        private readonly PageModel _page;
        private readonly PageElement _element;
        private readonly int _index;
        public string Name { get { return "删除元素"; } }
        public string MergeKey { get { return null; } }
        public PageElement Element { get { return _element; } }

        public DeleteElementCommand(PageModel page, PageElement e)
        {
            _page = page; _element = e; _index = page.Elements.IndexOf(e);
        }
        public void Do() { _page.Elements.Remove(_element); }
        public void Undo() { _page.Elements.Insert(Math.Max(0, _index), _element); }
    }

    /// <summary>批量删除（Ctrl+Delete / 多选删除），逆序恢复保留原位置。</summary>
    public sealed class DeleteElementsCommand : IEditCommand
    {
        private readonly PageModel _page;
        private readonly List<PageElement> _elements = new List<PageElement>();
        private readonly List<int> _indices = new List<int>();
        public string Name { get { return "删除元素"; } }
        public string MergeKey { get { return null; } }
        public IList<PageElement> Elements { get { return _elements; } }

        public DeleteElementsCommand(PageModel page, IList<PageElement> elements)
        {
            _page = page;
            foreach (PageElement e in elements)
            {
                if (e == null) continue;
                _elements.Add(e);
                _indices.Add(page.Elements.IndexOf(e));
            }
        }
        public void Do() { foreach (PageElement e in _elements) _page.Elements.Remove(e); }
        public void Undo()
        {
            for (int i = 0; i < _elements.Count; i++)
            {
                int at = Math.Min(Math.Max(0, _indices[i]), _page.Elements.Count);
                _page.Elements.Insert(at, _elements[i]);
            }
        }
    }

    /// <summary>复制元素（Ctrl+D）：深拷贝字段、生成唯一 Id、偏移落点。</summary>
    public sealed class DuplicateElementsCommand : IEditCommand
    {
        private readonly PageModel _page;
        private readonly List<PageElement> _sources = new List<PageElement>();
        private readonly List<PageElement> _copies = new List<PageElement>();
        public string Name { get { return "复制元素"; } }
        public string MergeKey { get { return null; } }
        public IList<PageElement> Copies { get { return _copies; } }

        public DuplicateElementsCommand(PageModel page, IList<PageElement> sources, double offset)
        {
            _page = page;
            foreach (PageElement e in sources) if (e != null) _sources.Add(e);
            foreach (PageElement e in _sources)
            {
                PageElement c = Clone(e);
                c.Id = UniqueId(page, e.Id);
                c.X += offset; c.Y += offset;
                _copies.Add(c);
            }
        }
        public void Do() { foreach (PageElement c in _copies) if (!_page.Elements.Contains(c)) _page.Elements.Add(c); }
        public void Undo() { foreach (PageElement c in _copies) _page.Elements.Remove(c); }

        internal static PageElement Clone(PageElement e)
        {
            PageElement c = new PageElement();
            c.Id = e.Id; c.Type = e.Type; c.X = e.X; c.Y = e.Y; c.Width = e.Width; c.Height = e.Height;
            c.Text = e.Text; c.Binding = e.Binding; c.WriteVar = e.WriteVar; c.Variant = e.Variant;
            c.ToolTip = e.ToolTip; c.IsEnabled = e.IsEnabled; c.IsVisible = e.IsVisible;
            c.CornerRadius = e.CornerRadius; c.FontSize = e.FontSize; c.FontWeight = e.FontWeight;
            c.Background = e.Background; c.Foreground = e.Foreground; c.BorderBrush = e.BorderBrush;
            c.BorderThickness = e.BorderThickness; c.Padding = e.Padding;
            if (e.Props != null)
                c.Props = new Dictionary<string, string>(e.Props, StringComparer.OrdinalIgnoreCase);
            // 深拷贝事件：复制组件后 Lua 动作必须随副本存在（原实现只拷 13 个标量字段，事件/属性袋/样式全丢）。
            if (e.Events != null)
            {
                foreach (EventBinding b in e.Events)
                {
                    EventBinding nb = new EventBinding { Event = b.Event };
                    foreach (EventAction a in b.Actions)
                    {
                        nb.Actions.Add(new EventAction
                        {
                            Id = a.Id, Kind = a.Kind, Content = a.Content, ScriptRef = a.ScriptRef, TimeoutMs = a.TimeoutMs,
                            ContinueOnError = a.ContinueOnError, RollbackOnFailure = a.RollbackOnFailure,
                            Rollback = a.Rollback, When = a.When
                        });
                    }
                    c.Events.Add(nb);
                }
            }
            return c;
        }
        internal static string UniqueId(PageModel page, string baseId)
        {
            string root = baseId;
            int i = root.LastIndexOf('_');
            int n = 1;
            if (i > 0)
            {
                string suffix = root.Substring(i + 1);
                int parsed;
                if (int.TryParse(suffix, out parsed)) { root = root.Substring(0, i); n = parsed + 1; }
            }
            while (Exists(page, root + "_" + n.ToString(System.Globalization.CultureInfo.InvariantCulture))) n++;
            return root + "_" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        private static bool Exists(PageModel page, string id)
        {
            foreach (PageElement e in page.Elements) if (string.Equals(e.Id, id, StringComparison.Ordinal)) return true;
            return false;
        }
    }

    /// <summary>批量位移（方向键微移 / 对齐分布），记录每个元素旧值，可整步撤销。</summary>
    public sealed class TransformElementsCommand : IEditCommand
    {
        private readonly List<PageElement> _elements = new List<PageElement>();
        private readonly List<double> _oldX = new List<double>(), _oldY = new List<double>();
        private readonly List<double> _newX = new List<double>(), _newY = new List<double>();
        public string Name { get { return "调整位置"; } }
        public string MergeKey { get { return "nudge"; } }

        public void Add(PageElement e, double nx, double ny)
        {
            if (e == null) return;
            _elements.Add(e); _oldX.Add(e.X); _oldY.Add(e.Y); _newX.Add(nx); _newY.Add(ny);
        }
        /// <summary>显式指定旧/新值：拖拽期间模型已是终值，旧值由调用方在拖动开始时捕获。</summary>
        public void AddExplicit(PageElement e, double ox, double oy, double nx, double ny)
        {
            if (e == null) return;
            _elements.Add(e); _oldX.Add(ox); _oldY.Add(oy); _newX.Add(nx); _newY.Add(ny);
        }
        public bool IsEmpty { get { return _elements.Count == 0; } }
        public void Do() { for (int i = 0; i < _elements.Count; i++) { _elements[i].X = _newX[i]; _elements[i].Y = _newY[i]; } }
        public void Undo() { for (int i = 0; i < _elements.Count; i++) { _elements[i].X = _oldX[i]; _elements[i].Y = _oldY[i]; } }
    }

    /// <summary>对齐分布命令（基于最终坐标批量位移），复用 TransformElementsCommand 的撤销语义。</summary>
    public sealed class ArrangeElementsCommand : IEditCommand
    {
        private readonly TransformElementsCommand _inner;
        public string Name { get { return "对齐分布"; } }
        public string MergeKey { get { return null; } }
        public ArrangeElementsCommand(TransformElementsCommand inner) { _inner = inner; }
        public void Do() { _inner.Do(); }
        public void Undo() { _inner.Undo(); }
    }
}
