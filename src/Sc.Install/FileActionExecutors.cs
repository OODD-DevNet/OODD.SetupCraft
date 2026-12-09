using System;
using System.Collections.Generic;
using System.IO;
using SetupCraft.Core.Install;
using SetupCraft.Core.Plan;
using SetupCraft.Pack;

namespace SetupCraft.Install
{
    /// <summary>
    /// 文件/目录类动作执行器（net40）。所有路径来自 PlanAction.Args（已由 PlanCompiler 展开，
    /// 不含页面结构），满足"显示≠安装"（O41：无无条件副作用路径）。
    /// 逆动作精确删除：CopyFiles 用清单 id 记录到 InstallContext，DeleteFiles 据此删除。
    /// </summary>
    public sealed class EnsureDirExecutor : IActionExecutor
    {
        public string ActionId { get { return ActionIds.EnsureDir; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            string path = action.Arg("path", null);
            if (string.IsNullOrEmpty(path)) return ActionResult.Fail("EnsureDir 缺少 path 参数");
            try
            {
                if (!Directory.Exists(path)) Directory.CreateDirectory(path);
                return ActionResult.Ok("目录就绪：" + path);
            }
            catch (Exception ex) { return ActionResult.Fail("创建目录失败：" + ex.Message); }
        }
    }

    public sealed class RemoveDirIfEmptyExecutor : IActionExecutor
    {
        public string ActionId { get { return ActionIds.RemoveDirIfEmpty; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            string path = action.Arg("path", null);
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return ActionResult.Ok("无需删除目录");
            try
            {
                if (Directory.GetFileSystemEntries(path).Length == 0) Directory.Delete(path);
                return ActionResult.Ok("空目录已删除：" + path);
            }
            catch (Exception ex) { return ActionResult.Fail("删除空目录失败：" + ex.Message); }
        }
    }

    public sealed class CopyFilesExecutor : IActionExecutor
    {
        public string ActionId { get { return ActionIds.CopyFiles; } }

        /// <summary>
        /// 宿主级文件级进度钩子（done/total/相对路径）。安装是单实例操作，静态钩子在 RunCore 入口设置、finally 清空。
        /// 未设置时逐文件复制行为与旧版一致（零回归）。
        /// </summary>
        public static Action<int, int, string> Progress;
        /// <summary>流式载荷进度（0..1 + 当前文件），由 PayloadStreamer 在边解压边写盘时回调。</summary>
        public static Action<double, string> ByteProgress;

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            string source = ResolveSource(action.Arg("source", null), ctx);
            string target = action.Arg("target", null);
            return ExecuteResolved(action, ctx, source, target);
        }

        /// <summary>
        /// 把 "payload" / "{payloadDir}" 占位符解析为 bootstrap 释放的真实 PAYLOAD 目录。
        /// 模板里常写 source="payload"（非 {Var}，PlanCompiler 不会展开），运行时在此回退。
        /// 绝对路径 / 普通目录原样返回，零回归。
        /// </summary>
        internal static string ResolveSource(string source, InstallContext ctx)
        {
            if (string.IsNullOrEmpty(source) ||
                string.Equals(source, "payload", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(source, "{payloadDir}", StringComparison.OrdinalIgnoreCase))
            {
                // 新链路优先：直接流式读 setup.exe 的 PAYLOAD 区段，不落临时副本
                string pkg = ctx == null ? null : ctx.Get("payloadPackage", null);
                if (!string.IsNullOrEmpty(pkg) && File.Exists(pkg)) return "payload://stream";
                string payload = ctx == null ? null : ctx.Get("payloadDir", null);
                if (!string.IsNullOrEmpty(payload)) return payload;
            }
            return source;
        }

        /// <summary>共用复制实现：ExtractFiles 解析出真实 source/target 后复用本方法（回滚清单口径一致）。</summary>
        internal ActionResult ExecuteResolved(PlanAction action, InstallContext ctx, string source, string target)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(target))
                return ActionResult.Fail("CopyFiles 缺少 source/target 参数");
            try
            {
                if (string.Equals(source, "payload://stream", StringComparison.OrdinalIgnoreCase))
                {
                    string pkg = ctx.Get("payloadPackage", null);
                    // v2.0：流式解压路径也接覆盖前备份钩子。桥接 Sc.Pack（零依赖）的静态钩子到
                    // FileOverwriteGuard，调用前后保存/恢复，避免与其它路径的钩子互相污染。
                    System.Action<string> prevGuard = PayloadStreamer.BeforeWrite;
                    PayloadStreamer.BeforeWrite = FileOverwriteGuard.BeforeWrite;
                    PayloadStreamer.Result streamed;
                    try
                    {
                        streamed = PayloadStreamer.Extract(pkg, target,
                            delegate(long done, long total, string rel)
                            {
                                if (ByteProgress != null)
                                    ByteProgress(total > 0 ? ((double)done / total) : 0, rel ?? string.Empty);
                            }, action.Arg("overwrite", OverwritePolicy.Always), action.Arg("include", null),
                            action.Arg("exclude", null));
                    }
                    finally { PayloadStreamer.BeforeWrite = prevGuard; }
                    RecordCopiedFiles(action, ctx, streamed.Created);
                    return ActionResult.Ok("已流式解压 " + streamed.FileCount + " 个文件 → " + target);
                }
                if (!Directory.Exists(source))
                    return ActionResult.Fail("源目录不存在：" + source);
                if (!Directory.Exists(target)) Directory.CreateDirectory(target);

                List<string> created = new List<string>();
                // Issue #43：覆盖策略；Issue #3：占用文件策略。默认均保持旧行为（零回归）。
                CopyOptions opts = CopyOptions.From(action).With(ctx);
                CopyRecursive(source, target, created, opts);
                RecordCopiedFiles(action, ctx, created);
                return ActionResult.Ok("已复制 " + created.Count + " 个文件 → " + target);
            }
            catch (Exception ex) { return ActionResult.Fail("复制文件失败：" + ex.Message); }
        }

