using System;
using System.IO;
using System.Text;
using SetupCraft.Core.Context;
using SetupCraft.Core.Install;
using SetupCraft.Core.Plan;

namespace SetupCraft.Install
{
    /// <summary>
    /// 安装会话编排（InstallPlan → 执行 → 进度 → 卸载清单）。
    /// 把 TransactionRunner 的进度事件写到 IScPageContext.Progress（进度页/状态条的通用契约），
    /// 并在提交成功后把 UninstallManifest 写到安装目录（uninstall.exe 的逆动作来源）。
    /// 宿主（Launcher）与测试共用同一编排，保证"进度显示"与"实际执行"同源。
    /// </summary>
    public sealed class InstallSession
    {
        private readonly TransactionRunner _runner;
        private readonly string _manifestPath;
        private readonly IHookExecutor _hookExecutor;
        private readonly string _scriptsJsonPath;

        public InstallSession() : this(new TransactionRunner(), null, null) { }

        /// <param name="runner">已注册执行器的事务运行器。</param>
        /// <param name="uninstallManifestDir">卸载清单写入目录；null=不写清单。</param>
        /// <param name="hookExecutor">钩子执行器；null=用 RunHookExecutor（真实跑命令）。</param>
        public InstallSession(TransactionRunner runner, string uninstallManifestDir, IHookExecutor hookExecutor)
            : this(runner, uninstallManifestDir, hookExecutor, null) { }

        /// <summary>
        /// L3：四参重载——scriptsJsonPath 为工作目录的 SCRIPTS.json，提交成功后复制到安装目录持久化，
        /// 供卸载器执行 on_before_uninstall/on_after_uninstall（临时工作目录在卸载时已不存在）。
        /// </summary>
        public InstallSession(TransactionRunner runner, string uninstallManifestDir, IHookExecutor hookExecutor,
            string scriptsJsonPath)
        {
            _runner = runner ?? new TransactionRunner();
            _hookExecutor = hookExecutor ?? new RunHookExecutor();
            _manifestPath = string.IsNullOrEmpty(uninstallManifestDir)
                ? null : Path.Combine(uninstallManifestDir, "setupcraft-uninstall.json");
            _scriptsJsonPath = scriptsJsonPath;
        }

        /// <summary>保留旧两参重载（默认真实钩子执行器）。</summary>
        public InstallSession(TransactionRunner runner, string uninstallManifestDir)
            : this(runner, uninstallManifestDir, null) { }

        /// <summary>安装目录内持久化的脚本文件名（卸载器读取，卸载成功后清理）。</summary>
        public const string ScriptsFileName = "SCRIPTS.json";

        public void RegisterExecutors() { ExecutorRegistry.RegisterAll(_runner); }

        /// <summary>
        /// 执行安装：进度写回 pageContext.Progress（0~1）；提交后写卸载清单。
        /// </summary>
        public InstallOutcome Run(InstallPlan plan, InstallContext ctx, ScPageContext pageContext, string journalPath)
        {
            return RunCore(plan, ctx, pageContext, journalPath, null, null);
        }

        /// <summary>
        /// Issue #37：断点续装重载。resumeState 为上次 Journal.Inspect 得到的未提交状态（含已完成幂等键）；
        /// 传入时以追加模式恢复 Journal 并跳过已完成动作，null 时全新安装。
        /// </summary>
        public InstallOutcome Run(InstallPlan plan, InstallContext ctx, ScPageContext pageContext,
            string journalPath, Journal.JournalState resumeState)
        {
            return RunCore(plan, ctx, pageContext, journalPath, resumeState, null);
        }

        /// <summary>
        /// v2.0 组件级增量：执行 plan 用增量计划，但卸载清单必须用"完整目标 plan"生成——
        /// 否则未变组件的文件不进卸载清单，卸载时删不干净。
        /// </summary>
        public InstallOutcome Run(InstallPlan plan, InstallContext ctx, ScPageContext pageContext,
            string journalPath, Journal.JournalState resumeState, InstallPlan uninstallPlan)
        {
            return RunCore(plan, ctx, pageContext, journalPath, resumeState, uninstallPlan);
        }

        private InstallOutcome RunCore(InstallPlan plan, InstallContext ctx, ScPageContext pageContext,
            string journalPath, Journal.JournalState resumeState, InstallPlan uninstallPlan)
        {
            _runner.OnHookExecutor(_hookExecutor);
            if (_manifestPath != null)
            {
                InstallPlan manifestSource = uninstallPlan ?? plan;
                _runner.OnCommitted(delegate(InstallPlan p, InstallContext c)
                {
                    UninstallManifest m = UninstallManifest.FromPlan(manifestSource, c);
                    string dir = Path.GetDirectoryName(_manifestPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(_manifestPath, m.ToJson(), new UTF8Encoding(false));
                    // L3：把工作目录的 SCRIPTS.json 复制到安装目录持久化，供卸载器跑卸载期 Lua 钩子。
                    // 失败只吞（脚本缺失/权限不足不影响安装；无脚本工程本就没有该文件）。
                    if (!string.IsNullOrEmpty(_scriptsJsonPath) && File.Exists(_scriptsJsonPath))
                    {
                        try { File.Copy(_scriptsJsonPath, Path.Combine(dir, ScriptsFileName), true); }
                        catch { }
                    }
                    // v2.2 双轨卸载：同时物化 uninstall.bat + 真实落盘文件清单，
                    // 杀软删除/隔离 uninstall.exe 时用户仍能应急卸载（失败只吞，不影响安装结果）。
                    EmergencyUninstall.Write(m, c, dir);
                });
            }

            if (pageContext != null)
                _runner.OnProgress(delegate(InstallProgress p)
                {
                    // 详细进度（动作 Id / 阶段）一并回传，驱动进度页"正在执行 X"文案
                    pageContext.SetProgress(p.Ratio, p.ActionId, p.Phase);
                });

            using (Journal j = new Journal(journalPath))
            {
                if (resumeState != null)
                {
                    j.Resume(); // 追加模式恢复 HMAC 链与序号，不覆盖历史
                    return _runner.ExecuteResumable(plan, j, ctx, resumeState);
                }
                return _runner.Execute(plan, j, ctx);
            }
        }
    }
}
