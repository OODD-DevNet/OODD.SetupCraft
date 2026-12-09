using System;
using System.Collections.Generic;
using SetupCraft.Core.Plan;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// 动作执行结果。Success=false 表示失败；Message 供日志/回滚原因。
    /// Error 可恢复标志决定是否触发回滚（权限拒绝等仍触发回滚）。
    /// </summary>
    public sealed class ActionResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public ActionResult(bool ok, string msg) { Success = ok; Message = msg ?? string.Empty; }
        public static ActionResult Ok(string msg) { return new ActionResult(true, msg); }
        public static ActionResult Fail(string msg) { return new ActionResult(false, msg); }
    }

    /// <summary>
    /// 动作执行器接口（对应文档的 IInstallAction，net40 同步版）。
    /// 核心层只认这个接口；文件/注册表/快捷方式等平台实现在外部程序集注入。
    /// </summary>
    public interface IActionExecutor
    {
        string ActionId { get; }
        ActionResult Execute(PlanAction action, InstallContext ctx);
    }

    /// <summary>执行结果汇总。</summary>
    public sealed class InstallOutcome
    {
        public bool Success { get; set; }
        public string State { get; set; } // Executing/Committed/RolledBack/Failed
        public string Error { get; set; }
        public List<string> Log { get; set; }

        // Issue #26：静默退出码语义标志（默认 false，零破坏既有构造/调用）。
        public bool Cancelled { get; set; }
        public bool RestartRequired { get; set; }
        public bool AnotherInstallRunning { get; set; }

        // v1.3.4 多依赖重启协调：要求重启的来源计数与动作 Id 清单（默认空，旧调用零回归）。
        public int RestartCount { get; set; }
        public List<string> RestartReasons { get; set; }

        // Issue #12：细分排障错误码（见 InstallErrorCodes），0=无错误。
        public int ErrorCode { get; set; }

        public InstallOutcome() { Log = new List<string>(); RestartReasons = new List<string>(); }

        /// <summary>Issue #26：把安装结果映射为 msi 风格退出码（纯逻辑）。</summary>
        public int ToExitCode()
        {
            return ExitCodes.Resolve(Success, Cancelled, AnotherInstallRunning, RestartRequired);
        }
    }

    /// <summary>
    /// 事务执行器（§7.2 状态机，net40 同步版）。
    /// Prepared → Executing（每步 Intent/Done）→ Committed；失败 → RollingBack（逆序执行 rollback）→ RolledBack。
    /// 回滚也失败 → Failed 并保留 Journal 供人工恢复。
    /// 执行器按 ActionId 从注册表查找；缺失执行器视为失败并触发回滚（防半安装）。
    /// </summary>
    public sealed class TransactionRunner
    {
        private readonly Dictionary<string, IActionExecutor> _executors;
        private Action<InstallProgress> _progress;
        private InstallCancellationToken _cancellation;

        /// <summary>Issue #45：注入协作式取消令牌；null=不可取消（零行为变更）。</summary>
        public void AttachCancellation(InstallCancellationToken token) { _cancellation = token; }

        public TransactionRunner()
        {
            _executors = new Dictionary<string, IActionExecutor>(StringComparer.OrdinalIgnoreCase);
        }

        public void Register(IActionExecutor executor)
        {
            if (executor == null) throw new ArgumentNullException("executor");
            _executors[executor.ActionId] = executor;
        }

        public void OnProgress(Action<InstallProgress> cb) { _progress = cb; }
        /// <summary>查询已注册的执行器（卸载器复用安装执行器表）。</summary>
        public bool TryGetExecutor(string actionId, out IActionExecutor executor)
        { return _executors.TryGetValue(actionId, out executor); }
        private Action<InstallPlan, InstallContext> _committed;
        /// <summary>提交成功回调：宿主可据此写卸载清单（uninstall.exe 的逆动作来源）。</summary>
        public void OnCommitted(Action<InstallPlan, InstallContext> cb) { _committed = cb; }

        // ---- 宿主级生命周期回调（观察用，与工程可配置钩子并存）----
        private IHookExecutor _hookExecutor;
        private Action<PlanAction> _beforeStep;
        private Action<PlanAction, ActionResult> _afterStep;
        private Action<PlanAction, string> _failure;
        private Action _rollbackBegin;
        private Action<bool> _rollbackEnd;

        /// <summary>注入钩子执行器（工程可配置钩子的真实执行方；null=钩子跳过）。</summary>
        public void OnHookExecutor(IHookExecutor executor) { _hookExecutor = executor; }
        public void OnBeforeStep(Action<PlanAction> cb) { _beforeStep = cb; }
        public void OnAfterStep(Action<PlanAction, ActionResult> cb) { _afterStep = cb; }
        public void OnFailure(Action<PlanAction, string> cb) { _failure = cb; }
        public void OnRollbackBegin(Action cb) { _rollbackBegin = cb; }
        public void OnRollbackEnd(Action<bool> cb) { _rollbackEnd = cb; }

        public InstallOutcome Execute(InstallPlan plan, Journal journal, InstallContext ctx)
        {
            journal.Open();
            return ExecuteCore(plan, journal, ctx, null);
        }

        /// <summary>
        /// 崩溃续装：用已存在的 Journal（须先 Inspect 校验且未 COMMIT）恢复执行。
        /// 已 DONE 的幂等键对应动作被跳过；跳过的动作不进入 done 列表（避免失败时重复回滚）。
        /// 前置：调用方已用 journal.Resume() 打开（追加模式，链已恢复）。
        /// </summary>
        public InstallOutcome ExecuteResumable(InstallPlan plan, Journal journal, InstallContext ctx, Journal.JournalState state)
        {
            return ExecuteCore(plan, journal, ctx, state == null ? null : state.CompletedKeys);
        }

        private InstallOutcome ExecuteCore(InstallPlan plan, Journal journal, InstallContext ctx, HashSet<string> skipKeys)
        {
            InstallOutcome outcome = new InstallOutcome();
            if (plan == null) throw new ArgumentNullException("plan");
            if (journal == null) throw new ArgumentNullException("journal");
            if (ctx == null) throw new ArgumentNullException("ctx");

            List<PlanAction> done = new List<PlanAction>();

            // 时机 1：安装前钩子。失败且不可忽略 => 中止安装（尚未执行任何动作，无需回滚）
            string hookError;
            if (!FireHooks(plan, HookPoints.BeforeInstall, ctx, null, outcome, out hookError, journal, skipKeys))
            {
                outcome.Error = "安装前钩子失败：" + hookError;
                outcome.ErrorCode = InstallErrorCodes.BeforeHookFailed;
                outcome.State = "Failed";
                return outcome;
            }

            for (int i = 0; i < plan.Actions.Count; i++)
            {
                // Issue #45：协作式取消安全点——当前动作已完成、下一步开始前检查。
                // 取消后停止后续动作并回滚已执行部分（若已全部完成则 i==Count，循环不进入，正常提交）。
                if (_cancellation != null && _cancellation.IsCancellationRequested)
                {
                    outcome.Cancelled = true;
                    outcome.ErrorCode = InstallErrorCodes.UserCancelled;
                    outcome.Error = "用户取消安装";
                    outcome.Log.Add("[取消] 用户请求取消，停止后续动作并回滚");
                    return RollBack(plan, journal, done, ctx, outcome);
                }
                PlanAction a = plan.Actions[i];
                // 续装：已完成步骤直接跳过（幂等键命中），不重复执行也不进回滚列表
                if (skipKeys != null && skipKeys.Contains(a.IdempotencyKey))
                {
                    outcome.Log.Add(a.Id + " [续装跳过：已完成]");
                    Report(i + 1, plan.Actions.Count, a.Id, "跳过");
                    continue;
                }
                Report(i + 1, plan.Actions.Count, a.Id, "执行中");
                if (_beforeStep != null) _beforeStep(a);
                // 时机 2：每步前钩子（ActionFilter 匹配动作 Id）
                if (!FireHooks(plan, HookPoints.BeforeStep, ctx, a.Id, outcome, out hookError, journal, skipKeys))
                {
                    journal.Fail(a.Id, a.IdempotencyKey, hookError);
                    outcome.Error = "动作 " + a.Id + " 前置钩子失败：" + hookError;
                    outcome.ErrorCode = InstallErrorCodes.BeforeStepHookFailed;
                    FireFailure(plan, a, outcome.Error, ctx, outcome, journal, skipKeys);
                    return RollBack(plan, journal, done, ctx, outcome);
                }
                journal.Intent(a.Id, a.IdempotencyKey);

                IActionExecutor exec;
                if (!_executors.TryGetValue(a.Action, out exec))
                {
                    string reason = "缺少执行器：" + a.Action;
                    journal.Fail(a.Id, a.IdempotencyKey, reason);
                    outcome.Error = reason;
                    outcome.ErrorCode = InstallErrorCodes.MissingExecutor;
                    FireFailure(plan, a, reason, ctx, outcome, journal, skipKeys);
                    return RollBack(plan, journal, done, ctx, outcome);
                }

                ActionResult r;
                try { r = exec.Execute(a, ctx); }
                catch (Exception ex) { r = ActionResult.Fail("异常：" + ex.Message); }

                if (!r.Success)
                {
                    journal.Fail(a.Id, a.IdempotencyKey, r.Message);
                    outcome.Error = "动作 " + a.Id + " 失败：" + r.Message;
                    outcome.ErrorCode = InstallErrorCodes.ActionFailed;
                    FireFailure(plan, a, outcome.Error, ctx, outcome, journal, skipKeys);
                    return RollBack(plan, journal, done, ctx, outcome);
                }
                if (_afterStep != null) _afterStep(a, r);
                // 时机 3：每步后钩子
                if (!FireHooks(plan, HookPoints.AfterStep, ctx, a.Id, outcome, out hookError, journal, skipKeys))
                {
                    journal.Fail(a.Id, a.IdempotencyKey, hookError);
                    outcome.Error = "动作 " + a.Id + " 后置钩子失败：" + hookError;
                    outcome.ErrorCode = InstallErrorCodes.AfterStepHookFailed;
                    FireFailure(plan, a, outcome.Error, ctx, outcome, journal, skipKeys);
                    return RollBack(plan, journal, done, ctx, outcome);
                }
                journal.Done(a.Id, a.IdempotencyKey);
                outcome.Log.Add(a.Id + " " + r.Message);
                done.Add(a);
            }

            journal.Commit();
            outcome.Success = true;
            outcome.State = "Committed";
            // Issue #26：run 动作以 3010 成功时会在 ctx 写 __restartRequired，映射为退出码 3010。
            // v1.3.4：顺带读回计数与来源清单，供"多个依赖分别要求重启"可观测。
            string restartFlag = ctx.Get("__restartRequired", null);
            if (string.Equals(restartFlag, "true", StringComparison.OrdinalIgnoreCase))
            {
                outcome.RestartRequired = true;
                int count;
                if (int.TryParse(ctx.Get("__restartCount", "0"), out count)) outcome.RestartCount = count;
                string reasons = ctx.Get("__restartReasons", null);
                if (!string.IsNullOrEmpty(reasons))
                    foreach (string id in reasons.Split(';'))
                        if (!string.IsNullOrEmpty(id)) outcome.RestartReasons.Add(id);
            }
            if (_committed != null)
            {
                try { _committed(plan, ctx); }
                catch { /* 卸载清单写入失败不回滚已提交的安装 */ }
            }
            // 时机 4：安装后钩子。已提交，失败只记警告不回滚（无法撤销已完成安装）
            string afterError;
            if (!FireHooks(plan, HookPoints.AfterInstall, ctx, null, outcome, out afterError))
                outcome.Log.Add("警告：安装后钩子失败：" + afterError);
            Report(plan.Actions.Count, plan.Actions.Count, "", "完成");
            return outcome;
        }

        private InstallOutcome RollBack(InstallPlan plan, Journal journal, List<PlanAction> done, InstallContext ctx, InstallOutcome outcome)
        {
            if (_rollbackBegin != null) _rollbackBegin();
            string hookError;
            // 时机 5：回滚前钩子（失败只记日志，不阻断回滚——回滚必须完成）
            FireHooks(plan, HookPoints.BeforeRollback, ctx, null, outcome, out hookError, journal, null);

            bool allOk = true;
            for (int i = done.Count - 1; i >= 0; i--)
            {
                PlanAction a = done[i];
                if (a.Rollback == null) continue;
                IActionExecutor exec;
                if (!_executors.TryGetValue(a.Rollback.Action, out exec))
                {
                    journal.Rollback(a.Id, a.IdempotencyKey, "缺少逆动作执行器：" + a.Rollback.Action);
                    allOk = false;
                    continue;
                }
                ActionResult r;
                try { r = exec.Execute(a.Rollback, ctx); }
                catch (Exception ex) { r = ActionResult.Fail("异常：" + ex.Message); }
                journal.Rollback(a.Id, a.IdempotencyKey, r.Success ? "ok" : r.Message);
                if (!r.Success) allOk = false;
                outcome.Log.Add("回滚 " + a.Id + " " + r.Message);
            }
            // 时机 6：回滚后钩子
            FireHooks(plan, HookPoints.AfterRollback, ctx, null, outcome, out hookError, journal, null);
            if (_rollbackEnd != null) _rollbackEnd(allOk);
            outcome.State = allOk ? "RolledBack" : "Failed";
            outcome.Success = false;
            if (!allOk)
            {
                outcome.ErrorCode = InstallErrorCodes.RollbackIncomplete;
                outcome.Error = (outcome.Error ?? "") + "（回滚不完整，Journal 保留：" + journal.Path + "）";
            }
            return outcome;
        }

        /// <summary>
        /// 触发某时机的工程钩子。返回 false 表示有不可忽略的钩子失败。
        /// 无注入执行器时钩子被跳过（记日志），保证 Core 零外部依赖。
        /// </summary>
        private bool FireHooks(InstallPlan plan, string point, InstallContext ctx, string actionId,
            InstallOutcome outcome, out string error, Journal journal = null, HashSet<string> skipKeys = null)
        {
            error = string.Empty;
            if (plan == null || plan.Hooks == null) return true;
            bool allOk = true;
            foreach (PlanHook h in plan.Hooks)
            {
                if (!string.Equals(h.Point, point, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(h.ActionFilter) &&
                    !string.Equals(h.ActionFilter, actionId, StringComparison.Ordinal)) continue;

                // 钩子幂等键与动作命名空间隔离；续装时跳过已 DONE 的钩子
                string key = "hook:" + point + ":" + h.Id +
                    (string.IsNullOrEmpty(h.ActionFilter) ? "" : ":" + h.ActionFilter);
                if (skipKeys != null && skipKeys.Contains(key))
                {
                    outcome.Log.Add("钩子 " + h.Id + " [" + point + "] [续装跳过：已完成]");
                    continue;
                }
                if (_hookExecutor == null)
                {
                    outcome.Log.Add("钩子 " + h.Id + " [" + point + "] 跳过（无钩子执行器）");
                    continue;
                }
                if (journal != null) journal.Intent("hook:" + h.Id, key);
                HookResult r;
                try { r = _hookExecutor.Execute(h, ctx); }
                catch (Exception ex) { r = new HookResult(false, "异常：" + ex.Message); }
                if (r.Success)
                {
                    outcome.Log.Add("钩子 " + h.Id + " [" + point + "] " + r.Message);
                    if (journal != null) journal.Done("hook:" + h.Id, key);
                }
                else
                {
                    outcome.Log.Add("钩子 " + h.Id + " [" + point + "] 失败：" + r.Message);
                    if (journal != null) journal.Fail("hook:" + h.Id, key, r.Message);
                    if (!h.ContinueOnError) { allOk = false; error = h.Id + "：" + r.Message; }
                }
            }
            return allOk;
        }

        /// <summary>动作失败：触发 onFailure 钩子 + 宿主失败回调（均为观察/补偿，不改变回滚决策）。</summary>
        private void FireFailure(InstallPlan plan, PlanAction action, string reason, InstallContext ctx,
            InstallOutcome outcome, Journal journal = null, HashSet<string> skipKeys = null)
        {
            if (_failure != null) _failure(action, reason);
            string ignored;
            FireHooks(plan, HookPoints.OnFailure, ctx, action == null ? null : action.Id, outcome,
                out ignored, journal, skipKeys);
        }

        private void Report(int current, int total, string id, string phase)
        {
            if (_progress == null) return;
            _progress(new InstallProgress
            {
                Current = current,
                Total = total,
                ActionId = id,
                Phase = phase,
                Ratio = total == 0 ? 0 : (double)current / total
            });
        }
    }

    public sealed class InstallProgress
    {
        public int Current { get; set; }
        public int Total { get; set; }
        public string ActionId { get; set; }
        public string Phase { get; set; }
        public double Ratio { get; set; }
    }
}
