using System;
using System.Collections.Generic;
using System.IO;

namespace SetupCraft.Studio.Ui
{
    /// <summary>
    /// 混选窗口的纯逻辑模型（不依赖任何 WPF 控件，便于 headless 单测）：
    /// 枚举某目录下的「文件 + 文件夹」候选项，并维护一个跨目录累积的勾选集合。
    /// 解决标准 OpenFileDialog「双击文件夹只能进入、无法选中文件夹本身」的固有限制。
    /// </summary>
    public sealed class MixedPathPickerModel
    {
        /// <summary>一个候选项：文件或文件夹。</summary>
        public sealed class Entry
        {
            public string Path { get; private set; }
            public string Name { get; private set; }
            public bool IsDirectory { get; private set; }

            public Entry(string path, string name, bool isDirectory)
            {
                Path = path;
                Name = name;
                IsDirectory = isDirectory;
            }
        }

        // Windows 路径大小写不敏感；用 OrdinalIgnoreCase 保证同一路径不会重复勾选。
        private readonly HashSet<string> _selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 枚举目录项：文件夹在前、文件在后，各自按名称排序。
        /// 目录不存在 / 无权限 / IO 异常一律返回已枚举部分，不向外抛（对话框不能因一个坏目录崩溃）。
        /// </summary>
        public static List<Entry> ListEntries(string directory)
        {
            List<Entry> result = new List<Entry>();
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return result;
            try
            {
                string[] dirs = Directory.GetDirectories(directory);
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                foreach (string d in dirs)
                    result.Add(new Entry(d, Path.GetFileName(d), true));
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            try
            {
                string[] files = Directory.GetFiles(directory);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (string f in files)
                    result.Add(new Entry(f, Path.GetFileName(f), false));
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            return result;
        }

        /// <summary>逻辑驱动器根目录（供左侧目录树的「此电脑」层）。异常一律吞。</summary>
        public static string[] ListDrives()
        {
            try
            {
                string[] drives = Directory.GetLogicalDrives();
                Array.Sort(drives, StringComparer.OrdinalIgnoreCase);
                return drives;
            }
            catch (Exception) { return new string[0]; }
        }

        /// <summary>某目录下的直接子目录（供左侧目录树按需展开，只列目录不列文件）。</summary>
        public static string[] ListSubDirectories(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return new string[0];
            try
            {
                string[] dirs = Directory.GetDirectories(directory);
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                return dirs;
            }
            catch (UnauthorizedAccessException) { return new string[0]; }
            catch (IOException) { return new string[0]; }
        }

        /// <summary>当前已勾选数量（跨所有浏览过的目录）。</summary>
        public int SelectedCount { get { return _selected.Count; } }

        public bool IsSelected(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            return _selected.Contains(Normalize(path));
        }

        /// <summary>设置或翻转某个路径的勾选态，返回操作后的勾选态。</summary>
        public bool Toggle(string path, bool? isChecked)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string key = Normalize(path);
            bool want = isChecked.HasValue ? isChecked.Value : !_selected.Contains(key);
            if (want) _selected.Add(key); else _selected.Remove(key);
            return want;
        }

        public void Clear()
        {
            _selected.Clear();
        }

        /// <summary>已勾选路径快照（绝对路径，排序后返回）。</summary>
        public string[] Snapshot()
        {
            List<string> list = new List<string>(_selected);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list.ToArray();
        }

        /// <summary>归一化：绝对路径 + 去掉末尾斜杠（根目录 "C:\" 保留）。</summary>
        private static string Normalize(string path)
        {
            string full = Path.GetFullPath(path);
            if (full.Length > 3 &&
                (full[full.Length - 1] == Path.DirectorySeparatorChar ||
                 full[full.Length - 1] == Path.AltDirectorySeparatorChar))
                full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full;
        }
    }
}
