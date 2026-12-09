using SetupCraft.Core.Install;

namespace SetupCraft.Install
{
    /// <summary>
    /// 执行器注册中心：一次性把所有平台动作执行器注入 TransactionRunner。
    /// Studio / Launcher / 测试共用这一处，避免漏注册某个动作导致"缺少执行器"而回滚。
    /// </summary>
    public static class ExecutorRegistry
    {
        public static void RegisterAll(TransactionRunner runner)
        {
            // 文件/目录
            runner.Register(new EnsureDirExecutor());
            runner.Register(new RemoveDirIfEmptyExecutor());
            runner.Register(new CopyFilesExecutor());
            runner.Register(new ExtractFilesExecutor());
            runner.Register(new DeleteFilesExecutor());
            runner.Register(new WriteConfigExecutor());
            // 平台
            runner.Register(new WriteRegistryExecutor());
            runner.Register(new DeleteRegistryValueExecutor());
            runner.Register(new CreateShortcutExecutor());
            runner.Register(new DeleteShortcutExecutor());
            runner.Register(new SetEnvVarExecutor());
            runner.Register(new RestoreEnvVarExecutor());
            runner.Register(new RegisterUninstallExecutor());
            runner.Register(new UnregisterUninstallExecutor());
            runner.Register(new RegisterServiceExecutor());
            runner.Register(new UnregisterServiceExecutor());
            runner.Register(new FileAssociationExecutor());
            runner.Register(new RemoveFileAssociationExecutor());
            // Run 及补偿命令（PlanCompiler 生成的回滚动作 ActionId 同为 Run）
            runner.Register(new RunExecutor());
        }
    }
}