        /// <summary>
        /// 记录本动作实际落盘文件清单。两份 key：
        ///  - __copied_&lt;IdempotencyKey&gt;：逆动作 DeleteFiles 读取（兼容既有回滚语义）；
        ///  - __copied_id_&lt;action.Id&gt;：组件状态收集专用——IdempotencyKey 由 target 派生，
        ///    多个 copyFiles 解到同一目录时 target 相同会碰撞，按 action.Id 区分才能正确归属组件。
        /// </summary>
        internal static void RecordCopiedFiles(PlanAction action, InstallContext ctx, IList<string> files)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            if (files != null)
                for (int i = 0; i < files.Count; i++)
                {
                    if (i > 0) sb.Append(';');
                    sb.Append(files[i]);
                }
            string joined = sb.ToString();
            ctx.Set("__copied_" + action.IdempotencyKey, joined);
            if (!string.IsNullOrEmpty(action.Id)) ctx.Set("__copied_id_" + action.Id, joined);
        }

        internal static void CopyRecursive(string srcDir, string dstDir, List<string> created, CopyOptions opts)
        {
            // 单次枚举全量文件：既保留子目录相对路径（旧递归语义），又能给出确定的 done/total 进度。
            string[] files = Directory.GetFiles(srcDir, "*", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            string root = srcDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                string rel = file.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                // v2.1：exclude 前缀命中即跳过（与流式解压路径语义一致，组件级可选目录）。
                if (IsExcludedByPrefix(rel, opts.Exclude)) continue;
                string dst = Path.Combine(dstDir, rel);
                string dir = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                // Issue #43：按策略决定是否覆盖；被跳过的文件不进回滚清单（未改动无需回滚）。
                if (OverwritePolicy.ShouldWrite(opts.Overwrite, file, dst))
                {
                    // v2.0：覆盖前备份原文件（ComponentModify 原地快照；其余模式钩子为 null，零开销零回归）。
                    FileOverwriteGuard.Record(dst);
                    // Issue #3：占用文件策略（fail/retry/stopProcess/pendingReboot）。
                    LockedFilePolicy.CopyWithPolicy(file, dst, opts.OnLocked, opts.RetryCount,
                        opts.RetryIntervalMs, opts.StopProcessName, opts.Context, created);
                }
                if (Progress != null) Progress(i + 1, files.Length, rel);
            }
        }

        /// <summary>保留旧签名的重载（供既有测试/调用方零改动）。</summary>
        internal static void CopyRecursive(string srcDir, string dstDir, List<string> created)
        {
            CopyRecursive(srcDir, dstDir, created, CopyOptions.Default);
        }

