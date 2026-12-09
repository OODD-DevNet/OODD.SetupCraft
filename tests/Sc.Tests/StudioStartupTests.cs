using System;
using SetupCraft.Studio.Shell;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 启动回归：MainWindow 构造时先建所有面板（含后加的 ScriptPanel），此时 Project 尚未装载；
    /// 面板必须对 null Project 安全，否则 Studio 一启动就 NRE 崩溃。
    /// </summary>
    public class StudioStartupTests
    {
        [Fact]
        public void MainWindow_Constructs_WithAllPanels_BeforeProjectLoad()
        {
            Sta.Run(delegate
            {
                MainWindow win = new MainWindow();
                Assert.NotNull(win);
                Assert.NotNull(win.Content);
                // 构造成功即证明所有面板（页面流/安装动作/组件/打包文件/生命周期/页面钩子/Lua脚本/多语言/工程设置）
                // 在 _vm.Project == null 的时刻都没有抛异常。
            });
        }
    }
}
