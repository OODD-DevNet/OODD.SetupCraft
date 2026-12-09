using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SetupCraft.Core.Context;
using SetupCraft.Core.Install;

namespace SetupCraft.Install
{
    /// <summary>
    /// v2.2 双轨卸载：安装提交后，除 uninstall.exe 外再物化一个纯 cmd 应急卸载入口 uninstall.bat。
    ///
    /// 背景：杀毒软件常把 uninstall.exe 误报删除/隔离，用户发现"控制面板点了没反应、目录里也没卸载器"。
    /// bat 优先转发给 exe（正常路径零变化）；exe 缺失或执行失败时进入应急模式：
    /// 按安装期真实落盘清单逐文件删除 + 删除 ARP 注册表键 + 删卸载清单 + 自删。
    ///
    /// 设计要点：
    /// - 落盘清单来自 InstallContext 的 __copied_*（流式解压与 CopyFiles 都已记录），而非猜测。
    /// - bat 文件与清单用 Encoding.Default（系统 ANSI 代码页）写，与 cmd 默认代码页一致，中文路径可用。
    /// - 有 Exclude（用户数据保留）时绝不整目录 rmdir /s，只删清单文件 + 清空目录。
    /// - 全是纯函数（BuildFileList/BuildBat）+ 一个薄 Write，便于单测。
    /// </summary>
    public static class EmergencyUninstall
    {
        public const string FileListName = "setupcraft-uninstall-files.txt";
        public const string BatName = "uninstall.bat";
        public const string LogName = "setupcraft-emergency-uninstall.log";
        private const string CopiedPrefix = "__copied_";

