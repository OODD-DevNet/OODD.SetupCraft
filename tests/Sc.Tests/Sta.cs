using System;
using System.Threading;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 在 STA 线程上执行委托并回传异常。WPF 控件构造要求 STA，xunit 默认 MTA。
    /// 每次新建线程并在结束后 Join 退出，不阻塞测试进程退出。
    /// ScStyles 用 [ThreadStatic] 缓存，故不同 STA 线程各自持有独立样式实例，互不串扰。
    /// </summary>
    internal static class Sta
    {
        public static void Run(Action action)
        {
            Exception captured = null;
            Thread t = new Thread(delegate()
            {
                try { action(); }
                catch (Exception ex) { captured = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (captured != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captured).Throw();
        }
    }
}
