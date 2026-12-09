using System;
using System.IO;
using System.Collections.Generic;
using SetupCraft.Core.Context;
using SetupCraft.Studio.Project;
using SetupCraft.Pack;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// Authenticode 签名基础设施：命令拼装（先组装后签名的最后一步）、无证书/无工具优雅降级、
    /// 退出码传播、验签、工程配置 JSON 往返。全部用 Fake 进程，不触碰真实 signtool/证书。
    /// </summary>
    public class SignTests
    {
        private sealed class FakeProcess : IExternalProcess
        {
            public string LastFile;
            public string LastArgs;
            public int ExitCode;
            public bool Throw;
            // v1.2.5：记录每次调用，并按序返回退出码（双签 + 自检需要区分三次调用）。
            public readonly List<string> Calls = new List<string>();
            public readonly List<int> SequentialExitCodes = new List<int>();
            private int _seq;
            public ExternalProcessResult Run(string file, string arguments)
            {
                LastFile = file;
                LastArgs = arguments;
                Calls.Add(file + " " + arguments);
                if (Throw) throw new FileNotFoundException("signtool.exe");
                int code = ExitCode;
                if (SequentialExitCodes.Count > 0)
                    code = _seq < SequentialExitCodes.Count ? SequentialExitCodes[_seq]
                                                            : SequentialExitCodes[SequentialExitCodes.Count - 1];
                _seq++;
                return new ExternalProcessResult(code, "fake output");
            }
        }

        [Fact]
        public void BuildSignArguments_IncludesFdSha256CertTimestampAndFile()
        {
            SignOptions o = new SignOptions();
            o.CertPath = "C:\\certs\\my.pfx";
            o.Password = "p@ss";
            o.TimestampUrl = "http://timestamp.digicert.com";
            string args = AuthenticodeSigner.BuildSignArguments(o, "C:\\out\\setup.exe");
            Assert.Contains("sign /fd SHA256 /a", args);
            Assert.Contains("/f \"C:\\certs\\my.pfx\"", args);
            Assert.Contains("/p \"p@ss\"", args);
            Assert.Contains("/tr \"http://timestamp.digicert.com\" /td SHA256", args);
            Assert.EndsWith("\"C:\\out\\setup.exe\"", args);

            // 验签命令
            Assert.Equal("verify /pa \"C:\\out\\setup.exe\"", AuthenticodeSigner.BuildVerifyArguments("C:\\out\\setup.exe"));
        }

        [Fact]
        public void Sign_NoCertificate_SkipsWithoutInvokingProcess()
        {
            FakeProcess proc = new FakeProcess();
            AuthenticodeSigner signer = new AuthenticodeSigner(proc);
            string tmp = Path.Combine(Path.GetTempPath(), "sc-sign-" + Guid.NewGuid().ToString("N") + ".exe");
            File.WriteAllText(tmp, "fake");
            try
            {
                SignResult r = signer.Sign(tmp, new SignOptions());
                Assert.True(r.Skipped);
                Assert.False(r.Ok);
                Assert.Null(proc.LastFile); // 未调用进程
            }
            finally { File.Delete(tmp); }
        }

        [Fact]
        public void Sign_DelegatesToProcess_AndPropagatesExitCode()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "sc-sign-" + Guid.NewGuid().ToString("N") + ".exe");
            File.WriteAllText(tmp, "fake");
            try
            {
                FakeProcess proc = new FakeProcess { ExitCode = 0 };
                SignOptions o = new SignOptions { CertPath = "c.pfx", SignToolPath = "signtool.exe" };
                SignResult ok = new AuthenticodeSigner(proc).Sign(tmp, o);
                Assert.True(ok.Ok);
                Assert.Equal("signtool.exe", proc.LastFile);
                Assert.Contains("/f \"c.pfx\"", proc.LastArgs);

                proc.ExitCode = 3;
                SignResult fail = new AuthenticodeSigner(proc).Sign(tmp, o);
                Assert.False(fail.Ok);
                Assert.False(fail.Skipped);
                Assert.Contains("退出码 3", fail.Message);
            }
            finally { File.Delete(tmp); }
        }

        [Fact]
        public void Sign_ProcessUnavailable_SkipsRatherThanThrows()
        {
            FakeProcess proc = new FakeProcess { Throw = true };
            string tmp = Path.Combine(Path.GetTempPath(), "sc-sign-" + Guid.NewGuid().ToString("N") + ".exe");
            File.WriteAllText(tmp, "fake");
            try
            {
                SignResult r = new AuthenticodeSigner(proc).Sign(tmp, new SignOptions { CertPath = "c.pfx" });
                Assert.True(r.Skipped); // signtool 未安装 → 跳过不崩
                Assert.Contains("signtool", r.Message);
            }
            finally { File.Delete(tmp); }
        }

        [Fact]
        public void Verify_PropagatesResult()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "sc-sign-" + Guid.NewGuid().ToString("N") + ".exe");
            File.WriteAllText(tmp, "fake");
            try
            {
                FakeProcess proc = new FakeProcess { ExitCode = 0 };
                Assert.True(new AuthenticodeSigner(proc).Verify(tmp, "signtool.exe").Ok);
                Assert.Equal("verify /pa \"" + tmp + "\"", proc.LastArgs);

                proc.ExitCode = 1;
                SignResult bad = new AuthenticodeSigner(proc).Verify(tmp, "signtool.exe");
                Assert.False(bad.Ok);
                Assert.Contains("验签失败", bad.Message);
            }
            finally { File.Delete(tmp); }
        }

        [Fact]
        public void SignConfig_RoundTripsThroughProjectSerializer()
        {
            StudioProject p = new StudioProject();
            p.SignCertPath = "C:\\certs\\release.pfx";
            p.SignPassword = "secret";
            p.SignTimestampUrl = "http://ts.example";
            string json = SetupCraft.Studio.Project.ProjectSerializer.Serialize(p);
            Assert.Contains("signCertPath", json);
            StudioProject q = SetupCraft.Studio.Project.ProjectSerializer.Deserialize(json);
            Assert.Equal("C:\\certs\\release.pfx", q.SignCertPath);
            Assert.Equal("secret", q.SignPassword);
            Assert.Equal("http://ts.example", q.SignTimestampUrl);

            // 旧工程无签名键 → 空字符串，零回归
            StudioProject legacy = SetupCraft.Studio.Project.ProjectSerializer.Deserialize("{\"schemaVersion\":1,\"project\":{\"appName\":\"旧\"}}");
            Assert.Equal(string.Empty, legacy.SignCertPath);
        }

        // ===== v1.2.5 签名信任链补强 =====

        [Fact]
        public void BuildSignArguments_DualSign_Sha1ThenSha256WithAppend()
        {
            SignOptions o = new SignOptions();
            o.CertPath = "c.pfx";
            o.Password = "pwd";
            o.TimestampUrl = "http://ts.example";

            string sha1 = AuthenticodeSigner.BuildSignArguments(o, "setup.exe", "SHA1", false);
            string sha256 = AuthenticodeSigner.BuildSignArguments(o, "setup.exe", "SHA256", true);

            Assert.StartsWith("sign /fd SHA1 /a", sha1);
            Assert.Contains("/td SHA1", sha1);
            Assert.DoesNotContain("/as", sha1);
            Assert.EndsWith("\"setup.exe\"", sha1);

            Assert.StartsWith("sign /fd SHA256 ", sha256);
            Assert.DoesNotContain(" /a ", sha256); // /a 与 /as 互斥：带 /a 会替换首签（真机实测）
            Assert.Contains("/td SHA256", sha256);
            Assert.Contains(" /as \"setup.exe\"", sha256); // /as 追加标志紧邻文件参数
            Assert.EndsWith("\"setup.exe\"", sha256);

            // 原重载生成的仍是单 SHA256 命令（零回归）
            Assert.Equal("sign /fd SHA256 /a /f \"c.pfx\" /p \"pwd\" /tr \"http://ts.example\" /td SHA256 \"setup.exe\"",
                         AuthenticodeSigner.BuildSignArguments(o, "setup.exe"));
        }

        [Fact]
        public void Sign_DualSign_WithSelfVerify_MakesThreeOrderedCalls()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "sc-sign-" + Guid.NewGuid().ToString("N") + ".exe");
            File.WriteAllText(tmp, "fake");
            try
            {
                FakeProcess proc = new FakeProcess();
                proc.SequentialExitCodes.Add(0); // SHA1 主签
                proc.SequentialExitCodes.Add(0); // SHA256 追加
                proc.SequentialExitCodes.Add(0); // verify /pa
                SignOptions o = new SignOptions();
                o.CertPath = "c.pfx";
                o.SignToolPath = "signtool.exe";
                o.EnableDualSign = true;
                o.VerifyAfterSign = true;

                SignResult r = new AuthenticodeSigner(proc).Sign(tmp, o);
                Assert.True(r.Ok, r.Message);
                Assert.Equal(3, proc.Calls.Count);
                Assert.Contains("/fd SHA1", proc.Calls[0]);
                Assert.DoesNotContain("/as", proc.Calls[0]);
                Assert.Contains("/fd SHA256", proc.Calls[1]);
                Assert.Contains(" /as ", proc.Calls[1]);
                Assert.DoesNotContain(" /a ", proc.Calls[1]);
                Assert.Equal("signtool.exe verify /pa \"" + tmp + "\"", proc.Calls[2]);
            }
            finally { File.Delete(tmp); }
        }

        [Fact]
        public void Sign_DualSign_FirstSignFailure_StopsBeforeSecondSign()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "sc-sign-" + Guid.NewGuid().ToString("N") + ".exe");
            File.WriteAllText(tmp, "fake");
            try
            {
                FakeProcess proc = new FakeProcess();
                proc.SequentialExitCodes.Add(5); // 第一签即失败
                proc.SequentialExitCodes.Add(0);
                proc.SequentialExitCodes.Add(0);
                SignOptions o = new SignOptions { CertPath = "c.pfx", EnableDualSign = true, VerifyAfterSign = true };

                SignResult r = new AuthenticodeSigner(proc).Sign(tmp, o);
                Assert.False(r.Ok);
                Assert.False(r.Skipped);
                Assert.Contains("SHA1 主签失败", r.Message);
                Assert.Equal(1, proc.Calls.Count); // 不继续第二签/自检，半签名产物不放行
            }
            finally { File.Delete(tmp); }
        }

        [Fact]
        public void Sign_SelfVerifyFailure_ReturnsFailedNotOk()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "sc-sign-" + Guid.NewGuid().ToString("N") + ".exe");
            File.WriteAllText(tmp, "fake");
            try
            {
                FakeProcess proc = new FakeProcess();
                proc.SequentialExitCodes.Add(0); // 签名成功
                proc.SequentialExitCodes.Add(2); // 验签失败
                SignOptions o = new SignOptions { CertPath = "c.pfx", VerifyAfterSign = true };

                SignResult r = new AuthenticodeSigner(proc).Sign(tmp, o);
                Assert.False(r.Ok);
                Assert.False(r.Skipped);
                Assert.Contains("验签失败", r.Message);
                Assert.Equal(2, proc.Calls.Count);
            }
            finally { File.Delete(tmp); }
        }

        [Fact]
        public void Sign_DefaultOptions_DoesNotSelfVerify()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "sc-sign-" + Guid.NewGuid().ToString("N") + ".exe");
            File.WriteAllText(tmp, "fake");
            try
            {
                FakeProcess proc = new FakeProcess { ExitCode = 0 };
                SignOptions o = new SignOptions { CertPath = "c.pfx" };

                SignResult r = new AuthenticodeSigner(proc).Sign(tmp, o);
                Assert.True(r.Ok);
                Assert.Equal(1, proc.Calls.Count); // 默认不验签、不双签
            }
            finally { File.Delete(tmp); }
        }

        [Fact]
        public void SignConfig_DualSignAndVerify_RoundTripsThroughProjectSerializer()
        {
            StudioProject p = new StudioProject();
            Assert.False(p.SignDualSign); // 双签默认关
            Assert.True(p.SignVerifyAfter); // 验签自检默认开（安全默认）
            p.SignDualSign = true;
            p.SignVerifyAfter = false;
            string json = SetupCraft.Studio.Project.ProjectSerializer.Serialize(p);
            Assert.Contains("signDualSign", json);
            Assert.Contains("signVerifyAfter", json);
            StudioProject q = SetupCraft.Studio.Project.ProjectSerializer.Deserialize(json);
            Assert.True(q.SignDualSign);
            Assert.False(q.SignVerifyAfter);

            // 旧工程缺省：双签关、验签自检开
            StudioProject legacy = SetupCraft.Studio.Project.ProjectSerializer.Deserialize("{\"schemaVersion\":1,\"project\":{\"appName\":\"旧\"}}");
            Assert.False(legacy.SignDualSign);
            Assert.True(legacy.SignVerifyAfter);
        }
    }
}
