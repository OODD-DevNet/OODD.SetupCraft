using System;
using System.Collections.Generic;
using System.IO;
using SetupCraft.Core.Install;
using SetupCraft.Core.Serialization;
using SetupCraft.Core.Services;
using SetupCraft.Pack;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Templates;

namespace SetupCraft.Cli
{
    /// <summary>
    /// 把 SetupCraft 的出包能力注册为 MCP 工具（AI 直接操作 Studio 构建安装包）。
    /// 全部复用 CLI/Studio 同一条链路：BuiltinTemplates / StudioBuildService / ProjectValidator / ScContainerReader。
    /// </summary>
    internal static class McpTools
    {
        internal static McpServerHost Create()
        {
            McpServerHost host = new McpServerHost("setupcraft-studio", "1.0");
            host.RegisterTool("template.list", "列出可用于新建工程的内置模板（new 前先调它）",
                Schema(), delegate(JsonValue a) { return TemplateList(); });
            host.RegisterTool("project.new", "从模板创建一个 setupcraft.json 工程",
                Schema("template", "string", "模板 Id，见 template.list", "path", "string", "目标 setupcraft.json 绝对路径", "name", "string", "可选产品名"),
                delegate(JsonValue a) { return ProjectNew(a); });
            host.RegisterTool("project.schema", "输出标准工程 JSON 样例或 draft-07 JSON Schema（供 AI/编辑器生成与校验）",
                Schema("format", "可选：sample=样例（默认）/ jsonSchema=JSON Schema / actionParams=动作参数速查表"),
                delegate(JsonValue a) { return ProjectSchema(a); });
            host.RegisterTool("project.validate", "出包前校验工程配置，返回错误/警告诊断",
                Schema("path", "string", "工程 setupcraft.json 绝对路径"),
                delegate(JsonValue a) { return ProjectValidate(a); });
            host.RegisterTool("project.build", "构建单文件安装器（含校验，除非 force）；返回产物路径、报告路径与警告",
                Schema("path", "string", "工程 setupcraft.json 绝对路径", "outputDir", "string", "输出目录绝对路径",
                       "force", "boolean", "可选，有错误也强行出包",
                       "stub", "string", "可选，bootstrap exe 路径（默认自动解析）",
                       "runtime", "string", "可选，runtime 目录路径（默认自动解析）",
                       "msi", "boolean", "可选，同时产出 setup.msi 企业分发外壳（需 WiX v4 CLI）"),
                delegate(JsonValue a) { return ProjectBuild(a); });
            host.RegisterTool("package.inspect", "读取 setup.exe 的区段摘要（overlay/区段/codec）",
                Schema("path", "string", "setup.exe 绝对路径"),
                delegate(JsonValue a) { return PackageInspect(a); });
            host.RegisterTool("package.verify", "校验 setup.exe 所有区段 SHA-256 一致",
                Schema("path", "string", "setup.exe 绝对路径"),
                delegate(JsonValue a) { return PackageVerify(a); });
            host.RegisterTool("package.run", "启动已构建的安装器（仅用于本地验收，AI 慎用；会拉起 GUI）",
                Schema("path", "string", "setup.exe 绝对路径"),
                delegate(JsonValue a) { return PackageRun(a); });
            host.RegisterTool("package.sign", "对 setup.exe 做 Authenticode 签名或验签（需 signtool + 证书）",
                Schema("path", "string", "setup.exe 绝对路径",
                       "cert", "string", "可选，pfx 证书路径（签名时必填）",
                       "password", "string", "可选，证书密码",
                       "timestamp", "string", "可选，时间戳服务器 URL",
                       "signtool", "string", "可选，signtool.exe 路径",
                       "verify", "boolean", "可选，仅验签不签名"),
                delegate(JsonValue a) { return PackageSign(a); });
            host.RegisterTool("studio.status", "查询构建依赖可用性（stub/runtime）与模板数",
                Schema(),
                delegate(JsonValue a) { return Status(); });
            return host;
        }

