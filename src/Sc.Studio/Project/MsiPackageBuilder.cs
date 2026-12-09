using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using SetupCraft.Pack;

namespace SetupCraft.Studio.Project
{
    /// <summary>
    /// A′ 企业分发方案：从一个已构建的 setup.exe 产出 .msi 哑外壳。
    ///
    /// 边界（/docs/MSI-MSIX-输出方案调研.md §5/§10）：MSI 只负责 ARP 可见、UAC 提权、
    /// PUBLIC PROPERTY（INSTALLDIR）与静默部署约定；真正的安装由 setup.exe 静默模式完成。
    /// 一个 deferred exe CustomAction 调 setup.exe /S /D=[INSTALLDIR]。
    /// WiX 在调度时把 [INSTALLDIR] 展开为命令行 argv（Spike-2 实测，见调研 §10），
    /// 因此无需 DTF 托管 CA。
    ///
    /// 语法：net48 / C#5，零第三方运行时依赖（wix 是构建期外部 CLI，非 DLL 依赖）。
    /// 外部进程经 IExternalProcess 注入，测试用 Fake 不触碰真实 wix。
    /// </summary>
    public sealed class MsiPackageBuilder
    {
        public sealed class Options
        {
            public string AppName;
            public string AppVersion;
            public string Publisher;
            /// <summary>已构建的 setup.exe 完整路径（作为 Binary 嵌入 MSI）。</summary>
            public string SetupExePath;
            /// <summary>输出 .msi 完整路径。</summary>
            public string OutputMsiPath;
            /// <summary>wix.exe 路径；空=PATH 查找。默认 "wix"。</summary>
            public string WixToolPath;
            /// <summary>每用户安装（无需提权）；默认 false=perMachine（触发 UAC）。</summary>
            public bool PerUser;
            /// <summary>
            /// v1.2.4：透传企业静默部署参数。开启后 ExeCommand 追加
            /// /LOG=[SETUPCRAFTLOG] /LANG=[SETUPCRAFTLANG] /Set:[SETVAR1..N]，
            /// 并声明对应 Secure Property（含 INSTALLDIR）。默认 false 保持向后兼容。
            /// </summary>
            public bool EnableEnterpriseProperties;
            /// <summary>
            /// 可覆盖的工程变量个数（SETVAR1..N，N≤此值，上限 8）。默认 0=不生成。
            /// 由调用方按需设置；CLI/MCP 暂不暴露（避免注入过多空 /Set: 参数）。
            /// </summary>
            public int VariableOverrideCount;
        }

        public sealed class BuildResult
        {
            public bool Ok { get; set; }
            public string Message { get; set; }
            public string MsiPath { get; set; }
        }

        private readonly IExternalProcess _process;

        public MsiPackageBuilder(IExternalProcess process)
        {
            _process = process;
        }

        public MsiPackageBuilder() : this(new SystemExternalProcess()) { }

        /// <summary>
        /// 生成 .msi。失败不抛，返回 Ok=false + 可读原因（供上层降级为 Warning）。
        /// </summary>
        public BuildResult Build(Options o)
        {
            BuildResult r = new BuildResult();
            try
            {
                if (o == null || string.IsNullOrEmpty(o.SetupExePath) || !File.Exists(o.SetupExePath))
                {
                    r.Ok = false;
                    r.Message = "MSI 跳过：setup.exe 不存在（仅占位包，无法嵌入）";
                    return r;
                }
                if (string.IsNullOrEmpty(o.OutputMsiPath))
                {
                    r.Ok = false;
                    r.Message = "MSI 跳过：未指定输出路径";
                    return r;
                }

                string wix = string.IsNullOrEmpty(o.WixToolPath) ? "wix" : o.WixToolPath;
                string wxsDir = Path.Combine(Path.GetDirectoryName(o.OutputMsiPath), "_msi");
                if (!Directory.Exists(wxsDir)) Directory.CreateDirectory(wxsDir);
                string wxsPath = Path.Combine(wxsDir, "setup-a-prime.wxs");
                File.WriteAllText(wxsPath, GenerateWxs(o), new UTF8Encoding(false));

                string args = "build \"" + wxsPath + "\" -out \"" + o.OutputMsiPath + "\"";
                ExternalProcessResult pr = _process.Run(wix, args);
                if (pr.ExitCode == 0 && File.Exists(o.OutputMsiPath))
                {
                    r.Ok = true;
                    r.MsiPath = o.OutputMsiPath;
                    r.Message = "MSI 已生成：" + o.OutputMsiPath;
                }
                else
                {
                    r.Ok = false;
                    r.Message = "MSI 生成失败（wix 退出码 " + pr.ExitCode.ToString(CultureInfo.InvariantCulture) +
                                "）：" + Trim(pr.Output);
                }
            }
            catch (Exception ex)
            {
                r.Ok = false;
                r.Message = "MSI 生成失败：" + ex.Message;
            }
            return r;
        }