        /// <summary>从安装上下文收集真实落盘文件，转成相对安装目录的路径（去重、排序、丢弃越界项）。</summary>
        public static List<string> BuildFileList(InstallContext ctx, string installDir)
        {
            List<string> result = new List<string>();
            if (ctx == null || string.IsNullOrEmpty(installDir)) return result;
            Dictionary<string, bool> seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            string root;
            try { root = Path.GetFullPath(installDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)); }
            catch { return result; }
            if (!root.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                root += Path.DirectorySeparatorChar;

            foreach (KeyValuePair<string, string> kv in ctx.SnapshotValues())
            {
                if (kv.Key == null || !kv.Key.StartsWith(CopiedPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                string[] parts = string.IsNullOrEmpty(kv.Value) ? new string[0] : kv.Value.Split(';');
                foreach (string raw in parts)
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    string full;
                    try { full = Path.GetFullPath(raw); }
                    catch { continue; }
                    if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // 不删安装目录外的文件
                    string rel = full.Substring(root.Length).Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
                    if (string.IsNullOrEmpty(rel) || rel.StartsWith("..", StringComparison.Ordinal)) continue;
                    if (!seen.ContainsKey(rel)) { seen.Add(rel, true); result.Add(rel); }
                }
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        /// <summary>取 ARP 注销步骤里的注册表子键名；找不到时回退应用名（与 auto-registerUninstall 一致）。</summary>
        public static string GetArpKeyId(UninstallManifest m)
        {
            if (m == null) return string.Empty;
            foreach (UninstallManifest.UninstallStep s in m.Steps)
            {
                if (s == null || !string.Equals(s.RollbackAction, "UnregisterUninstall", StringComparison.OrdinalIgnoreCase)) continue;
                string id;
                if (s.Args != null && s.Args.TryGetValue("id", out id) && !string.IsNullOrEmpty(id)) return id;
            }
            return m.AppName ?? string.Empty;
        }

        /// <summary>生成 uninstall.bat 内容（纯函数）。files=相对路径清单，m=卸载清单。</summary>
        public static string BuildBat(UninstallManifest m, IList<string> files)
        {
            string id = GetArpKeyId(m) ?? string.Empty;
            bool hasExclude = m != null && m.Exclude != null && m.Exclude.Count > 0;
            bool hasFiles = files != null && files.Count > 0;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("rem SetupCraft dual-track uninstall. exe first; emergency fallback when exe is gone/blocked.");
            sb.AppendLine("setlocal");
            sb.AppendLine("set \"UDIR=%~dp0\"");
            sb.AppendLine("if not exist \"%UDIR%uninstall.exe\" goto SC_EMERGENCY");
            sb.AppendLine("\"%UDIR%uninstall.exe\" /S \"%UDIR%\"");
            sb.AppendLine("if errorlevel 1 goto SC_EMERGENCY");
            sb.AppendLine("exit /b 0");
            sb.AppendLine(":SC_EMERGENCY");
            sb.AppendLine("echo [SetupCraft] uninstall.exe unavailable - running emergency uninstall.");
            if (hasFiles)
            {
                sb.AppendLine("if exist \"%UDIR%" + FileListName + "\" (");
                sb.AppendLine("  for /f \"usebackq delims=\" %%F in (\"%UDIR%" + FileListName + "\") do del /f /q \"%UDIR%%%F\" >nul 2>&1");
                sb.AppendLine(")");
            }
            sb.AppendLine("reg delete \"HKCU\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\" + id + "\" /f >nul 2>&1");
            sb.AppendLine("reg delete \"HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\" + id + "\" /f >nul 2>&1");
            sb.AppendLine("reg delete \"HKLM\\SOFTWARE\\Wow6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\" + id + "\" /f >nul 2>&1");
            // 末期清理不能在 bat 里直接 rmdir 自身目录：cmd 是逐行读脚本的，
            // 文件被删后剩余的 echo / exit 行会丢失（真机实测退出码变 1）。
            // 复用 SelfDeleteHelper 的成熟做法：EncodedCommand 延迟一秒由 PowerShell 清理。
            sb.AppendLine("start \"\" /min powershell.exe -NoProfile -ExecutionPolicy Bypass -EncodedCommand " +
                BuildCleanupCommand(m == null ? string.Empty : m.InstallDir, hasExclude));
            sb.AppendLine("echo [SetupCraft] emergency uninstall finished at %DATE% %TIME% >> \"%TEMP%\\" + LogName + "\"");
            sb.AppendLine("exit /b 0");
            return sb.ToString();
        }

        private static string BuildCleanupCommand(string installDir, bool keepUserData)
        {
            string escaped = (installDir ?? string.Empty).Replace("'", "''");
            string ps = keepUserData
                ? "Start-Sleep -Seconds 1\r\nGet-ChildItem -LiteralPath '" + escaped +
                  "' -Recurse -Directory -ErrorAction SilentlyContinue | Sort-Object { $_.FullName.Length } -Descending | " +
                  "ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue }\r\n" +
                  "Remove-Item -LiteralPath '" + escaped + "' -Force -ErrorAction SilentlyContinue"
                : "Start-Sleep -Seconds 1\r\nRemove-Item -LiteralPath '" + escaped +
                  "' -Recurse -Force -ErrorAction SilentlyContinue";
            return Convert.ToBase64String(Encoding.Unicode.GetBytes(ps));
        }

        /// <summary>安装提交后写清单与 bat；任何失败只吞掉（应急通道不能反过来搞挂安装）。</summary>
        public static void Write(UninstallManifest m, InstallContext ctx, string dir)
        {
            if (m == null || string.IsNullOrEmpty(dir)) return;
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                List<string> files = BuildFileList(ctx, m.InstallDir);
                // Encoding.Default = 系统 ANSI 代码页，与 cmd.exe 默认一致（中文路径可被 for /f 正确读出）。
                File.WriteAllText(Path.Combine(dir, FileListName),
                    string.Join(Environment.NewLine, files.ToArray()), Encoding.Default);
                File.WriteAllText(Path.Combine(dir, BatName), BuildBat(m, files), Encoding.Default);
            }
            catch { }
        }
    }
}