        private static JsonValue Schema(params string[] kv)
        {
            JsonValue root = JsonValue.OfObject();
            root.Set("type", JsonValue.OfString("object"));
            JsonValue props = JsonValue.OfObject();
            JsonValue required = JsonValue.OfArray();
            for (int i = 0; i + 2 < kv.Length; i += 3)
            {
                JsonValue p = JsonValue.OfObject();
                p.Set("type", JsonValue.OfString(kv[i + 1]));
                string desc = kv[i + 2];
                bool optional = desc.StartsWith("可选", StringComparison.Ordinal);
                p.Set("description", JsonValue.OfString(desc));
                props.Set(kv[i], p);
                if (!optional) required.Add(JsonValue.OfString(kv[i]));
            }
            root.Set("properties", props);
            root.Set("required", required);
            return root;
        }

        private static string Arg(JsonValue a, string name)
        {
            if (a == null) return string.Empty;
            string v = a.GetString(name, string.Empty);
            return (v ?? string.Empty).Trim();
        }

        private static McpToolResult TemplateList()
        {
            string text = "内置模板：";
            foreach (BuiltinTemplates.TemplateInfo t in BuiltinTemplates.All())
                text += "\n  " + t.Id + " — " + t.Name + "：" + t.Description;
            return McpToolResult.Ok(text);
        }

        private static McpToolResult ProjectNew(JsonValue a)
        {
            string template = Arg(a, "template");
            string path = Arg(a, "path");
            string name = Arg(a, "name");
            if (template.Length == 0 || path.Length == 0) return McpToolResult.Fail("需要 template 与 path 参数");
            StudioProject project = BuiltinTemplates.Create(template);
            if (name.Length > 0) project.AppName = name;
            StudioBuildService.Result r = StudioBuildService.Save(project, path);
            if (!r.Ok) return McpToolResult.Fail(r.Message);
            return McpToolResult.Ok(r.Message + "\n模板=" + template + " 页=" + project.Pages.Count + " 动作=" + project.Actions.Count);
        }

        private static McpToolResult ProjectSchema(JsonValue args)
        {
            string format = Arg(args, "format");
            if (string.Equals(format, "jsonSchema", StringComparison.OrdinalIgnoreCase))
                return McpToolResult.Ok(JsonSchemaExporter.Build());
            if (string.Equals(format, "actionParams", StringComparison.OrdinalIgnoreCase))
                return McpToolResult.Ok(ActionParamsExporter.Build());
            StudioProject sample = BuiltinTemplates.Create("standard");
            return McpToolResult.Ok(ProjectSerializer.Serialize(sample));
        }

        private static McpToolResult ProjectValidate(JsonValue a)
        {
            string path = Arg(a, "path");
            if (path.Length == 0 || !File.Exists(path)) return McpToolResult.Fail("工程文件不存在：" + path);
            StudioProject project = StudioBuildService.Load(path);
            List<ValidationIssue> issues = ProjectValidator.Validate(project);
            string text = "";
            foreach (ValidationIssue issue in issues) text += issue.ToString() + "\n";
            int errors = ProjectValidator.ErrorCount(issues);
            text += "结果：" + (errors == 0 ? "通过" : (errors + " 个错误"));
            return errors == 0 ? McpToolResult.Ok(text) : McpToolResult.Fail(text);
        }

        private static McpToolResult ProjectBuild(JsonValue a)
        {
            string path = Arg(a, "path");
            string outputDir = Arg(a, "outputDir");
            bool force = a != null && a.GetBool("force", false);
            bool msi = a != null && a.GetBool("msi", false);
            if (path.Length == 0 || !File.Exists(path)) return McpToolResult.Fail("工程文件不存在：" + path);
            if (outputDir.Length == 0) return McpToolResult.Fail("需要 outputDir 参数");

            StudioProject project = StudioBuildService.Load(path);
            List<ValidationIssue> issues = ProjectValidator.Validate(project);
            int errors = ProjectValidator.ErrorCount(issues);
            if (errors > 0 && !force)
            {
                string diag = "";
                foreach (ValidationIssue issue in issues) diag += issue.ToString() + "\n";
                return McpToolResult.Fail("校验失败 " + errors + " 个错误，已拒绝出包（force=true 可跳过）：\n" + diag);
            }

            string stub = Arg(a, "stub");
            string runtime = Arg(a, "runtime");
            if (stub.Length == 0) stub = Program.ResolveDefaultStub();
            if (runtime.Length == 0) runtime = Program.ResolveDefaultRuntime();
            StudioBuildService.Result r = StudioBuildService.Build(project, outputDir, stub, runtime, msi, null);
            if (!r.Ok) return McpToolResult.Fail(r.Message);
            if (!r.Runnable) return McpToolResult.Fail("缺少 bootstrap/runtime，产物非可运行包：" + r.OutputPath);
            string text = "出包成功：" + r.OutputPath + "\n" + r.Message +
                "\n构建报告：" + Path.Combine(outputDir, "_build", "build-report.txt");
            foreach (string w in r.Warnings) text += "\n警告：" + w;
            return McpToolResult.Ok(text);
        }

