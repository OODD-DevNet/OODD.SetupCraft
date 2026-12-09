using System;
using System.Windows;
using SetupCraft.Studio.Shell;

namespace SetupCraft.Studio
{
    /// <summary>SetupCraft Studio 入口（免安装绿色版：解压即用，不写注册表）。</summary>
    public static class App
    {
        [STAThread]
        public static void Main()
        {
            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow main = new MainWindow();
            app.MainWindow = main;
            app.Run(main);
        }
    }
}
