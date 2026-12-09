using System;
using System.Collections.Generic;
using SetupCraft.Core.Model;
using SetupCraft.Studio.Project;

namespace SetupCraft.Studio.Commands
{
    /// <summary>新增页面命令（IList 版可作用于安装页/卸载页任一集合）。</summary>
    public sealed class AddPageCommand : IEditCommand
    {
        private readonly IList<PageModel> _pages;
        private readonly PageModel _page;
        public string Name { get { return "新增页面"; } }
        public string MergeKey { get { return null; } }
        public PageModel Page { get { return _page; } }

        public AddPageCommand(IList<PageModel> pages, PageModel page) { _pages = pages; _page = page; }
        public AddPageCommand(StudioProject project, PageModel page) : this(project.Pages, page) { }
        public void Do() { if (_pages != null && !_pages.Contains(_page)) _pages.Add(_page); }
        public void Undo() { if (_pages != null) _pages.Remove(_page); }
    }

    /// <summary>删除页面命令（IList 版可作用于安装页/卸载页任一集合）。</summary>
    public sealed class DeletePageCommand : IEditCommand
    {
        private readonly IList<PageModel> _pages;
        private readonly PageModel _page;
        private readonly int _index;
        public string Name { get { return "删除页面"; } }
        public string MergeKey { get { return null; } }

        public DeletePageCommand(IList<PageModel> pages, PageModel page)
        {
            _pages = pages; _page = page; _index = pages == null ? -1 : pages.IndexOf(page);
        }
        public DeletePageCommand(StudioProject project, PageModel page) : this(project.Pages, page) { }
        public void Do() { if (_pages != null) _pages.Remove(_page); }
        public void Undo() { if (_pages != null) _pages.Insert(Math.Max(0, _index), _page); }
    }

    /// <summary>页面重排命令（IList 版可作用于安装页/卸载页任一集合）。</summary>
    public sealed class MovePageCommand : IEditCommand
    {
        private readonly IList<PageModel> _pages;
        private readonly PageModel _page;
        private readonly int _from, _to;
        public string Name { get { return "调整页面顺序"; } }
        public string MergeKey { get { return null; } }

        public MovePageCommand(IList<PageModel> pages, PageModel page, int to)
        {
            _pages = pages; _page = page;
            _from = pages == null ? -1 : pages.IndexOf(page);
            _to = pages == null ? 0 : Math.Max(0, Math.Min(to, pages.Count - 1));
        }
        public MovePageCommand(StudioProject project, PageModel page, int to) : this(project.Pages, page, to) { }
        public void Do() { if (_pages == null) return; _pages.Remove(_page); _pages.Insert(Math.Min(_to, _pages.Count), _page); }
        public void Undo() { if (_pages == null) return; _pages.Remove(_page); _pages.Insert(Math.Max(0, Math.Min(_from, _pages.Count)), _page); }
    }

    /// <summary>重命名页面命令（悬停列表项编辑图标）。</summary>
    public sealed class RenamePageCommand : IEditCommand
    {
        private readonly PageModel _page;
        private readonly string _old, _new;
        public string Name { get { return "重命名页面"; } }
        public string MergeKey { get { return null; } }
        public RenamePageCommand(PageModel page, string newTitle)
        {
            _page = page; _old = page.Title; _new = newTitle ?? string.Empty;
        }
        public void Do() { _page.Title = _new; }
        public void Undo() { _page.Title = _old; }
    }

    /// <summary>新增安装动作命令（MANIFEST，与页面树分离）。</summary>
    public sealed class AddActionCommand : IEditCommand
    {
        private readonly StudioProject _project;
        private readonly InstallAction _action;
        public string Name { get { return "新增安装动作"; } }
        public string MergeKey { get { return null; } }
        public InstallAction Action { get { return _action; } }

        public AddActionCommand(StudioProject project, InstallAction action) { _project = project; _action = action; }
        public void Do() { if (!_project.Actions.Contains(_action)) _project.Actions.Add(_action); }
        public void Undo() { _project.Actions.Remove(_action); }
    }

    /// <summary>删除安装动作命令。</summary>
    public sealed class DeleteActionCommand : IEditCommand
    {
        private readonly StudioProject _project;
        private readonly InstallAction _action;
        private readonly int _index;
        public string Name { get { return "删除安装动作"; } }
        public string MergeKey { get { return null; } }

        public DeleteActionCommand(StudioProject project, InstallAction action)
        {
            _project = project; _action = action; _index = project.Actions.IndexOf(action);
        }
        public void Do() { _project.Actions.Remove(_action); }
        public void Undo() { _project.Actions.Insert(Math.Max(0, _index), _action); }
    }

    /// <summary>
    /// 编辑安装动作参数命令：就地替换 Params 字典，保留动作实例身份。
    /// 用 Id 定位活对象（命令/面板重建后仍可撤销），不缓存旧 Params 引用以外的东西。
    /// </summary>
    public sealed class UpdateActionParamsCommand : IEditCommand
    {
        private readonly StudioProject _project;
        private readonly string _actionId;
        private readonly Dictionary<string, string> _old;
        private readonly Dictionary<string, string> _new;
        private readonly string _oldWhen, _newWhen;
        private readonly bool _oldElevation, _newElevation;
        private readonly string _oldPhase, _newPhase;
        public string Name { get { return "编辑动作参数"; } }
        public string MergeKey { get { return null; } }

        public UpdateActionParamsCommand(StudioProject project, InstallAction action, Dictionary<string, string> newParams)
            : this(project, action, newParams, action.When, action.RequiresElevation, action.Phase)
        {
        }

        public UpdateActionParamsCommand(StudioProject project, InstallAction action, Dictionary<string, string> newParams,
            string when, bool requiresElevation)
            : this(project, action, newParams, when, requiresElevation, action.Phase)
        {
        }

        public UpdateActionParamsCommand(StudioProject project, InstallAction action, Dictionary<string, string> newParams,
            string when, bool requiresElevation, string phase)
        {
            _project = project;
            _actionId = action.Id;
            _old = Copy(action.Params);
            _new = Copy(newParams);
            _oldWhen = action.When ?? string.Empty;
            _newWhen = when ?? string.Empty;
            _oldElevation = action.RequiresElevation;
            _newElevation = requiresElevation;
            _oldPhase = PhasePolicy.Normalize(action.Phase);
            _newPhase = PhasePolicy.Normalize(phase);
        }

        public void Do()
        {
            InstallAction a = Find();
            if (a == null) return;
            a.Params = Copy(_new);
            a.When = _newWhen;
            a.RequiresElevation = _newElevation;
            a.Phase = _newPhase;
        }

        public void Undo()
        {
            InstallAction a = Find();
            if (a == null) return;
            a.Params = Copy(_old);
            a.When = _oldWhen;
            a.RequiresElevation = _oldElevation;
            a.Phase = _oldPhase;
        }

        private InstallAction Find()
        {
            foreach (InstallAction a in _project.Actions)
                if (string.Equals(a.Id, _actionId, StringComparison.Ordinal)) return a;
            return null;
        }

        private static Dictionary<string, string> Copy(Dictionary<string, string> src)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal);
            if (src != null)
                foreach (KeyValuePair<string, string> kv in src) d[kv.Key] = kv.Value;
            return d;
        }
    }
}
