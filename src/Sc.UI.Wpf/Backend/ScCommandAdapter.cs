using System;
using System.Windows.Input;
using SetupCraft.Core.Context;

namespace SetupCraft.UI.Wpf.Backend
{
    /// <summary>
    /// 把内核的 IScCommand 适配成 WPF ICommand。
    /// 这是"承载体适配层"的典型例子：内核命令零 UI 依赖，WPF 在此处翻译。
    /// 换 WinForm/Avalonia 时各自写自己的适配器，内核不变。
    /// </summary>
    public sealed class ScCommandAdapter : ICommand
    {
        private readonly IScCommand _inner;

        public ScCommandAdapter(IScCommand inner)
        {
            if (inner == null) throw new ArgumentNullException("inner");
            _inner = inner;
            _inner.CanExecuteChanged += OnInnerCanExecuteChanged;
        }

        public bool CanExecute(object parameter) { return _inner.CanExecute(parameter); }
        public void Execute(object parameter) { _inner.Execute(parameter); }
        public event EventHandler CanExecuteChanged;

        private void OnInnerCanExecuteChanged(object sender, EventArgs e)
        {
            EventHandler h = CanExecuteChanged;
            if (h != null) h(this, EventArgs.Empty);
        }
    }
}
