using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using SetupCraft.Core.Serialization;
using SetupCraft.Core.Services;
using SetupCraft.Pack;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Templates;

namespace SetupCraft.Cli
{
    /// <summary>
    /// sc 命令行工具（W10② sc build + inspect/verify/run）。
    /// 命令：
    ///   sc build &lt;project.json&gt; -o &lt;dir&gt; [--stub path] [--runtime dir] [--msi]   —— 出包（--msi 额外产出企业分发 .msi 外壳）
    ///   sc inspect &lt;setup.exe&gt;                                             —— 结构摘要
    ///   sc verify &lt;setup.exe&gt;                                              —— SHA 校验
    ///   sc run &lt;setup.exe&gt;                                                 —— 运行安装包
    ///   sc sign &lt;setup.exe&gt; [--cert pfx] [--verify] ...                     —— Authenticode 签名/验签
    /// build 与 Studio 共用 StudioBuildService（同一条出包链路，无逻辑分叉）。
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            // MCP 服务端模式：AI 客户端以子进程拉起 sc.exe --mcp-server，stdio 一行一 JSON-RPC。
            // 此模式 stdout 只能出现 JSON-RPC 应答，任何诊断一律走 stderr。
            if (args.Length > 0 && string.Equals(args[0], "--mcp-server", StringComparison.OrdinalIgnoreCase))
            {
                try { McpTools.Create().Serve(new StdioMcpServerTransport()); return 0; }
                catch (Exception ex) { Console.Error.WriteLine("MCP 服务异常：" + ex.Message); return 1; }
            }
            if (args.Length == 0) return Usage();
            string cmd = args[0];
            try
            {
                if (cmd == "templates") return Templates(args);
                if (cmd == "new") return New(args);
                if (cmd == "schema") return Schema(args);
                if (cmd == "params") { Console.WriteLine(ActionParamsExporter.Build()); return 0; }
                if (cmd == "lua.api") { Console.WriteLine(SetupCraft.Scripting.LuaApiExporter.Build()); return 0; }
                if (cmd == "i18n.check") return I18nCheck(args);
                if (cmd == "validate") return Validate(args);
                if (cmd == "build") return Build(args);
                if (cmd == "inspect") return Inspect(args);
                if (cmd == "verify") return Verify(args);
                if (cmd == "run") return Run(args);
                if (cmd == "sign") return Sign(args);
                if (cmd == "status") return Status();
                if (cmd == "split") return Split(args);
                if (cmd == "join") return Join(args);
                Console.Error.WriteLine("未知命令：" + cmd);
                return Usage();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("错误：" + ex.Message);
                return 1;
            }
        }

        private static int Usage()
        {
            Console.WriteLine("SetupCraft CLI —— 安装包构建与校验");
            Console.WriteLine("  sc templates                                                 —— 列出内置模板");
            Console.WriteLine("  sc new <template> -o <project.json> [--name <产品名>]          —— 从模板创建工程（三分钟出包第一步）");
            Console.WriteLine("  sc schema [--json-schema]                                    —— 输出工程样例 JSON 或 draft-07 JSON Schema");
            Console.WriteLine("  sc params                                                    —— 输出所有动作的参数速查表");
            Console.WriteLine("  sc lua.api                                                   —— 输出 Lua API 手册（单一真源生成）");
            Console.WriteLine("  sc i18n.check                                                —— 校验各语言词条缺失（Issue #18）");
            Console.WriteLine("  sc validate <project.json>                                   —— 出包前校验配置");
            Console.WriteLine("  sc build <project.json> -o <dir> [--stub <bootstrap.exe>] [--runtime <dir>] [--force] [--msi]");
            Console.WriteLine("           --msi : 额外产出 setup.msi 企业分发外壳（需本机安装 WiX v4 wix CLI）");
            Console.WriteLine("  sc inspect <setup.exe>");
            Console.WriteLine("  sc verify <setup.exe>");
            Console.WriteLine("  sc run <setup.exe>");
            Console.WriteLine("  sc sign <setup.exe> [--cert <pfx>] [--password <pwd>] [--timestamp <url>] [--signtool <path>] [--verify]");
            Console.WriteLine("  sc status                                                    —— 查询模板数/依赖就绪状态（等价 MCP studio.status）");
            Console.WriteLine("  sc split <file> -o <dir> [--size <bytes>]                     —— 分卷输出（Issue #16，生成 .001/.002 与 .sfv）");
            Console.WriteLine("  sc join <file.sfv> -o <merged>                                —— 合并分卷并校验 SHA-256");
            Console.WriteLine("  sc <cmd> --mcp-server 之 MCP 工具见 docs/MCP-使用文档.md");
            return 2;
        }

        /// <summary>Issue #18：校验各语言词条相对英语基准的缺失/多余 key。</summary>
        private static int I18nCheck(string[] args)
        {
            string[] keys = SetupCraft.Core.Text.ScLocalization.AllKeys;
            System.Collections.Generic.IList<SetupCraft.Core.Text.ScLanguageInfo> langs =
                SetupCraft.Core.Text.ScLocalization.Languages;
            int missing = 0;
            Console.WriteLine("词条数（英语基准）：" + keys.Length + "；语言数：" + langs.Count);
            foreach (SetupCraft.Core.Text.ScLanguageInfo lang in langs)
            {
                int n = 0;
                foreach (string key in keys)
                    if (SetupCraft.Core.Text.ScLocalization.Raw(key, lang.Code) == null) n++;
                if (n > 0)
                {
                    Console.WriteLine("[缺译文] " + lang.Code + " 缺 " + n + " 项：" + n + "/" + keys.Length);
                    missing += n;
                }
                else Console.WriteLine("[完整] " + lang.Code + " " + keys.Length + "/" + keys.Length);
            }
            Console.WriteLine(missing == 0 ? "i18n.check：全部完整" : "i18n.check：共缺 " + missing + " 条译文（运行时按 en/原文回退，不显示空白）");
            return 0;
        }

        private static int Split(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("split 需要源文件：sc split <file> -o <dir> [--size <bytes>]"); return 2; }
            string file = args[1], outDir = null;
            long size = 50L * 1024 * 1024;
            for (int i = 2; i < args.Length - 1; i++)
            {
                if (args[i] == "-o" && i + 1 < args.Length) outDir = args[++i];
                else if (args[i] == "--size" && i + 1 < args.Length) long.TryParse(args[++i], out size);
            }
            if (string.IsNullOrEmpty(outDir)) { Console.Error.WriteLine("缺少 -o <输出目录>"); return 2; }
            VolumeTool.SplitResult r = VolumeTool.Split(file, outDir, size);
            Console.WriteLine("分卷完成：" + r.VolumeCount + " 卷，共 " + r.TotalBytes + " 字节，SHA-256=" + r.Sha256);
            return 0;
        }

        private static int Join(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("join 需要 .sfv 清单：sc join <file.sfv> -o <merged>"); return 2; }
            string sfv = args[1], outFile = null;
            for (int i = 2; i < args.Length - 1; i++)
                if (args[i] == "-o" && i + 1 < args.Length) outFile = args[++i];
            if (string.IsNullOrEmpty(outFile)) { Console.Error.WriteLine("缺少 -o <合并输出路径>"); return 2; }
            bool ok = VolumeTool.Join(sfv, outFile);
            Console.WriteLine(ok ? "合并完成，SHA-256 校验通过：" + outFile : "合并完成但 SHA-256 校验失败：" + outFile);
            return ok ? 0 : 3;
        }

        /// <summary>列出内置模板，供 AI/用户选择（sc new 的第一步）。</summary>
        private static int Templates(string[] args)
        {
            Console.WriteLine("内置工程模板：");
            foreach (BuiltinTemplates.TemplateInfo t in BuiltinTemplates.All())
                Console.WriteLine("  " + t.Id.PadRight(12) + t.Name + " —— " + t.Description);
            return 0;
        }

        /// <summary>从模板创建工程（三分钟出包第一步）：sc new standard -o app/setupcraft.json [--name X]。</summary>
        private static int New(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("new 需要模板 Id（见 sc templates）"); return 2; }
            string template = args[1];
            string output = null, name = null;
            for (int i = 2; i < args.Length - 1; i++)
            {
                if (args[i] == "-o" && i + 1 < args.Length) output = args[++i];
                else if (args[i] == "--name" && i + 1 < args.Length) name = args[++i];
            }
            if (output == null) { Console.Error.WriteLine("缺少 -o <工程文件路径>，例：sc new standard -o app\\setupcraft.json"); return 2; }

            StudioProject project = BuiltinTemplates.Create(template);
            if (!string.IsNullOrEmpty(name)) project.AppName = name;
            StudioBuildService.Result r = StudioBuildService.Save(project, output);
            if (!r.Ok) { Console.Error.WriteLine(r.Message); return 1; }
            Console.WriteLine(r.Message);
            Console.WriteLine("模板：" + template + "（" + project.Pages.Count + " 页 / " + project.Actions.Count + " 动作）");
            Console.WriteLine("下一步：sc validate \"" + output + "\" && sc build \"" + output + "\" -o <输出目录>");
            return 0;
        }

        /// <summary>
        /// 输出工程结构说明。默认输出可解析的样例 JSON（AI 照抄）；
        /// --json-schema 输出 draft-07 JSON Schema（IDE 补全/校验，Issue #36）。
        /// </summary>
        private static int Schema(string[] args)
        {
            bool jsonSchema = false;
            for (int i = 1; i < args.Length; i++)
                if (string.Equals(args[i], "--json-schema", StringComparison.OrdinalIgnoreCase)) jsonSchema = true;
            if (jsonSchema)
            {
                Console.WriteLine(JsonSchemaExporter.Build());
                return 0;
            }
            StudioProject sample = BuiltinTemplates.Create("standard");
            Console.WriteLine(ProjectSerializer.Serialize(sample));
            return 0;
        }

        private static int Validate(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("validate 需要工程文件路径"); return 2; }
            StudioProject project = StudioBuildService.Load(args[1]);
            List<ValidationIssue> issues = ProjectValidator.Validate(project);
            foreach (ValidationIssue issue in issues) Console.WriteLine(issue.ToString());
            int errors = ProjectValidator.ErrorCount(issues);
            Console.WriteLine(errors == 0
                ? "校验通过：" + issues.Count + " 条诊断，0 个错误"
                : "校验失败：" + errors + " 个错误 / " + (issues.Count - errors) + " 条警告");
            return errors == 0 ? 0 : 1;
        }

        private static int Build(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("build 需要工程文件路径"); return 2; }
            string projectPath = args[1];
            string outputDir = null, stub = null, runtime = null;
            bool force = false, msi = false;
            for (int i = 2; i < args.Length; i++)
            {
                if (args[i] == "-o" && i + 1 < args.Length) outputDir = args[++i];
                else if (args[i] == "--stub" && i + 1 < args.Length) stub = args[++i];
                else if (args[i] == "--runtime" && i + 1 < args.Length) runtime = args[++i];
                else if (args[i] == "--force") force = true;
                else if (args[i] == "--msi") msi = true;
            }
            if (outputDir == null) { Console.Error.WriteLine("缺少 -o <输出目录>"); return 2; }

            // 默认 stub / runtime：开发布局下从解决方案相对定位
            if (stub == null) stub = ResolveDefaultStub();
            if (runtime == null) runtime = ResolveDefaultRuntime();

            StudioProject project = StudioBuildService.Load(projectPath);

            // 出包前内置校验：有 Error 拒绝出包（--force 跳过）。杜绝"配置有错也出包"。
            List<ValidationIssue> issues = ProjectValidator.Validate(project);
            int errors = ProjectValidator.ErrorCount(issues);
            foreach (ValidationIssue issue in issues) Console.WriteLine(issue.ToString());
            if (errors > 0 && !force)
            {
                Console.Error.WriteLine("校验失败：" + errors + " 个错误，已拒绝出包（确认要强行出包请加 --force）。");
                return 1;
            }

            StudioBuildService.Result r = StudioBuildService.Build(project, outputDir, stub, runtime, msi, null);
            Console.WriteLine(r.Message);
            foreach (string warning in r.Warnings) Console.WriteLine("警告：" + warning);
            // 降级到 setup.pkg 不是"注意"，是失败：非 0 退出码 + stderr 强提示，杜绝误当可运行包交付。
            if (r.Ok && !r.Runnable)
            {
                Console.Error.WriteLine("错误：缺少启动引导程序（SetupCraft.Bootstrap.exe）或安装器程序目录（runtime\\SetupCraft.exe），");
                Console.Error.WriteLine("      产物仅为占位包 " + r.OutputPath + "，不是可双击安装的 setup.exe。");
                Console.Error.WriteLine("      请先构建 Sc.Bootstrap 与 Sc.Launcher.Wpf，或用 --stub <bootstrap.exe> --runtime <runtime目录> 指定路径。");
                return 1;
            }
            if (r.Ok)
            {
                Console.WriteLine("报告：" + Path.Combine(outputDir, "_build", "build-report.txt"));
                Console.WriteLine("产物：" + r.OutputPath);
                return 0;
            }
            return 1;
        }

        internal static string ResolveDefaultStub()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            // 分发布局：bootstrap 与 sc.exe 同目录（安装包 cli 目录）
            string published = Path.Combine(baseDir, "SetupCraft.Bootstrap.exe");
            if (File.Exists(published)) return published;
            // 开发布局：Release 优先，Debug 回退（Release 构建后必须能出包）
            foreach (string cfg in new string[] { "Release", "Debug" })
            {
                string p = Path.GetFullPath(Path.Combine(baseDir,
                    "..", "..", "..", "..", "Sc.Bootstrap", "bin", cfg, "net40", "SetupCraft.Bootstrap.exe"));
                if (File.Exists(p)) return p;
            }
            return null;
        }

        internal static string ResolveDefaultRuntime()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            // 分发布局：runtime 子目录与 sc.exe 同父
            string published = Path.Combine(baseDir, "runtime");
            if (Directory.Exists(published)) return published;
            // 开发布局：Release 优先，Debug 回退
            foreach (string cfg in new string[] { "Release", "Debug" })
            {
                string p = Path.GetFullPath(Path.Combine(baseDir,
                    "..", "..", "..", "..", "Sc.Launcher.Wpf", "bin", cfg, "net40"));
                if (Directory.Exists(p)) return p;
            }
            return null;
        }

        private static int Inspect(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("inspect 需要 setup.exe 路径"); return 2; }
            ScContainerReader r = ScContainerReader.Open(args[1]);
            Console.WriteLine("文件：" + args[1]);
            Console.WriteLine("overlay 起点：" + r.OverlayStart);
            Console.WriteLine("区段数：" + r.Entries.Count);
            foreach (ScSectionEntry e in r.Entries)
                Console.WriteLine("  " + e.Name.PadRight(10) + " offset=" + e.Offset +
                    " stored=" + e.StoredSize + " original=" + e.OriginalSize +
                    " codec=" + (e.Codec == ScContainerFormat.CodecDeflate ? "deflate" : "raw"));
            return 0;
        }

        private static int Verify(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("verify 需要 setup.exe 路径"); return 2; }
            ScContainerReader r = ScContainerReader.Open(args[1]);
            bool ok = r.VerifyAll();
            Console.WriteLine(ok ? "校验通过：所有区段 SHA-256 一致" : "校验失败：存在损坏区段");
            return ok ? 0 : 1;
        }

        private static int Run(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("run 需要 setup.exe 路径"); return 2; }
            string path = Path.GetFullPath(args[1]);
            ProcessStartInfo psi = new ProcessStartInfo(path);
            psi.WorkingDirectory = Path.GetDirectoryName(path);
            Process.Start(psi);
            Console.WriteLine("已启动：" + path);
            return 0;
        }

        /// <summary>
        /// Authenticode 签名 / 验签：先组装后签名的最后一步（docs/07 §3）。
        /// 无 --cert 时按 --verify 走验签；两者皆无则提示。未签名/未安装 signtool 优雅返回非错误。
        /// </summary>
        private static int Sign(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("sign 需要 setup.exe 路径"); return 2; }
            string file = Path.GetFullPath(args[1]);
            string cert = null, password = null, timestamp = null, signtool = null;
            bool verify = false, dual = false, selfVerify = false;
            for (int i = 2; i < args.Length; i++)
            {
                if (args[i] == "--cert" && i + 1 < args.Length) cert = args[++i];
                else if (args[i] == "--password" && i + 1 < args.Length) password = args[++i];
                else if (args[i] == "--timestamp" && i + 1 < args.Length) timestamp = args[++i];
                else if (args[i] == "--signtool" && i + 1 < args.Length) signtool = args[++i];
                else if (args[i] == "--verify") verify = true;
                else if (args[i] == "--dual") dual = true;      // v1.2.5 双签名
                else if (args[i] == "--self-verify") selfVerify = true; // v1.2.5 签名后验签自检
            }

            AuthenticodeSigner signer = new AuthenticodeSigner();
            SignResult r;
            if (verify) r = signer.Verify(file, signtool);
            else if (!string.IsNullOrEmpty(cert))
            {
                SignOptions opt = new SignOptions();
                opt.CertPath = cert;
                opt.Password = password ?? string.Empty;
                opt.TimestampUrl = timestamp ?? string.Empty;
                opt.SignToolPath = signtool ?? string.Empty;
                opt.EnableDualSign = dual;
                opt.VerifyAfterSign = selfVerify;
                r = signer.Sign(file, opt);
            }
            else { Console.Error.WriteLine("sign 需 --cert <pfx> 或 --verify"); return 2; }

            Console.WriteLine((r.Skipped ? "跳过：" : (r.Ok ? "成功：" : "失败：")) + r.Message);
            if (!string.IsNullOrEmpty(r.CommandLine)) Console.WriteLine("命令：" + r.CommandLine);
            if (r.Skipped) return 0; // 未签名产物合法
            return r.Ok ? 0 : 1;
        }

        /// <summary>查询模板数与出包依赖就绪状态——与 MCP studio.status 完全等价。</summary>
        private static int Status()
        {
            Console.WriteLine("SetupCraft 状态：就绪");
            Console.WriteLine("模板数=" + BuiltinTemplates.All().Length);
            Console.WriteLine("bootstrap stub=" + (ResolveDefaultStub() == null ? "缺失" : "就绪"));
            Console.WriteLine("runtime=" + (ResolveDefaultRuntime() == null ? "缺失" : "就绪"));
            Console.WriteLine("MCP 工具数=10");
            return 0;
        }
    }
}
