using System;
using System.Threading;
using SetupCraft.Core.Install;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>Issue #21：单实例互斥的纯逻辑与跨实例语义。</summary>
    public class SingleInstanceGuardTests
    {
        [Fact]
        public void NameForProduct_确定性且不同产品不同名()
        {
            string n1 = SingleInstanceGuard.NameForProduct(@"C:\apps\myapp\setup.exe");
            string n2 = SingleInstanceGuard.NameForProduct(@"C:\apps\myapp\setup.exe");
            string n3 = SingleInstanceGuard.NameForProduct(@"C:\apps\other\setup.exe");
            Assert.Equal(n1, n2);
            Assert.NotEqual(n1, n3);
            Assert.StartsWith("Local\\SetupCraft_Install_", n1);
            Assert.Equal(8, n1.Substring("Local\\SetupCraft_Install_".Length).Length); // FNV-1a 8 位十六进制
        }

        [Fact]
        public void TryAcquire_同名互斥_另一线程取不到()
        {
            // Mutex 是线程亲和且可重入：同一线程重复 WaitOne 会成功。
            // 单实例互斥针对的是"另一进程/线程"，故用独立线程模拟第二个实例。
            string name = "Local\\SetupCraft_Test_" + Guid.NewGuid().ToString("N");
            Mutex first = SingleInstanceGuard.TryAcquire(name);
            Assert.NotNull(first);
            try
            {
                Mutex second = null;
                Thread t = new Thread(delegate() { second = SingleInstanceGuard.TryAcquire(name); });
                t.Start();
                Assert.True(t.Join(5000), "测试线程超时");
                Assert.Null(second); // 另一线程同名互斥已被持有
            }
            finally { SingleInstanceGuard.Release(first); }
        }

        [Fact]
        public void TryAcquire_释放后同名可再次获取()
        {
            string name = "Local\\SetupCraft_Test_" + Guid.NewGuid().ToString("N");
            Mutex first = SingleInstanceGuard.TryAcquire(name);
            Assert.NotNull(first);
            SingleInstanceGuard.Release(first);

            Mutex again = SingleInstanceGuard.TryAcquire(name);
            Assert.NotNull(again);
            SingleInstanceGuard.Release(again);
        }

        [Fact]
        public void TryAcquire_空名安全返回null()
        {
            Assert.Null(SingleInstanceGuard.TryAcquire(null));
            Assert.Null(SingleInstanceGuard.TryAcquire(string.Empty));
        }

        [Fact]
        public void Release_null安全()
        {
            SingleInstanceGuard.Release(null); // 不抛
        }

        [Fact]
        public void ToExitCode_1618语义_另一安装进行中码位可用()
        {
            InstallOutcome o = new InstallOutcome();
            o.Success = true;
            o.AnotherInstallRunning = true;
            Assert.Equal(ExitCodes.AnotherInstallRunning, o.ToExitCode());
            Assert.Equal(1618, ExitCodes.AnotherInstallRunning);
            Assert.Equal("另一安装正在进行", ExitCodes.Describe(1618));
        }
    }
}
