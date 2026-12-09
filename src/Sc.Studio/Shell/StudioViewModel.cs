using System;
using System.Collections.Generic;
using System.Windows;
using SetupCraft.Core.Context;
using SetupCraft.Core.Model;
using SetupCraft.Studio.Canvas;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Project;

namespace SetupCraft.Studio.Shell
{
    /// <summary>
    /// Studio 中枢 ViewModel：持有工程、撤销栈、页面上下文，并把 IScPageContext 实现出来
    /// （页面绑定求值、命令出口）。所有面板与画布共享这一个对象，保证状态一致。
    /// </summary>
    public sealed class StudioViewModel : IScPageContextHolder
    {
        private StudioProject _project;
        private PageModel _currentPage;
        private readonly UndoStack _undo = new UndoStack();
        private readonly ScPageContext _ctx = new ScPageContext();
        private string _activePageSet = PageSetInstall;

        public const string PageSetInstall = "install";
        public const string PageSetUninstall = "uninstall";

        public IScPageContext Context { get { return _ctx; } }
        public StudioProject Project { get { return _project; } }
        public UndoStack Undo { get { return _undo; } }
        public PageModel CurrentPage { get { return _currentPage; } }
        public string FilePath { get; set; }
        /// <summary>当前编辑的页面集合：安装页 / 卸载页（v2.1）。两个集合共用同一画布与属性面板。</summary>
        public string ActivePageSet { get { return _activePageSet; } }
        /// <summary>当前集合的页面列表——所有页面增删/重排/预览都走这里，天然作用于激活集合。</summary>
        public IList<PageModel> Pages
        {
            get
            {
                if (_project == null) return null;
                return PageSetUninstall == _activePageSet ? _project.UninstallPages : _project.Pages;
            }
        }

        public event EventHandler ProjectChanged;
        public event EventHandler CurrentPageChanged;
        /// <summary>预览页里的"取消"按钮：由预览宿主关闭窗口，不在这里弹演示框。</summary>
        public event EventHandler PreviewCancelRequested;

        public StudioViewModel()
        {
            WireContext();
        }

        public void LoadProject(StudioProject p, string path)
        {
            _project = p;
            FilePath = path;
            _undo.Clear();
            if (p.UninstallPages == null) p.UninstallPages = new List<PageModel>();
            _activePageSet = PageSetInstall;
            _currentPage = p.Pages.Count > 0 ? p.Pages[0] : null;
            SyncContext();
            RaiseProjectChanged();
            RaiseCurrentPageChanged();
        }

        public void SetCurrentPage(PageModel page)
        {
            _currentPage = page;
            SyncContext();
            RaiseCurrentPageChanged();
        }

        /// <summary>切换编辑集合（安装页/卸载页）。切换后自动选中该集合首页；空集合置空页。</summary>
        public void SetActivePageSet(string pageSet)
        {
            string target = PageSetUninstall == pageSet ? PageSetUninstall : PageSetInstall;
            if (_project == null) return;
            if (PageSetUninstall == target && _project.UninstallPages == null)
                _project.UninstallPages = new List<PageModel>();
            _activePageSet = target;
            IList<PageModel> list = Pages;
            _currentPage = list != null && list.Count > 0 ? list[0] : null;
            SyncContext();
            RaiseProjectChanged();
            RaiseCurrentPageChanged();
        }

        public void Execute(IEditCommand cmd)
        {
            _undo.Execute(cmd);
            RaiseProjectChanged();
        }

        private void WireContext()
        {
            // 预览中的导航是真导航：直接切页；取消交给预览宿主关窗。没有演示弹窗/空委托。
            _ctx.NextCommand = new ScDelegateCommand(delegate(object o) { AdvancePage(); });
            _ctx.BackCommand = new ScDelegateCommand(delegate(object o) { BackPage(); });
            _ctx.CancelCommand = new ScDelegateCommand(delegate(object o)
            {
                if (PreviewCancelRequested != null) PreviewCancelRequested(this, EventArgs.Empty);
            });
        }

        private void AdvancePage()
        {
            if (_project == null || _currentPage == null) return;
            IList<PageModel> list = Pages;
            if (list == null) return;
            int i = list.IndexOf(_currentPage);
            if (i >= 0 && i + 1 < list.Count) SetCurrentPage(list[i + 1]);
        }

        private void BackPage()
        {
            if (_project == null || _currentPage == null) return;
            IList<PageModel> list = Pages;
            if (list == null) return;
            int i = list.IndexOf(_currentPage);
            if (i > 0) SetCurrentPage(list[i - 1]);
        }

        private void SyncContext()
        {
            if (_project == null) return;
            _ctx.AppName = _project.AppName;
            _ctx.AppVersion = _project.AppVersion;
            _ctx.Publisher = _project.Publisher;
            string license;
            _ctx.LicenseText = _project.Variables.TryGetValue("LicenseText", out license) ? license : string.Empty;
            string dir;
            if (_project.Variables.TryGetValue("InstallDir", out dir)) _ctx.InstallPath = dir;
            _ctx.SetProgress(0, string.Empty, string.Empty);
            foreach (KeyValuePair<string, string> kv in _project.Variables) _ctx.SetVariable(kv.Key, kv.Value);
        }

        /// <summary>非命令型工程改动（如打包文件增删）后通知各面板刷新，不入撤销栈。</summary>
        public void NotifyProjectChanged() { RaiseProjectChanged(); }

        private void RaiseProjectChanged() { if (ProjectChanged != null) ProjectChanged(this, EventArgs.Empty); }
        private void RaiseCurrentPageChanged() { if (CurrentPageChanged != null) CurrentPageChanged(this, EventArgs.Empty); }
    }
}
