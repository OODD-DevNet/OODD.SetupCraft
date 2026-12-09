using System;
using System.Text;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// Issue #26：静默安装退出码规范（msi 风格，便于 CI 判断）。
    /// 0 成功 / 3010 需重启 / 1602 用户取消 / 1618 另一安装进行中 / 1603 通用失败。
    /// </summary>
    public static class ExitCodes
    {
        public const int Success = 0;
        public const int RestartRequired = 3010;
        public const int UserCancelled = 1602;
        public const int AnotherInstallRunning = 1618;
        public const int GenericFailure = 1603;

        /// <summary>把安装结果 + 是否需重启映射到退出码。纯逻辑。</summary>
        public static int Resolve(bool success, bool cancelled, bool anotherRunning, bool restartRequired)
        {
            if (anotherRunning) return AnotherInstallRunning;
            if (cancelled) return UserCancelled;
            if (!success) return GenericFailure;
            return restartRequired ? RestartRequired : Success;
        }

        public static string Describe(int code)
        {
            if (code == Success) return "成功";
            if (code == RestartRequired) return "成功但需重启";
            if (code == UserCancelled) return "用户取消";
            if (code == AnotherInstallRunning) return "另一安装正在进行";
            if (code == GenericFailure) return "安装失败";
            return "未知错误码 " + code;
        }
    }

    /// <summary>
    /// Issue #12：统一安装日志行格式 `[时间][级别][步骤Id][错误码] 消息`。
    /// 纯格式化（时间由调用方传入，便于确定性单测），不写文件。net40 / C#5。
    /// </summary>
    public static class InstallLogFormat
    {
        public const string Info = "INFO";
        public const string Warn = "WARN";
        public const string Error = "ERROR";

        public static string Line(string timestamp, string level, string stepId, int? errorCode, string message)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append('[').Append(timestamp).Append(']');
            sb.Append('[').Append(level).Append(']');
            sb.Append('[').Append(string.IsNullOrEmpty(stepId) ? "-" : stepId).Append(']');
            sb.Append('[').Append(errorCode.HasValue ? errorCode.Value.ToString(
                System.Globalization.CultureInfo.InvariantCulture) : "-").Append(']');
            sb.Append(' ').Append(message ?? string.Empty);
            return sb.ToString();
        }
    }

    /// <summary>
    /// Issue #12：稳定排障错误码（与进程退出码 ExitCodes 区分：这是日志里的细分原因码）。
    /// 1000 段=事务执行器；1100 段=宿主门禁；1200 段=启动/卸载。文档"错误码对照表"以此为准。
    /// </summary>
    public static class InstallErrorCodes
    {
        public const int None = 0;
        public const int BeforeHookFailed = 1001;
        public const int BeforeStepHookFailed = 1002;
        public const int MissingExecutor = 1003;
        public const int ActionFailed = 1004;
        public const int AfterStepHookFailed = 1005;
        public const int RollbackIncomplete = 1006;
        public const int LicenseNotAccepted = 1101;
        public const int LeaveHookBlocked = 1102;
        public const int InsufficientDisk = 1103;
        public const int StartupException = 1104;
        public const int UserCancelled = 1105;
        public const int VersionBlocked = 1106;   // v1.3.1：升级策略阻止安装（降级/已装阻止）
        public const int SnapshotFailed = 1107;   // v1.3.3：修复安装无法创建旧目录快照（中止，不裸装）
        public const int UninstallManifestEmpty = 1201;
        public const int UninstallHookFailed = 1202;

        public static string Describe(int code)
        {
            if (code == None) return "无错误";
            if (code == BeforeHookFailed) return "安装前钩子失败";
            if (code == BeforeStepHookFailed) return "动作前置钩子失败";
            if (code == MissingExecutor) return "缺少动作执行器";
            if (code == ActionFailed) return "动作执行失败";
            if (code == AfterStepHookFailed) return "动作后置钩子失败";
            if (code == RollbackIncomplete) return "回滚不完整（Journal 保留供人工恢复）";
            if (code == LicenseNotAccepted) return "未接受许可协议";
            if (code == LeaveHookBlocked) return "页面离开钩子阻止安装";
            if (code == InsufficientDisk) return "目标磁盘空间不足";
            if (code == StartupException) return "安装程序启动异常";
            if (code == UserCancelled) return "用户取消安装";
            if (code == VersionBlocked) return "升级策略阻止安装（如降级或已装阻止）";
            if (code == SnapshotFailed) return "修复安装无法创建旧目录快照（已中止，未改动原安装）";
            if (code == UninstallManifestEmpty) return "卸载清单为空";
            if (code == UninstallHookFailed) return "卸载前钩子失败";
            return "未知错误码 " + code.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