        /// <summary>
        /// 纯函数：由工程元数据生成 WiX v4 的 .wxs 文本。供单测断言，不触碰 wix。
        /// </summary>
        public static string GenerateWxs(Options o)
        {
            string name = XmlEscape(string.IsNullOrEmpty(o.AppName) ? "SetupCraft App" : o.AppName);
            string publisher = XmlEscape(string.IsNullOrEmpty(o.Publisher) ? "OODD" : o.Publisher);
            string version = NormalizeVersion(o.AppVersion);
            string upgrade = DeterministicUpgradeCode(o.AppName, o.Publisher);
            string scope = o.PerUser ? "perUser" : "perMachine";
            string regRoot = o.PerUser ? "HKCU" : "HKLM";
            string parentDir = o.PerUser ? "LocalAppDataFolder" : "ProgramFilesFolder";

            StringBuilder s = new StringBuilder();
            s.AppendLine("<Wix xmlns=\"http://wixtoolset.org/schemas/v4/wxs\">");
            s.AppendLine("  <Package Name=\"" + name + "\" Manufacturer=\"" + publisher + "\"");
            s.AppendLine("           UpgradeCode=\"" + upgrade + "\"");
            s.AppendLine("           Version=\"" + version + "\" Scope=\"" + scope + "\">");
            s.AppendLine();
            s.AppendLine("    <MajorUpgrade DowngradeErrorMessage=\"A newer version is already installed.\" />");
            s.AppendLine("    <MediaTemplate EmbedCab=\"yes\" />");
            s.AppendLine();
            // A′：MSI 是哑外壳，setup.exe 做真正安装。
            // ExeCommand 里的 [PROPERTY] 由 MSI 在调度 deferred CA 时展开为运行期值（spike 实测）。
            // Secure=yes 必须给所有从 msiexec 命令行传入的 PUBLIC PROPERTY，否则 elevated 的
            // execute sequence 读不到（WiX 默认非 Secure，只有 INSTALLDIR 因 Directory 属性例外）。
            s.AppendLine("    <!-- A-prime: MSI is a dumb shell; setup.exe does the real install. -->");
            s.AppendLine("    <Property Id=\"INSTALLDIR\" Secure=\"yes\" />");
            string exeCommand = "/S /D=[INSTALLDIR]";
            if (o.EnableEnterpriseProperties)
            {
                s.AppendLine("    <!-- v1.2.4 enterprise silent-deployment PUBLIC PROPERTIES -->");
                s.AppendLine("    <Property Id=\"SETUPCRAFTLOG\" Secure=\"yes\" />");
                s.AppendLine("    <Property Id=\"SETUPCRAFTLANG\" Secure=\"yes\" />");
                int vars = o.VariableOverrideCount;
                if (vars < 0) vars = 0;
                if (vars > 8) vars = 8;
                for (int i = 1; i <= vars; i++)
                    s.AppendLine("    <Property Id=\"SETVAR" + i.ToString(CultureInfo.InvariantCulture) + "\" Secure=\"yes\" />");
                exeCommand += " /LOG=[SETUPCRAFTLOG] /LANG=[SETUPCRAFTLANG]";
                for (int i = 1; i <= vars; i++)
                    exeCommand += " /Set:[SETVAR" + i.ToString(CultureInfo.InvariantCulture) + "]";
            }
            s.AppendLine("    <SetProperty Id=\"RunSetupCraftInstaller\" Before=\"RunSetupCraftInstaller\"");
            s.AppendLine("                 Sequence=\"execute\" Value=\"INSTALLDIR=[INSTALLDIR]\" />");
            s.AppendLine("    <CustomAction Id=\"RunSetupCraftInstaller\" BinaryRef=\"SetupCraftExe\"");
            s.AppendLine("                  ExeCommand=\"" + XmlEscape(exeCommand) + "\" Execute=\"deferred\" Impersonate=\"no\" />");
            s.AppendLine("    <Binary Id=\"SetupCraftExe\" SourceFile=\"" + XmlEscape(o.SetupExePath.Replace('\\', '/')) + "\" />");
            s.AppendLine();
            s.AppendLine("    <InstallExecuteSequence>");
            s.AppendLine("      <Custom Action=\"RunSetupCraftInstaller\" Before=\"InstallFinalize\" />");
            s.AppendLine("    </InstallExecuteSequence>");
            s.AppendLine();
            s.AppendLine("    <Directory Id=\"TARGETDIR\" Name=\"SourceDir\">");
            s.AppendLine("      <Directory Id=\"" + parentDir + "\">");
            s.AppendLine("        <Directory Id=\"INSTALLDIR\" Name=\"ScInstall\" />");
            s.AppendLine("      </Directory>");
            s.AppendLine("    </Directory>");
            s.AppendLine();
            s.AppendLine("    <Feature Id=\"Main\" Title=\"" + name + "\" Level=\"1\">");
            s.AppendLine("      <Component Id=\"ArpMarker\" Directory=\"INSTALLDIR\" Guid=\"*\">");
            s.AppendLine("        <RegistryValue Root=\"" + regRoot + "\" Key=\"Software\\OODD\\SetupCraft\\" + name + "\"");
            s.AppendLine("                       Name=\"Installed\" Type=\"integer\" Value=\"1\" KeyPath=\"yes\" />");
            s.AppendLine("      </Component>");
            s.AppendLine("    </Feature>");
            s.AppendLine("  </Package>");
            s.AppendLine("</Wix>");
            return s.ToString();
        }

