using System;
using System.IO;
using SetupCraft.Pack;
using SetupCraft.Studio.Project;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// v1.2.3 A′ MSI 企业分发外壳：wxs 生成、确定性 UpgradeCode、XML 转义、
    /// 外部 wix CLI 调用与优雅降级。全部用 Fake 进程 + 内联临时目录，不触碰真实 wix。
    /// </summary>
    public class MsiOutputTests
    {
        private sealed class FakeProcess : IExternalProcess
        {
            public string LastFile;
            public string LastArgs;
            public int ExitCode;
            public bool Throw;
            public bool CreateOutput;
            public string OutputPath;
            public ExternalProcessResult Run(string file, string arguments)
            {
                LastFile = file;
                LastArgs = arguments;
                if (Throw) throw new FileNotFoundException("wix.exe");
                if (CreateOutput && !string.IsNullOrEmpty(OutputPath))
                {
                    string dir = Path.GetDirectoryName(OutputPath);
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(OutputPath, "MSI");
                }
                return new ExternalProcessResult(ExitCode, "fake wix output");
            }
        }

        private static string TempDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "sc-msi-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        private static MsiPackageBuilder.Options Opts(string exe, string msi)
        {
            MsiPackageBuilder.Options o = new MsiPackageBuilder.Options();
            o.AppName = "我的应用";
            o.AppVersion = "2.3.4-beta";
            o.Publisher = "OODD";
            o.SetupExePath = exe;
            o.OutputMsiPath = msi;
            return o;
        }

        [Fact]
        public void GenerateWxs_ContainsAPrimeChain_AndInstallDirPlaceholder()
        {
            MsiPackageBuilder.Options o = Opts("C:\\out\\setup.exe", "C:\\out\\setup.msi");
            string wxs = MsiPackageBuilder.GenerateWxs(o);
            Assert.Contains("<Wix xmlns=\"http://wixtoolset.org/schemas/v4/wxs\">", wxs);
            Assert.Contains("Scope=\"perMachine\"", wxs);
            Assert.Contains("<Property Id=\"INSTALLDIR\" Secure=\"yes\" />", wxs);
            Assert.Contains("ExeCommand=\"/S /D=[INSTALLDIR]\"", wxs);   // MSI 调度时展开 INSTALLDIR（spike 实测）
            Assert.Contains("Execute=\"deferred\"", wxs);
            Assert.Contains("BinaryRef=\"SetupCraftExe\"", wxs);
            Assert.Contains("Before=\"InstallFinalize\"", wxs);
            Assert.Contains("SetupCraftExe\" SourceFile=\"C:/out/setup.exe\"", wxs); // 反斜杠归一为正斜杠
        }

        [Fact]
        public void GenerateWxs_PerUser_SwitchesScopeAndRegistryRoot()
        {
            MsiPackageBuilder.Options o = Opts("setup.exe", "setup.msi");
            o.PerUser = true;
            string wxs = MsiPackageBuilder.GenerateWxs(o);
            Assert.Contains("Scope=\"perUser\"", wxs);
            Assert.Contains("Root=\"HKCU\"", wxs);
            Assert.Contains("Id=\"LocalAppDataFolder\"", wxs);
            Assert.DoesNotContain("Root=\"HKLM\"", wxs);
        }

        [Fact]
        public void UpgradeCode_IsDeterministic_AndDistinctPerProject()
        {
            string a1 = MsiPackageBuilder.DeterministicUpgradeCode("App", "OODD");
            string a2 = MsiPackageBuilder.DeterministicUpgradeCode("App", "OODD");
            string b = MsiPackageBuilder.DeterministicUpgradeCode("Other", "OODD");
            Assert.Equal(a1, a2);
            Assert.NotEqual(a1, b);
            Assert.Equal(36, a1.Length);
            Assert.Equal(5, a1.Split('-').Length); // 8-4-4-4-12 = 5 段
        }

        [Fact]
        public void GenerateWxs_EscapesXmlSpecialChars_InName()
        {
            MsiPackageBuilder.Options o = Opts("setup.exe", "setup.msi");
            o.AppName = "A&B<Corp>";
            string wxs = MsiPackageBuilder.GenerateWxs(o);
            Assert.Contains("A&amp;B&lt;Corp&gt;", wxs);
            Assert.DoesNotContain("A&B<Corp>", wxs);
        }

        [Fact]
        public void GenerateWxs_EnterpriseProperties_ExposeAllSilentParams()
        {
            MsiPackageBuilder.Options o = Opts("setup.exe", "setup.msi");
            o.EnableEnterpriseProperties = true;
            o.VariableOverrideCount = 3;
            string wxs = MsiPackageBuilder.GenerateWxs(o);
            Assert.Contains("<Property Id=\"SETUPCRAFTLOG\" Secure=\"yes\" />", wxs);
            Assert.Contains("<Property Id=\"SETUPCRAFTLANG\" Secure=\"yes\" />", wxs);
            Assert.Contains("<Property Id=\"SETVAR1\" Secure=\"yes\" />", wxs);
            Assert.Contains("<Property Id=\"SETVAR3\" Secure=\"yes\" />", wxs);
            Assert.DoesNotContain("<Property Id=\"SETVAR4\"", wxs);
            Assert.Contains("ExeCommand=\"/S /D=[INSTALLDIR] /LOG=[SETUPCRAFTLOG] /LANG=[SETUPCRAFTLANG]", wxs);
            Assert.Contains("/Set:[SETVAR1]", wxs);
            Assert.Contains("/Set:[SETVAR3]", wxs);
            Assert.DoesNotContain("/Set:[SETVAR4]", wxs);
        }

        [Fact]
        public void GenerateWxs_EnterpriseProperties_ClampsVariableCountTo8()
        {
            MsiPackageBuilder.Options o = Opts("setup.exe", "setup.msi");
            o.EnableEnterpriseProperties = true;
            o.VariableOverrideCount = 99;
            string wxs = MsiPackageBuilder.GenerateWxs(o);
            Assert.Contains("<Property Id=\"SETVAR8\" Secure=\"yes\" />", wxs);
            Assert.DoesNotContain("SETVAR9", wxs);
        }

        [Fact]
        public void GenerateWxs_Default_NoEnterpriseProperties_BackwardCompatible()
        {
            string wxs = MsiPackageBuilder.GenerateWxs(Opts("setup.exe", "setup.msi"));
            Assert.DoesNotContain("SETUPCRAFTLOG", wxs);
            Assert.DoesNotContain("SETVAR1", wxs);
            Assert.Contains("ExeCommand=\"/S /D=[INSTALLDIR]\"", wxs);
        }

        [Fact]
        public void Build_CallsWix_AndReportsSuccess_WhenMsiProduced()
        {
            string d = TempDir();
            try
            {
                string exe = Path.Combine(d, "setup.exe");
                File.WriteAllText(exe, "EXE");
                string msi = Path.Combine(d, "setup.msi");
                FakeProcess p = new FakeProcess();
                p.ExitCode = 0;
                p.CreateOutput = true;
                p.OutputPath = msi;
                MsiPackageBuilder b = new MsiPackageBuilder(p);
                MsiPackageBuilder.BuildResult r = b.Build(Opts(exe, msi));
                Assert.True(r.Ok);
                Assert.Equal(msi, r.MsiPath);
                Assert.Equal("wix", p.LastFile);
                Assert.Contains("build", p.LastArgs);
                Assert.Contains("setup.msi", p.LastArgs);
                Assert.True(File.Exists(Path.Combine(d, "_msi", "setup-a-prime.wxs")));
            }
            finally { try { Directory.Delete(d, true); } catch { } }
        }

        [Fact]
        public void Build_GracefullyFails_WhenWixExitNonZero()
        {
            string d = TempDir();
            try
            {
                string exe = Path.Combine(d, "setup.exe");
                File.WriteAllText(exe, "EXE");
                string msi = Path.Combine(d, "setup.msi");
                FakeProcess p = new FakeProcess();
                p.ExitCode = 1;
                MsiPackageBuilder.BuildResult r = new MsiPackageBuilder(p).Build(Opts(exe, msi));
                Assert.False(r.Ok);
                Assert.Contains("退出码 1", r.Message);
            }
            finally { try { Directory.Delete(d, true); } catch { } }
        }

        [Fact]
        public void Build_Skips_WhenSetupExeMissing_OrProcessThrows()
        {
            string d = TempDir();
            try
            {
                MsiPackageBuilder b = new MsiPackageBuilder(new FakeProcess());
                MsiPackageBuilder.BuildResult missing = b.Build(Opts(Path.Combine(d, "nope.exe"), Path.Combine(d, "x.msi")));
                Assert.False(missing.Ok);
                Assert.Contains("setup.exe 不存在", missing.Message);

                string exe = Path.Combine(d, "setup.exe");
                File.WriteAllText(exe, "EXE");
                FakeProcess throwing = new FakeProcess();
                throwing.Throw = true;
                MsiPackageBuilder.BuildResult thrown = new MsiPackageBuilder(throwing).Build(Opts(exe, Path.Combine(d, "y.msi")));
                Assert.False(thrown.Ok);
                Assert.Contains("MSI 生成失败", thrown.Message);
            }
            finally { try { Directory.Delete(d, true); } catch { } }
        }
    }
}
