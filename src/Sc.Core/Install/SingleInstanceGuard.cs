using System;
using System.Text;
using System.Threading;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// Issue #21：安装器单实例互斥（纯逻辑 + 命名 Mutex 封装，net40）。
    /// 同名 Mutex 跨进程生效：第二个实例取不到锁即"已有安装进行中"。
    /// 名称由产品标识确定性派生（FNV-1a 哈希），stub 端可内联同算法而无需引用本程序集。
    /// </summary>
    public static class SingleInstanceGuard
    {
        /// <summary>由产品标识（如 setup.exe 绝对路径 / AppName+Version）生成稳定的全局 Mutex 名。</summary>
        public static string NameForProduct(string productKey)
        {
            return "Local\\SetupCraft_Install_" + StableHash8(productKey);
        }

        /// <summary>FNV-1a 32-bit 确定性哈希（8 位十六进制），供互斥名与续装 journal 文件名共用。</summary>
        public static string StableHash8(string key)
        {
            key = key ?? string.Empty;
            unchecked
            {
                uint hash = 2166136261;
                for (int i = 0; i < key.Length; i++)
                {
                    hash ^= key[i];
                    hash *= 16777619;
                }
                return hash.ToString("x8", System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        /// <summary>
        /// 尝试获取命名 Mutex。返回非 null 表示获得锁（调用方须持有并在结束时 ReleaseMutex+Dispose）；
        /// 返回 null 表示同名锁已被另一个实例持有。
        /// AbandonedMutexException 视为"获得"（前一个实例崩溃留下，当前实例接管）。
        /// </summary>
        public static Mutex TryAcquire(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Mutex m = null;
            try
            {
                m = new Mutex(false, name);
                bool acquired = false;
                try { acquired = m.WaitOne(0, false); }
                catch (AbandonedMutexException) { acquired = true; }
                if (acquired) return m;
                m.Dispose();
                return null;
            }
            catch (Exception)
            {
                if (m != null) m.Dispose();
                // 无法创建/查询 Mutex（如受限环境）不应阻断安装：fail-open。
                return null;
            }
        }

        /// <summary>释放并销毁由 TryAcquire 获得的 Mutex（幂等安全：null 直接返回）。</summary>
        public static void Release(Mutex m)
        {
            if (m == null) return;
            try { m.ReleaseMutex(); }
            catch (Exception) { /* 未持有或非本线程持有时忽略 */ }
            try { m.Dispose(); }
            catch (Exception) { }
        }
    }
}
