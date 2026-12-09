using System;
using System.Collections.Generic;

namespace SetupCraft.Core.Context
{
    /// <summary>安装阶段（驱动向导的 页面/进度/完成 三态 UI，零 UI 依赖的纯状态）。</summary>
    public enum InstallPhase
    {
        Wizard = 0,
        Installing = 1,
        Succeeded = 2,
        Failed = 3
    }

    /// <summary>
    /// 页面数据上下文契约（docs/02 §21.2.2 IScPageContext）。
    /// 页面通过绑定表达式读写这些变量；"显示 ≠ 安装"纪律：页面只能写这里声明的变量，
    /// 真正的安装动作由 MANIFEST 的 actions[] 决定，页面无权触发。
    /// 零 UI 依赖：任何承载体（WPF/WinForm/Avalonia/Console）都能提供实现。
    /// </summary>
    public interface IScPageContext
    {
        // 只读元信息
        string AppName { get; }
        string AppVersion { get; }
        string Publisher { get; }
        string LicenseText { get; }

        // 可写变量（写入即进入变量集，经校验后进入 Plan）
        string InstallPath { get; set; }
        IList<string> SelectedComponents { get; }
        /// <summary>勾选/取消一个组件（幂等；required 组件由 Studio 侧不呈现取消，这里仅做集合维护）。</summary>
        void SetComponentSelected(string componentId, bool selected);
        /// <summary>组件是否已被选中（供 CheckBox 绑定初始态）。</summary>
        bool IsComponentSelected(string componentId);
        bool LicenseAccepted { get; set; }

        // 只读状态
        double Progress { get; }
        string ProgressActionId { get; }
        string ProgressLabel { get; }
        InstallPhase Phase { get; }
        event EventHandler ProgressChanged;
        event EventHandler PhaseChanged;
        void SetProgress(double ratio, string actionId, string label);
        void SetPhase(InstallPhase phase);
        string Log { get; }

        // 变量字典（绑定表达式的求值来源）
        object GetVariable(string name);
        void SetVariable(string name, object value);
        event EventHandler VariableChanged;

        // 命令（页面唯一的行为出口）
        IScCommand NextCommand { get; set; }
        IScCommand BackCommand { get; set; }
        IScCommand CancelCommand { get; set; }
        /// <summary>完成/关闭命令（安装结束页的"完成"按钮）。为空时 Builder 回落 CancelCommand。</summary>
        IScCommand FinishCommand { get; set; }
        /// <summary>
        /// U32：立即安装命令（variant=install 的按钮）。与 NextCommand 的区别：
        /// 不判断是否末页，点了就在当前页触发安装；安装成功后继续走后面的自定义页面（配置页等）。
        /// 为空时 Builder 回落到 NextCommand（未接线的宿主零回归）。
        /// </summary>
        IScCommand InstallCommand { get; set; }
    }

    /// <summary>默认的纯数据上下文实现（零 UI 依赖，可单测）。</summary>
    public sealed class ScPageContext : IScPageContext
    {
        private readonly Dictionary<string, object> _variables;

        public string AppName { get; set; }
        public string AppVersion { get; set; }
        public string Publisher { get; set; }
        public string LicenseText { get; set; }
        public string InstallPath { get; set; }
        public bool LicenseAccepted { get; set; }
        public double Progress { get; private set; }
        public string ProgressActionId { get; private set; }
        public string ProgressLabel { get; private set; }
        public InstallPhase Phase { get; private set; }
        public string Log { get; set; }
        public IList<string> SelectedComponents { get; private set; }
        public IScCommand NextCommand { get; set; }
        public IScCommand BackCommand { get; set; }
        public IScCommand CancelCommand { get; set; }
        public IScCommand FinishCommand { get; set; }
        public IScCommand InstallCommand { get; set; }

        public event EventHandler VariableChanged;
        public event EventHandler ProgressChanged;
        public event EventHandler PhaseChanged;

        public ScPageContext()
        {
            _variables = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            SelectedComponents = new List<string>();
            AppName = string.Empty;
            AppVersion = string.Empty;
            Publisher = string.Empty;
            LicenseText = string.Empty;
            InstallPath = string.Empty;
            Log = string.Empty;
            Progress = 0;
            ProgressActionId = string.Empty;
            ProgressLabel = string.Empty;
            Phase = InstallPhase.Wizard;
        }

        public void SetProgress(double ratio, string actionId, string label)
        {
            Progress = ratio < 0 ? 0 : (ratio > 1 ? 1 : ratio);
            ProgressActionId = actionId ?? string.Empty;
            ProgressLabel = label ?? string.Empty;
            EventHandler h = ProgressChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        public void SetPhase(InstallPhase phase)
        {
            if (Phase == phase) return;
            Phase = phase;
            EventHandler h = PhaseChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        public object GetVariable(string name)
        {
            object v;
            return _variables.TryGetValue(name, out v) ? v : null;
        }

        /// <summary>变量快照（键序确定），供 InstallContext 构建时把页面写入的变量全部带入。</summary>
        public KeyValuePair<string, object>[] SnapshotVariables()
        {
            List<string> keys = new List<string>(_variables.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            KeyValuePair<string, object>[] arr = new KeyValuePair<string, object>[keys.Count];
            for (int i = 0; i < keys.Count; i++)
                arr[i] = new KeyValuePair<string, object>(keys[i], _variables[keys[i]]);
            return arr;
        }

        public void SetVariable(string name, object value)
        {
            _variables[name] = value;
            EventHandler h = VariableChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        public void SetComponentSelected(string componentId, bool selected)
        {
            if (string.IsNullOrEmpty(componentId)) return;
            if (selected)
            {
                if (!SelectedComponents.Contains(componentId)) SelectedComponents.Add(componentId);
            }
            else SelectedComponents.Remove(componentId);
            SetVariable("component:" + componentId, selected);
        }

        public bool IsComponentSelected(string componentId)
        {
            return !string.IsNullOrEmpty(componentId) && SelectedComponents.Contains(componentId);
        }
    }
}
