using System;
using System.Threading;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// Issue #45：协作式安装取消令牌（线程安全，net40）。
    /// UI 线程调用 RequestCancel，事务执行器在安全点（动作边界）轮询 IsCancellationRequested。
    /// 取消是协作式的：只在当前动作完成后生效，不会在动作中途硬中断（避免半写入）。
    /// </summary>
    public sealed class InstallCancellationToken
    {
        private int _requested; // 0=未取消，1=已请求

        public bool IsCancellationRequested { get { return Interlocked.CompareExchange(ref _requested, 0, 0) != 0; } }

        /// <summary>请求取消。幂等：重复调用无副作用（防 UI 重复点击触发二次回滚）。</summary>
        public void RequestCancel() { Interlocked.Exchange(ref _requested, 1); }

        /// <summary>重置为未取消（重新开始一次安装时调用）。</summary>
        public void Reset() { Interlocked.Exchange(ref _requested, 0); }
    }
}
