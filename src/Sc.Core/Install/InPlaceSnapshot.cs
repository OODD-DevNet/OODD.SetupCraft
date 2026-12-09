using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SetupCraft.Core.Serialization;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// v2.0 组件级增量：覆盖前文件备份钩子（进程内）。
    /// SetupRuntime 仅在 ComponentModify 安装期间把 InPlaceSnapshot.RecordOriginal 挂到 BeforeWrite，
    /// 执行器在"即将覆盖/删除某文件"前调用 Record；其余安装模式钩子为 null，零行为变化。
    /// </summary>
    public static class FileOverwriteGuard
    {
        /// <summary>参数是即将被覆盖或删除的目标文件绝对路径。</summary>
        public static Action<string> BeforeWrite;

        public static void Record(string fullPath)
        {
            if (BeforeWrite != null && !string.IsNullOrEmpty(fullPath)) BeforeWrite(fullPath);
        }
    }

    /// <summary>
    /// v2.0 完整版 Modify：原地文件级快照。
    ///
    /// 与 UpgradeSnapshot（Directory.Move 整目录搬移）的本质区别：不移动安装目录——
    /// 只在"某个现有文件将被覆盖或删除"之前把它复制到兄弟备份目录，并把"原文件是否存在 +
    /// 备份相对路径"逐条落盘到 manifest。这样增量执行时未改动组件的文件原地不动，
    /// 不会出现"整目录搬空后只装差异导致未变文件丢失"的问题。
    ///
    /// 不变量：备份目录存在 ⟺ 该次组件修改从未 Commit。
    ///  - Begin：清理上一次残留备份，创建空备份目录（内存 manifest，首次 Record 时落盘）。
    ///  - RecordOriginal：覆盖/删除前记录一次（同文件幂等，只记第一次即原始状态）。
    ///  - Commit：删除备份目录（丢弃旧内容）。
    ///  - Rollback（静态，可跨进程）：读 manifest 逐文件恢复——原本存在的从备份复制回，
    ///    原本不存在的删除当前文件；最后删除备份目录。
    ///
    /// 纯 IO + 确定性 JSON（net40、零 UI 依赖），可单测。真实 installDir 由调用方传入。
    /// 边界：只保护文件系统类动作（CopyFiles/ExtractFiles/WriteConfig/DeleteFiles）；
    /// 注册表/服务/快捷方式等仍走各自动作级逆动作（进程内），崩溃级补偿不在本类范围。
    /// </summary>
    public sealed class InPlaceSnapshot
    {
        /// <summary>备份目录后缀（附加在安装目录全名之后，兄弟目录）。</summary>
        public const string BackupSuffix = ".oodd-modify-bak";
        /// <summary>manifest 文件名（位于备份目录内）。</summary>
        public const string ManifestName = "manifest.json";
        /// <summary>备份文件子目录（位于备份目录内）。</summary>
        public const string FilesDir = "files";
        public const int CurrentSchema = 1;

        private readonly string _installDir;
        private readonly string _backupDir;
        private readonly string _filesDir;
        private readonly string _manifestPath;
        private readonly Dictionary<string, BackupEntry> _byFullPath;
        private readonly List<BackupEntry> _ordered;

        private sealed class BackupEntry
        {
            public string Path;    // 目标文件：相对 installDir，或绝对路径（installDir 外）
            public string Backup;  // 备份文件相对 FilesDir 的路径；空串=原本不存在
            public bool Existed;
        }

        private InPlaceSnapshot(string installDir)
        {
            _installDir = installDir;
            _backupDir = BackupPathOf(installDir);
            _filesDir = Path.Combine(_backupDir, FilesDir);
            _manifestPath = Path.Combine(_backupDir, ManifestName);
            _byFullPath = new Dictionary<string, BackupEntry>(StringComparer.OrdinalIgnoreCase);
            _ordered = new List<BackupEntry>();
        }

        /// <summary>由安装目录推算备份目录路径。</summary>
        public static string BackupPathOf(string installDir)
        {
            if (string.IsNullOrEmpty(installDir)) return null;
            return installDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + BackupSuffix;
        }

        /// <summary>是否存在残留备份（供跨进程崩溃恢复判定）。</summary>
        public static bool HasBackup(string installDir)
        {
            string p = BackupPathOf(installDir);
            return !string.IsNullOrEmpty(p) && Directory.Exists(p);
        }

        /// <summary>开始一次原地快照：清理残留备份并创建空备份目录。</summary>
        public static InPlaceSnapshot Begin(string installDir)
        {
            if (string.IsNullOrEmpty(installDir)) throw new ArgumentException("安装目录为空", "installDir");
            InPlaceSnapshot s = new InPlaceSnapshot(installDir);
            if (Directory.Exists(s._backupDir)) SafeDelete(s._backupDir);
            Directory.CreateDirectory(s._filesDir);
            return s;
        }

        /// <summary>
        /// 覆盖/删除前记录原文件：原本存在则复制进备份目录；原本不存在则记空备份。
        /// 同一路径幂等——只记录第一次（即修改前的原始状态）。
        /// </summary>
        public void RecordOriginal(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return;
            string full = Normalize(fullPath);
            if (_byFullPath.ContainsKey(full)) return;

            BackupEntry e = new BackupEntry();
            e.Path = ToRelative(full, _installDir);
            if (File.Exists(full))
            {
                string rel = BackupRelOf(full);
                string dst = Path.Combine(_filesDir, rel);
                string dir = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.Copy(full, dst, true);
                e.Backup = rel;
                e.Existed = true;
            }
            else
            {
                e.Backup = string.Empty;
                e.Existed = false;
            }
            _byFullPath[full] = e;
            _ordered.Add(e);
            Flush(); // 每条立即落盘：崩溃时已记录的部分仍可恢复
        }

        /// <summary>已记录的原文件数（供诊断/测试）。</summary>
        public int RecordedCount { get { return _ordered.Count; } }

        /// <summary>把当前 manifest 写到磁盘（确定性 JSON，UTF-8 无 BOM）。</summary>
        public void Flush()
        {
            JsonValue root = JsonValue.OfObject();
            root.Set("schemaVersion", JsonValue.OfNumber(CurrentSchema));
            root.Set("installDir", JsonValue.OfString(_installDir ?? string.Empty));
            JsonValue arr = JsonValue.OfArray();
            foreach (BackupEntry e in _ordered)
            {
                JsonValue j = JsonValue.OfObject();
                j.Set("path", JsonValue.OfString(e.Path));
                j.Set("backup", JsonValue.OfString(e.Backup));
                j.Set("existed", JsonValue.OfBool(e.Existed));
                arr.Add(j);
            }
            root.Set("entries", arr);
            File.WriteAllText(_manifestPath, JsonWriter.ToJson(root), new UTF8Encoding(false));
        }

        /// <summary>提交：删除备份目录（旧内容不再需要）。幂等。</summary>
        public void Commit()
        {
            if (Directory.Exists(_backupDir)) SafeDelete(_backupDir);
        }

        /// <summary>
        /// 回滚（可跨进程）：读 manifest 逐文件恢复，最后删备份目录。
        /// 返回恢复的文件数；无备份返回 0。坏 manifest 返回 -1（保留备份供人工处理）。
        /// </summary>
        public static int Rollback(string installDir)
        {
            string backupDir = BackupPathOf(installDir);
            if (string.IsNullOrEmpty(backupDir) || !Directory.Exists(backupDir)) return 0;
            string manifest = Path.Combine(backupDir, ManifestName);
            string filesDir = Path.Combine(backupDir, FilesDir);
            int restored = 0;
            try
            {
                if (File.Exists(manifest))
                {
                    JsonValue root = JsonParser.Parse(File.ReadAllText(manifest, Encoding.UTF8));
                    JsonValue arr = root == null ? null : root.Get("entries");
                    if (arr != null && arr.Kind == JsonValue.JsonKind.Array)
                    {
                        foreach (JsonValue j in arr.ArrayValue)
                        {
                            string path = j.GetString("path", string.Empty);
                            string bak = j.GetString("backup", string.Empty);
                            bool existed = j.GetBool("existed", false);
                            if (string.IsNullOrEmpty(path)) continue;
                            string full = Path.IsPathRooted(path) ? path : Path.Combine(installDir ?? string.Empty, path);
                            if (existed && !string.IsNullOrEmpty(bak))
                            {
                                string src = Path.Combine(filesDir, bak);
                                if (!File.Exists(src)) continue;
                                string dir = Path.GetDirectoryName(full);
                                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                                File.Copy(src, full, true);
                            }
                            else if (!existed && File.Exists(full))
                            {
                                File.Delete(full);
                            }
                            restored++;
                        }
                    }
                }
                SafeDelete(backupDir);
                return restored;
            }
            catch
            {
                // 回滚失败：保留备份目录供人工恢复，绝不吞掉现场。
                return -1;
            }
        }

        // ---------- 内部工具 ----------

        private static string Normalize(string p)
        {
            try { return Path.GetFullPath(p); }
            catch { return p.Replace('/', Path.DirectorySeparatorChar); }
        }

        /// <summary>相对安装目录的路径（在目录外则保留绝对路径）。</summary>
        private static string ToRelative(string full, string root)
        {
            if (string.IsNullOrEmpty(root)) return full;
            try
            {
                string f = Path.GetFullPath(full);
                string r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (f.StartsWith(r, StringComparison.OrdinalIgnoreCase) && f.Length > r.Length)
                    return f.Substring(r.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch { }
            return full;
        }

        /// <summary>备份文件相对 FilesDir 的路径。安装目录内保留相对结构；目录外做安全编码。</summary>
        private string BackupRelOf(string full)
        {
            string rel = ToRelative(full, _installDir);
            if (!Path.IsPathRooted(rel)) return rel;
            // installDir 外的文件：编码成安全文件名，避免备份目录越界。
            string name = rel.Replace(':', '_').Replace('/', '_').Replace(Path.DirectorySeparatorChar, '_');
            return "_external_" + name;
        }

        /// <summary>尽力删除目录（只读文件先去掉只读位）。抛出交由调用方处理。</summary>
        private static void SafeDelete(string dir)
        {
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(f, FileAttributes.Normal); }
                catch { /* 尽力而为 */ }
            }
            Directory.Delete(dir, true);
        }
    }
}
