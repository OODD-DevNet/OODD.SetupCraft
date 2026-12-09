using System;
using System.Collections.Generic;
using System.IO;
using SetupCraft.Core.Install;
using SetupCraft.Install;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>v2.2 双轨卸载（exe + bat 应急）纯函数单测。</summary>
    public class EmergencyUninstallTests
    {
        private static InstallContext Ctx(string installDir, params string[] copied)
        {
            InstallContext c = new InstallContext();
            c.Set("InstallPath", installDir);
            c.Set("__copied_c1", string.Join(";", copied));
            return c;
        }

        [Fact]
        public void BuildFileList_RelativeDedup_And_RejectsOutsideInstallDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc-emergency-test-" + Guid.NewGuid().ToString("N"));
            InstallContext c = Ctx(dir,
                Path.Combine(dir, "b.txt"),
                Path.Combine(dir, "sub", "a.dll"),
                Path.Combine(dir, "b.txt"),                       // 去重（两个 key 间）
                Path.Combine(Path.GetTempPath(), "outside.txt")); // 安装目录外不删
            c.Set("__copied_id_c2", Path.Combine(dir, "b.txt"));

            List<string> list = EmergencyUninstall.BuildFileList(c, dir);
            Assert.Equal(2, list.Count);
            Assert.DoesNotContain(Path.GetTempPath(), list[0]);
            Assert.Contains("b.txt", list);
            Assert.Contains(Path.Combine("sub", "a.dll").Replace('/', '\\'), list);
        }

        [Fact]
        public void BuildBat_ExeFirst_ThenEmergencyFallback()
        {
            UninstallManifest m = new UninstallManifest();
            m.AppName = "MyApp";
            UninstallManifest.UninstallStep arp = new UninstallManifest.UninstallStep();
            arp.RollbackAction = "UnregisterUninstall";
            arp.Args["id"] = "MyApp-1.0";
            m.Steps.Add(arp);
            m.Exclude.Add("data\\user.ini"); // 有用户数据保留 → 禁止整目录递归删

            string bat = EmergencyUninstall.BuildBat(m, new List<string> { "app.exe", "data\\user.ini" });
            Assert.Contains("if not exist \"%UDIR%uninstall.exe\" goto SC_EMERGENCY", bat);
            Assert.Contains("\"%UDIR%uninstall.exe\" /S \"%UDIR%\"", bat);
            Assert.Contains(":SC_EMERGENCY", bat);
            Assert.Contains(EmergencyUninstall.FileListName, bat);
            Assert.Contains("HKCU\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\MyApp-1.0", bat);
            Assert.Contains("-EncodedCommand", bat); // 末期清理延迟到进程外，bat 不自删
            Assert.DoesNotContain("rmdir /s /q", bat); // 有 Exclude 时绝不整目录删
        }

        [Fact]
        public void BuildBat_NoExclude_UsesWholeDirCleanup_AndSelfDelete()
        {
            UninstallManifest m = new UninstallManifest();
            m.AppName = "MyApp";
            string bat = EmergencyUninstall.BuildBat(m, new List<string> { "app.exe" });
            Assert.Contains("start \"\" /min powershell.exe", bat);
            Assert.Contains("-EncodedCommand", bat);
            Assert.DoesNotContain("del /f /q \"%~f0\"", bat); // 自删走进程外，避免尾部命令丢失
            Assert.Contains(EmergencyUninstall.LogName, bat);
            Assert.Contains("Uninstall\\MyApp", bat); // 无步骤时回退 AppName
        }

        [Fact]
        public void Write_CreatesBatAndFileList()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc-emergency-write-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                UninstallManifest m = new UninstallManifest();
                m.AppName = "MyApp";
                m.InstallDir = dir;
                InstallContext c = Ctx(dir, Path.Combine(dir, "app.exe"));
                EmergencyUninstall.Write(m, c, dir);

                string batPath = Path.Combine(dir, EmergencyUninstall.BatName);
                string listPath = Path.Combine(dir, EmergencyUninstall.FileListName);
                Assert.True(File.Exists(batPath));
                Assert.True(File.Exists(listPath));
                Assert.Contains("app.exe", File.ReadAllText(listPath));
                Assert.Contains(":SC_EMERGENCY", File.ReadAllText(batPath));
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
