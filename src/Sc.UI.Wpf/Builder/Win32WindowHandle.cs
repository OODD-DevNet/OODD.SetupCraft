using System;
using System.Windows.Forms;

namespace SetupCraft.UI.Wpf.Builder
{
    /// <summary>
    /// Win32 父窗口句柄适配器：FolderBrowserDialog 是 WinForms 模态框，
    /// 必须显式指定 owner，否则在无边框 WPF 窗上会落到主窗背后/失去焦点（表现为"点了没反应"）。
    /// </summary>
    internal sealed class Win32WindowHandle : IWin32Window
    {
        private readonly IntPtr _handle;
        public Win32WindowHandle(IntPtr handle) { _handle = handle; }
        public IntPtr Handle { get { return _handle; } }
    }
}