        /// <summary>同 AppName+Publisher 恒定产生同一 GUID（升级可用），跨版本稳定。</summary>
        public static string DeterministicUpgradeCode(string appName, string publisher)
        {
            string seed = (appName ?? string.Empty) + "|" + (publisher ?? string.Empty);
            byte[] hash;
            using (MD5 md5 = MD5.Create())
                hash = md5.ComputeHash(Encoding.UTF8.GetBytes(seed));
            StringBuilder sb = new StringBuilder(36);
            for (int i = 0; i < hash.Length; i++)
            {
                if (i == 4 || i == 6 || i == 8 || i == 10) sb.Append('-');
                sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private static string NormalizeVersion(string v)
        {
            if (string.IsNullOrEmpty(v)) return "1.0.0.0";
            string[] parts = v.Split(new char[] { '.', '-', '+' });
            StringBuilder s = new StringBuilder();
            for (int i = 0; i < 4; i++)
            {
                if (i > 0) s.Append('.');
                if (i < parts.Length)
                {
                    int n;
                    s.Append(int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out n)
                        ? n.ToString(CultureInfo.InvariantCulture) : "0");
                }
                else s.Append('0');
            }
            return s.ToString();
        }

        private static string XmlEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
                    .Replace("\"", "&quot;").Replace("'", "&apos;");
        }

        private static string Trim(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            s = s.Trim();
            return s.Length > 500 ? s.Substring(0, 500) : s;
        }
    }
}
