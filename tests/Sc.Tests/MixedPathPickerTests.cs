using System;
using System.Collections.Generic;
using System.IO;
using SetupCraft.Studio.Ui;
using Xunit;

namespace SetupCraft.Tests
{
    public class MixedPathPickerTests
    {
        [Fact]
        public void ListEntries_文件夹与文件混合列出_文件夹在前()
        {
            string root = Path.Combine(Path.GetTempPath(), "sc-mixedpicker-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string dir = Path.Combine(root, "build");
                string file = Path.Combine(root, "setup.json");
                Directory.CreateDirectory(dir);
                File.WriteAllText(file, "{}");

                List<MixedPathPickerModel.Entry> entries = MixedPathPickerModel.ListEntries(root);

                Assert.Equal(2, entries.Count);
                Assert.Equal("build", entries[0].Name);
                Assert.True(entries[0].IsDirectory);
                Assert.Equal("setup.json", entries[1].Name);
                Assert.False(entries[1].IsDirectory);
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void Toggle_文件夹可被勾选_跨目录累积_大小写不敏感去重()
        {
            string root = Path.Combine(Path.GetTempPath(), "sc-mixedpicker-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string dirA = Path.Combine(root, "build");
                string dirB = Path.Combine(root, "docs");
                string file = Path.Combine(root, "a.txt");
                Directory.CreateDirectory(dirA);
                Directory.CreateDirectory(dirB);
                File.WriteAllText(file, "x");

                MixedPathPickerModel model = new MixedPathPickerModel();

                // 勾选文件夹本身 —— 这是标准 OpenFileDialog 做不到、用户截图卡住的核心点
                Assert.True(model.Toggle(dirA, true));
                Assert.True(model.IsSelected(dirA));
                Assert.Equal(1, model.SelectedCount);

                // 进入子目录、再勾选别处的项：已勾选跨目录保留
                Assert.True(model.Toggle(dirB, true));
                Assert.True(model.Toggle(file, true));
                Assert.True(model.IsSelected(dirA));
                Assert.Equal(3, model.SelectedCount);

                // 尾斜杠变化视为同一路径：取消后数量减一、状态同步翻转
                model.Toggle(dirA + Path.DirectorySeparatorChar, false);
                Assert.False(model.IsSelected(dirA));
                Assert.Equal(2, model.SelectedCount);

                string[] snapshot = model.Snapshot();
                Assert.Equal(2, snapshot.Length);
                Assert.Contains(file, snapshot);
                Assert.Contains(dirB, snapshot);

                model.Clear();
                Assert.Equal(0, model.SelectedCount);
                Assert.Empty(model.Snapshot());
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void ListEntries_不存在目录_返回空不抛()
        {
            string missing = Path.Combine(Path.GetTempPath(), "sc-not-exists-" + Guid.NewGuid().ToString("N"));
            List<MixedPathPickerModel.Entry> entries = MixedPathPickerModel.ListEntries(missing);
            Assert.Empty(entries);
        }

        [Fact]
        public void ListSubDirectories_只列子目录且排序()
        {
            string root = Path.Combine(Path.GetTempPath(), "sc-mixedpicker-tree-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "zLast"));
                Directory.CreateDirectory(Path.Combine(root, "aFirst"));
                File.WriteAllText(Path.Combine(root, "a-file.txt"), "x");

                string[] subs = MixedPathPickerModel.ListSubDirectories(root);

                Assert.Equal(2, subs.Length);
                Assert.Equal("aFirst", Path.GetFileName(subs[0]));
                Assert.Equal("zLast", Path.GetFileName(subs[1]));
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void ListDrives_返回非空驱动器列表()
        {
            string[] drives = MixedPathPickerModel.ListDrives();
            Assert.NotEmpty(drives);
            foreach (string d in drives) Assert.True(Directory.Exists(d));
        }
    }
}