        private static McpToolResult PackageInspect(JsonValue a)
        {
            string path = Arg(a, "path");
            if (path.Length == 0 || !File.Exists(path)) return McpToolResult.Fail("安装包不存在：" + path);
            try
            {
                ScContainerReader r = ScContainerReader.Open(path);
                string text = "overlay=" + r.OverlayStart + " 区段数=" + r.Entries.Count;
                foreach (ScSectionEntry e in r.Entries)
                    text += "\n  " + e.Name + " offset=" + e.Offset + " stored=" + e.StoredSize +
                        " original=" + e.OriginalSize +
                        " codec=" + (e.Codec == ScContainerFormat.CodecDeflate ? "deflate" : "raw");
                return McpToolResult.Ok(text);
            }
            catch (Exception ex) { return McpToolResult.Fail("读取失败：" + ex.Message); }
        }

        private static McpToolResult PackageVerify(JsonValue a)
        {
            string path = Arg(a, "path");
            if (path.Length == 0 || !File.Exists(path)) return McpToolResult.Fail("安装包不存在：" + path);
            try
            {
                ScContainerReader r = ScContainerReader.Open(path);
                bool ok = r.VerifyAll();
                return ok ? McpToolResult.Ok("校验通过：所有区段 SHA-256 一致")
                          : McpToolResult.Fail("校验失败：存在损坏区段");
            }
            catch (Exception ex) { return McpToolResult.Fail("校验异常：" + ex.Message); }
        }

        private static McpToolResult PackageRun(JsonValue a)
        {
            string path = Arg(a, "path");
            if (path.Length == 0 || !File.Exists(path)) return McpToolResult.Fail("安装包不存在：" + path);
            try
            {
                string full = Path.GetFullPath(path);
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(full);
                psi.WorkingDirectory = Path.GetDirectoryName(full);
                System.Diagnostics.Process.Start(psi);
                return McpToolResult.Ok("已启动：" + full);
            }
            catch (Exception ex) { return McpToolResult.Fail("启动失败：" + ex.Message); }
        }

        private static McpToolResult PackageSign(JsonValue a)
        {
            string path = Arg(a, "path");
            if (path.Length == 0 || !File.Exists(path)) return McpToolResult.Fail("安装包不存在：" + path);
            string full = Path.GetFullPath(path);
            bool verify = a != null && a.GetBool("verify", false);
            bool dual = a != null && a.GetBool("dual", false);
            bool selfVerify = a != null && a.GetBool("selfVerify", false);
            string cert = Arg(a, "cert");
            AuthenticodeSigner signer = new AuthenticodeSigner();
            SignResult r;
            if (verify) r = signer.Verify(full, Arg(a, "signtool"));
            else if (cert.Length > 0)
            {
                SignOptions opt = new SignOptions();
                opt.CertPath = cert;
                opt.Password = Arg(a, "password");
                opt.TimestampUrl = Arg(a, "timestamp");
                opt.SignToolPath = Arg(a, "signtool");
                opt.EnableDualSign = dual;
                opt.VerifyAfterSign = selfVerify;
                r = signer.Sign(full, opt);
            }
            else return McpToolResult.Fail("签名需 cert 参数，验签需 verify=true");
            string text = (r.Skipped ? "跳过：" : (r.Ok ? "成功：" : "失败：")) + r.Message;
            if (!string.IsNullOrEmpty(r.CommandLine)) text += "\n命令：" + r.CommandLine;
            return r.Skipped || r.Ok ? McpToolResult.Ok(text) : McpToolResult.Fail(text);
        }

        private static McpToolResult Status()
        {
            string text = "SetupCraft MCP 就绪\n模板数=" + BuiltinTemplates.All().Length +
                "\nbootstrap stub=" + (Program.ResolveDefaultStub() == null ? "缺失" : "就绪") +
                "\nruntime=" + (Program.ResolveDefaultRuntime() == null ? "缺失" : "就绪") +
                "\n工具数=10";
            return McpToolResult.Ok(text);
        }
    }
}