        /// <summary>相对路径是否命中分号分隔的 exclude 前缀（大小写不敏感）；null/空 = 不排除。</summary>
        internal static bool IsExcludedByPrefix(string relativePath, string exclude)
        {
            if (string.IsNullOrWhiteSpace(exclude)) return false;
            string rel = (relativePath ?? string.Empty).Replace('/', '\\').ToLowerInvariant();
            string[] parts = exclude.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i] == null ? string.Empty : parts[i].Trim().Replace('/', '\\').TrimStart('\\').ToLowerInvariant();
                if (p.Length > 0 && rel.StartsWith(p, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }

    public sealed class ExtractFilesExecutor : IActionExecutor
    {
        public string ActionId { get { return ActionIds.ExtractFiles; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            // PAYLOAD 由 bootstrap 从容器区段释放到 work/payload，路径经 bootstrap.info 的 payloadDir
            // 注入 InstallContext。source 为空或 "payload"/"{payloadDir}" 占位符时回退到它；
            // target 缺省用 InstallPath（= InstallDir）。复用 CopyFiles 的实现，回滚清单口径一致。
            string source = CopyFilesExecutor.ResolveSource(action.Arg("source", null), ctx);
            string target = action.Arg("target", null);
            if (string.IsNullOrEmpty(target))
                target = ctx.Get("InstallPath", ctx.Get("InstallDir", null));
            return new CopyFilesExecutor().ExecuteResolved(action, ctx, source, target);
        }
    }

    public sealed class DeleteFilesExecutor : IActionExecutor
    {
        public string ActionId { get { return ActionIds.DeleteFiles; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            string target = action.Arg("target", null);
            string listKey = "__copied_" + action.IdempotencyKey.Replace("rb:", string.Empty);
            string recorded = ctx.Get(listKey, null);
            // Issue #41：卸载排除清单（相对 InstallDir 的 glob），命中的文件保留不删。
            string installDir = ctx.Get("InstallPath", ctx.Get("InstallDir", string.Empty));
            string[] excludes = ParseExcludes(ctx.Get("__uninstallExclude", null));
            int skipped = 0, count = 0;
            try
            {
                if (!string.IsNullOrEmpty(recorded))
                {
                    foreach (string f in recorded.Split(';'))
                    {
                        if (string.IsNullOrEmpty(f) || !File.Exists(f)) continue;
                        if (IsExcluded(f, installDir, excludes)) { skipped++; continue; }
                        // v2.0：删除前备份原文件，失败可精确还原（增量修改删组件走此路径）。
                        FileOverwriteGuard.Record(f);
                        File.Delete(f);
                        count++;
                    }
                    ctx.Set(listKey, string.Empty);
                }
                else if (!string.IsNullOrEmpty(target) && File.Exists(target))
                {
                    if (IsExcluded(target, installDir, excludes)) skipped++;
                    else { FileOverwriteGuard.Record(target); File.Delete(target); count++; }
                }
                string msg = "已删除 " + count + " 个文件";
                if (skipped > 0) msg += "（保留 " + skipped + " 个排除文件）";
                return ActionResult.Ok(msg);
            }
            catch (Exception ex) { return ActionResult.Fail("删除文件失败：" + ex.Message); }
        }

        private static string[] ParseExcludes(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return new string[0];
            return raw.Split(';');
        }

        private static bool IsExcluded(string fullPath, string installDir, string[] excludes)
        {
            if (excludes == null || excludes.Length == 0) return false;
            string rel = fullPath;
            if (!string.IsNullOrEmpty(installDir) && fullPath.StartsWith(installDir, StringComparison.OrdinalIgnoreCase))
                rel = fullPath.Substring(installDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return GlobFilter.Include(rel, null, excludes) == false; // 命中任一 exclude → 保留
        }
    }

    public sealed class WriteConfigExecutor : IActionExecutor
    {
        public string ActionId { get { return ActionIds.WriteConfig; } }

        public ActionResult Execute(PlanAction action, InstallContext ctx)
        {
            string target = action.Arg("target", null);
            string content = action.Arg("content", string.Empty);
            if (string.IsNullOrEmpty(target)) return ActionResult.Fail("WriteConfig 缺少 target 参数");
            try
            {
                string dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                CopyFilesExecutor.RecordCopiedFiles(action, ctx, new List<string> { target }); // 逆动作 DeleteFiles + 状态收集
                FileOverwriteGuard.Record(target); // v2.0：覆盖配置前备份旧内容
                File.WriteAllText(target, content, new System.Text.UTF8Encoding(false));
                return ActionResult.Ok("配置已写入：" + target);
            }
            catch (Exception ex) { return ActionResult.Fail("写配置失败：" + ex.Message); }
        }

        private static string IdempotencyOf(PlanAction a)
        {
            // WriteConfig 的 rb 动作是 DeleteFiles，其 IdempotencyKey = "rb:" + 正向 key
            return a.IdempotencyKey;
        }
    }
}
