using System.Collections.Generic;

namespace SetupCraft.Studio.Project
{
    /// <summary>
    /// 外部依赖声明（Issue #39）：VC++ Redist / DirectX 等需先于主安装部署的第三方运行库。
    /// 语义：when 条件为真（即"缺失"）时，执行 installCommand；成功码白名单判定，失败终止主安装。
    /// 构建期把依赖包相对路径纳入 PAYLOAD；安装期转成 BeforeInstall 的 run 动作（放动作列表最前）。
    /// 纯数据，net40 / C#5。
    /// </summary>
    public sealed class Prerequisite
    {
        /// <summary>唯一 Id（如 vc-redist-2022）。</summary>
        public string Id { get; set; }
        /// <summary>显示名（失败提示用）。</summary>
        public string Name { get; set; }
        /// <summary>
        /// 缺失判定条件（PlanCondition 表达式）：为 true 表示"依赖缺失，需要安装"。
        /// 用受支持语法（见 PlanCondition）：如 VcRedistInstalled != true 或 osIs('windows') &amp;&amp; archIs('x64')。
        /// 留空=总是尝试安装。检测由驱动该变量的前置探测动作/页面脚本完成。
        /// </summary>
        public string When { get; set; }
        /// <summary>依赖包在 PAYLOAD 中的相对路径（如 redist\vc_redist.x64.exe）。空=外链命令，不纳入载荷。</summary>
        public string PayloadPath { get; set; }
        /// <summary>静默安装命令行（可含 {InstallDir}/{PayloadDir} 占位符）。</summary>
        public string InstallCommand { get; set; }
        /// <summary>成功退出码白名单（默认 0；可含 3010=需重启）。</summary>
        public string SuccessCodes { get; set; }
        /// <summary>安装成功是否需要重启（供完成页提示，沿用 #22 的 3010 语义）。</summary>
        public bool RequiresRestart { get; set; }

        public Prerequisite()
        {
            Id = string.Empty; Name = string.Empty; When = string.Empty;
            PayloadPath = string.Empty; InstallCommand = string.Empty;
            SuccessCodes = "0,3010"; RequiresRestart = false;
        }
    }
}
