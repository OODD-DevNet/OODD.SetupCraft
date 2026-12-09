using System;

namespace SetupCraft.Core.Context
{
    /// <summary>
    /// UI 无关的命令抽象。页面的唯一行为出口是 Command 绑定（ADR-023）。
    /// 这里刻意不引用 System.Windows.Input.ICommand —— 那是 WPF 类型，
    /// 一旦引用就把内核绑死在 WPF 上，违反"UI 只是承载体"。
    /// WPF 后端写一个薄适配器把 IScCommand 转成 ICommand 即可。
    /// </summary>
    public interface IScCommand
    {
        bool CanExecute(object parameter);
        void Execute(object parameter);
        event EventHandler CanExecuteChanged;
    }

    /// <summary>IScCommand 的默认实现：委托式，无反射。</summary>
    public sealed class ScDelegateCommand : IScCommand
    {
        private readonly Func<object, bool> _canExecute;
        private readonly Action<object> _execute;

        public ScDelegateCommand(Action<object> execute)
            : this(execute, null)
        {
        }

        public ScDelegateCommand(Action<object> execute, Func<object, bool> canExecute)
        {
            if (execute == null) throw new ArgumentNullException("execute");
            _execute = execute;
            _canExecute = canExecute;
        }

        public bool CanExecute(object parameter)
        {
            return _canExecute == null || _canExecute(parameter);
        }

        public void Execute(object parameter)
        {
            if (CanExecute(parameter)) _execute(parameter);
        }

        public event EventHandler CanExecuteChanged;

        public void RaiseCanExecuteChanged()
        {
            EventHandler h = CanExecuteChanged;
            if (h != null) h(this, EventArgs.Empty);
        }
    }
}
