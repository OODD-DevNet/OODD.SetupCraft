using System;
using System.Collections.Generic;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// 能力库：把 17 个安装动作（IActionExecutor）以"按钮可绑定的声明式能力"形式暴露。
    /// 零 UI 依赖、零代码执行；Lua 另由 Sc.Scripting 独立提供（见 docs/能力库与Lua安全评估-20261119.md）。
    /// Kind 字面量与 Studio.ActionKinds / Core.ActionIds.TryMapStudioKind 保持一致。
    ///
    /// 显示≠安装（O41）：按钮点击只把能力动作写入上下文的 pending 队列变量（__capability:*），
    /// 真正的副作用由安装阶段 SetupRuntime 统一并入 InstallPlan 执行——设计态点击零副作用。
    /// </summary>
    public sealed class CapabilityInfo
    {
        public string Kind { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        /// <summary>副作用级别：none=纯界面；low/medium/high=安装期按此分级提示。</summary>
        public string Risk { get; set; }
    }

    public static class CapabilityCatalog
    {
        private static readonly CapabilityInfo[] _all = new CapabilityInfo[]
        {
            New("copyFiles", "复制文件", "把载荷/目录复制到目标位置", "high"),
            New("extractFiles", "释放载荷", "从安装包释放打包文件到目标目录", "high"),
            New("ensureDir", "创建目录", "确保目标目录存在", "low"),
            New("writeConfig", "写配置文件", "写文本内容到指定配置文件", "medium"),
            New("deleteFiles", "删除文件", "删除指定文件（精确回滚清单）", "high"),
            New("writeRegistry", "写注册表值", "写入注册表键/值", "medium"),
            New("createShortcut", "创建快捷方式", "创建桌面/菜单 .lnk", "low"),
            New("setEnvVar", "设置环境变量", "设置用户/系统环境变量", "medium"),
            New("fileAssociation", "文件关联", "登记文件扩展名关联偏好", "medium"),
            New("registerService", "注册服务", "用 sc.exe 创建系统服务", "high"),
            New("registerUninstall", "注册卸载项", "写入添加/删除程序登记", "medium"),
            New("run", "运行命令", "执行一条外部命令（提权敏感）", "high"),
            New("deleteRegistryValue", "删除注册表值", "删除指定注册表值", "medium"),
            New("deleteShortcut", "删除快捷方式", "删除指定 .lnk", "low"),
            New("restoreEnvVar", "恢复环境变量", "恢复/删除环境变量（多为回滚用）", "medium"),
            New("unregisterService", "注销服务", "用 sc.exe 删除服务", "high"),
            New("unregisterUninstall", "注销卸载项", "删除添加/删除程序登记", "medium")
        };

        private static CapabilityInfo New(string kind, string name, string desc, string risk)
        {
            return new CapabilityInfo { Kind = kind, Name = name, Description = desc, Risk = risk };
        }

        public static CapabilityInfo[] All() { return _all; }

        public static int Count { get { return _all.Length; } }

        public static CapabilityInfo Find(string kind)
        {
            foreach (CapabilityInfo c in _all)
                if (string.Equals(c.Kind, kind, StringComparison.OrdinalIgnoreCase)) return c;
            return null;
        }

        public static string DisplayName(string kind)
        {
            CapabilityInfo c = Find(kind);
            return c == null ? kind : (c.Name + "（" + c.Kind + "）");
        }

        /// <summary>上下文 pending 队列变量名前缀：第 n 个待执行能力动作。</summary>
        public const string PendingVarPrefix = "__capability:";
    }
}
