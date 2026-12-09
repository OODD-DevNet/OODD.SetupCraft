using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace SetupCraft.Pack
{
    /// <summary>
    /// 外部进程边界（签名器不直接依赖 Sc.Install，保持 Sc.Pack 依赖图不变）。
    /// 测试注入 Fake 验证命令行拼装与退出码传播，不触碰真实 signtool。
    /// </summary>
    public interface IExternalProcess
    {
        ExternalProcessResult Run(string file, string arguments);
    }

    public sealed class ExternalProcessResult
    {
        public int ExitCode { get; set; }
        public string Output { get; set; }
        public ExternalProcessResult(int exitCode, string output)
        {
            ExitCode = exitCode; Output = output ?? string.Empty;
        }
    }

    /// <summary>真实进程实现（net40）。找不到 signtool 时抛，调用方降级为 Skipped/Failed。</summary>
    public sealed class SystemExternalProcess : IExternalProcess
    {
        public ExternalProcessResult Run(string file, string arguments)
        {
            ProcessStartInfo psi = new ProcessStartInfo(file, arguments ?? string.Empty);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd();
                string e = p.StandardError.ReadToEnd();
                p.WaitForExit();
                return new ExternalProcessResult(p.ExitCode, string.IsNullOrEmpty(e) ? o : o + Environment.NewLine + e);
            }
        }
    }

    /// <summary>
    /// 签名选项：证书路径 pfx、密码、RFC3161 时间戳 URL、signtool 路径（空=PATH 查找）。
    /// v1.2.5：EnableDualSign=双签名（先 SHA1 主签、再 SHA256 /as 追加，兼容旧系统与新系统）；
    /// VerifyAfterSign=签名后自动 verify /pa 完整性自检（失败即判 Failed，不放行可疑产物）。
    /// 两开关均默认 false：老调用方零改动零行为变化。
    /// </summary>
    public sealed class SignOptions
    {
        public string CertPath { get; set; }
        public string Password { get; set; }
        public string TimestampUrl { get; set; }
        public string SignToolPath { get; set; }
        public bool EnableDualSign { get; set; }
        public bool VerifyAfterSign { get; set; }
        public SignOptions()
        {
            CertPath = string.Empty;
            Password = string.Empty;
            TimestampUrl = string.Empty;
            SignToolPath = string.Empty;
            EnableDualSign = false;
            VerifyAfterSign = false;
        }
    }

    /// <summary>签名结果：Ok=已签名；Skipped=无证书/无工具跳过（开发期合法）；Failed=工具报错。</summary>
    public sealed class SignResult
    {
        public bool Ok { get; set; }
        public bool Skipped { get; set; }
        public string Message { get; set; }
        public string CommandLine { get; set; }
        public SignResult(bool ok, bool skipped, string message, string commandLine)
        {
            Ok = ok; Skipped = skipped; Message = message ?? string.Empty; CommandLine = commandLine ?? string.Empty;
        }
        public static SignResult Skip(string reason) { return new SignResult(false, true, reason, string.Empty); }
        public static SignResult Success(string line) { return new SignResult(true, false, "签名成功", line); }
        public static SignResult Failure(string reason, string line) { return new SignResult(false, false, reason, line); }
    }

    /// <summary>
    /// Authenticode 签名器：严格遵守 docs/07 §3"先组装后签名"——本类只接收最终 setup.exe。
    /// 无证书 / 无 signtool 时优雅跳过（开发期未签名产物合法，按 R56 标注即可）。
    /// net40、零第三方依赖、可注入进程边界以单测。
    /// </summary>
    public sealed class AuthenticodeSigner
    {
        private readonly IExternalProcess _process;

        public AuthenticodeSigner() : this(new SystemExternalProcess()) { }
        public AuthenticodeSigner(IExternalProcess process) { _process = process; }

        /// <summary>
        /// 拼装 signtool sign 命令（纯函数，便于单测断言参数顺序）。
        /// 格式：sign /fd SHA256 /a [/f pfx] [/p pwd] [/tr ts /td SHA256] "file"
        /// 保留原签名以兼容既有调用方：等价于 BuildSignArguments(options, file, "SHA256", false)。
        /// </summary>
        public static string BuildSignArguments(SignOptions options, string file)
        {
            return BuildSignArguments(options, file, "SHA256", false);
        }

        /// <summary>
        /// v1.2.5：可指定摘要算法与是否追加签名的命令拼装（纯函数）。
        /// 双签名调用法：先 BuildSignArguments(o, f, "SHA1", false) 主签（带 /a 自动选 cert），
        /// 再 BuildSignArguments(o, f, "SHA256", true) 以 /as 追加第二签。
        /// ⚠ 关键：/a（自动选最佳证书）与 /as（追加签名）语义互斥，微软双签规范要求
        /// 追加签不带 /a（否则自动选证书逻辑可能替换既有签）。故 append=true 时不输出 /a；
        /// /td 与 /fd 始终同算法。诚实边界：本机 signtool 10.0.26100.0 实测对 /as 静默无效
        /// （不同证书/不同算法组合都只落 1 个签名），故双签并存需在有 EV 证书环境用 verify 复核。
        /// </summary>
        public static string BuildSignArguments(SignOptions options, string file, string algorithm, bool append)
        {
            string alg = string.IsNullOrEmpty(algorithm) ? "SHA256" : algorithm;
            StringBuilder sb = new StringBuilder();
            sb.Append("sign /fd ").Append(alg);
            if (!append) sb.Append(" /a"); // /a 与 /as 互斥：追加签不带 /a
            if (options != null)
            {
                if (!string.IsNullOrEmpty(options.CertPath)) sb.Append(" /f \"").Append(options.CertPath).Append('"');
                if (!string.IsNullOrEmpty(options.Password)) sb.Append(" /p \"").Append(options.Password).Append('"');
                if (!string.IsNullOrEmpty(options.TimestampUrl))
                    sb.Append(" /tr \"").Append(options.TimestampUrl).Append("\" /td ").Append(alg);
            }
            if (append) sb.Append(" /as");
            sb.Append(" \"").Append(file).Append('"');
            return sb.ToString();
        }

        /// <summary>拼装 signtool verify 命令：verify /pa "file"。</summary>
        public static string BuildVerifyArguments(string file)
        {
            return "verify /pa \"" + file + "\"";
        }

        public SignResult Sign(string file, SignOptions options)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file))
                return SignResult.Failure("文件不存在：" + file, string.Empty);
            if (options == null || string.IsNullOrEmpty(options.CertPath))
                return SignResult.Skip("未提供证书（开发期未签名产物合法）");

            string tool = options.SignToolPath;
            if (string.IsNullOrEmpty(tool)) tool = "signtool.exe"; // 依赖 PATH
            try
            {
                string commandLine;
                if (options.EnableDualSign)
                {
                    // 双签名：SHA1 先签作主签（兼容 XP/Win7 老信任链），SHA256 以 /as 追加为强签。
                    // 任一步失败即判 Failed——半签名产物比未签名更危险，绝不返回 Ok。
                    string sha1 = BuildSignArguments(options, file, "SHA1", false);
                    string sha256 = BuildSignArguments(options, file, "SHA256", true);
                    ExternalProcessResult r1 = _process.Run(tool, sha1);
                    if (r1.ExitCode != 0)
                        return SignResult.Failure("SHA1 主签失败（退出码 " + r1.ExitCode + "）：" + Trim(r1.Output), tool + " " + sha1);
                    ExternalProcessResult r2 = _process.Run(tool, sha256);
                    if (r2.ExitCode != 0)
                        return SignResult.Failure("SHA256 追加签名失败（退出码 " + r2.ExitCode + "）：" + Trim(r2.Output), tool + " " + sha256);
                    commandLine = tool + " " + sha1 + " | " + tool + " " + sha256;
                }
                else
                {
                    string args = BuildSignArguments(options, file);
                    ExternalProcessResult r = _process.Run(tool, args);
                    if (r.ExitCode != 0)
                        return SignResult.Failure("signtool 退出码 " + r.ExitCode + "：" + Trim(r.Output), tool + " " + args);
                    commandLine = tool + " " + args;
                }

                // v1.2.5 完整性自检：签名完成后用 verify /pa 验收签链与文件哈希。
                // 验签失败（篡改/证书链断/时间戳无效）→ Failed，不放行可疑产物。
                if (options.VerifyAfterSign)
                {
                    string vArgs = BuildVerifyArguments(file);
                    ExternalProcessResult rv = _process.Run(tool, vArgs);
                    if (rv.ExitCode != 0)
                        return SignResult.Failure("签名后验签失败（退出码 " + rv.ExitCode + "）：" + Trim(rv.Output),
                                                  commandLine + " | " + tool + " " + vArgs);
                }
                return SignResult.Success(commandLine);
            }
            catch (Exception ex)
            {
                // signtool 未安装/PATH 不可达 → 跳过而非崩溃（文档：开发期允许未签名）
                return SignResult.Skip("无法执行 signtool：" + ex.Message);
            }
        }

        public SignResult Verify(string file, string signToolPath)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file))
                return SignResult.Failure("文件不存在：" + file, string.Empty);
            string tool = string.IsNullOrEmpty(signToolPath) ? "signtool.exe" : signToolPath;
            string args = BuildVerifyArguments(file);
            try
            {
                ExternalProcessResult r = _process.Run(tool, args);
                if (r.ExitCode == 0) return SignResult.Success(tool + " " + args);
                return SignResult.Failure("验签失败（退出码 " + r.ExitCode + "）：" + Trim(r.Output), tool + " " + args);
            }
            catch (Exception ex)
            {
                return SignResult.Failure("无法执行 signtool verify：" + ex.Message, tool + " " + args);
            }
        }

        private static string Trim(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length > 300 ? s.Substring(0, 300) : s;
        }
    }
}
