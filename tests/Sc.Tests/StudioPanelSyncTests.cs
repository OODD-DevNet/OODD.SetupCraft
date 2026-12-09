using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Panels;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// Studio 设计态编辑入口同步回归（本轮运行时新增功能对应 UI 入口）：
    /// - #5 完成后运行（ProjectSettingsPanel）
    /// - #32 分架构 payload（PayloadPanel）
    /// - #2 阶段编排 Phase（ActionParamsDialog + UpdateActionParamsCommand）
    /// 用反射拿私有字段是内部白盒测试：钉死"模型字段 ↔ 面板控件"双向绑定，防止以后字段改了 UI 忘改。
    /// </summary>
    public class StudioPanelSyncTests
    {
        private static FieldInfo F(object o, string name)
        {
            return o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        }

        private static void SetText(object panel, string field, string value)
        {
            TextBox tb = (TextBox)F(panel, field).GetValue(panel);
            tb.Text = value;
        }

        private static string GetText(object panel, string field)
        {
            return ((TextBox)F(panel, field).GetValue(panel)).Text;
        }

        [Fact]
        public void ProjectSettingsPanel_完成后运行_Load显示_OnSave写回()
        {
            Sta.Run(delegate
            {
                StudioProject p = new StudioProject();
                p.RunAfterFinishPath = "{InstallDir}\\app.exe";
                p.RunAfterFinishArgs = "--mini";
                p.RunAfterFinishWorkDir = "{InstallDir}";
                StudioViewModel vm = new StudioViewModel();
                vm.LoadProject(p, "x");

                ProjectSettingsPanel panel = new ProjectSettingsPanel(vm);
                Assert.Equal("{InstallDir}\\app.exe", GetText(panel, "_runAfterPath"));
                Assert.Equal("--mini", GetText(panel, "_runAfterArgs"));
                Assert.Equal("{InstallDir}", GetText(panel, "_runAfterWorkDir"));

                SetText(panel, "_runAfterPath", "C:\\tools\\x.exe");
                SetText(panel, "_runAfterArgs", "/silent");
                SetText(panel, "_runAfterWorkDir", "C:\\tools");
                MethodInfo onSave = panel.GetType().GetMethod("OnSave", BindingFlags.Instance | BindingFlags.NonPublic);
                onSave.Invoke(panel, new object[] { panel, null });

                Assert.Equal("C:\\tools\\x.exe", p.RunAfterFinishPath);
                Assert.Equal("/silent", p.RunAfterFinishArgs);
                Assert.Equal("C:\\tools", p.RunAfterFinishWorkDir);
            });
        }

        [Fact]
        public void ProjectSettingsPanel_分类导航_只显示当前一类且保存栏常驻()
        {
            Sta.Run(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                vm.LoadProject(new StudioProject(), "x");
                ProjectSettingsPanel panel = new ProjectSettingsPanel(vm);

                ListBox nav = (ListBox)F(panel, "_nav").GetValue(panel);
                ContentControl host = (ContentControl)F(panel, "_pageHost").GetValue(panel);
                System.Collections.IList pages = (System.Collections.IList)F(panel, "_pages").GetValue(panel);

                Assert.Equal(5, nav.Items.Count);
                Assert.Same(pages[0], host.Content);
                nav.SelectedIndex = 2;
                Assert.Same(pages[2], host.Content);
                nav.SelectedIndex = 4;
                Assert.Same(pages[4], host.Content);
            });
        }

        [Fact]
        public void PayloadPanel_AddPayloadPaths_MixedBatch_DedupesAndNotifies()
        {
            Sta.Run(delegate
            {
                string root = Path.Combine(Path.GetTempPath(), "sc-payload-panel-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(root);
                try
                {
                    string dir = Path.Combine(root, "App");
                    string file = Path.Combine(root, "readme.txt");
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(file, "readme");

                    StudioProject p = new StudioProject();
                    StudioViewModel vm = new StudioViewModel();
                    vm.LoadProject(p, "x");
                    PayloadPanel panel = new PayloadPanel(vm);
                    ListBox list = (ListBox)F(panel, "_list").GetValue(panel);

                    int changes = 0;
                    EventHandler handler = delegate(object s, EventArgs e) { changes++; };
                    vm.ProjectChanged += handler;
                    try
                    {
                        MethodInfo add = panel.GetType().GetMethod("AddPayloadPaths", BindingFlags.Instance | BindingFlags.NonPublic);
                        add.Invoke(panel, new object[] { new string[] { dir, file, dir, Path.Combine(root, "missing") } });

                        Assert.Equal(2, p.PayloadSources.Count);
                        Assert.Equal(2, list.Items.Count);
                        Assert.True(changes >= 1);

                        list.SelectAll();
                        MethodInfo remove = panel.GetType().GetMethod("OnRemove", BindingFlags.Instance | BindingFlags.NonPublic);
                        remove.Invoke(panel, new object[] { panel, null });
                        Assert.Empty(p.PayloadSources);
                        Assert.Empty(list.Items);
                    }
                    finally { vm.ProjectChanged -= handler; }
                }
                finally { try { Directory.Delete(root, true); } catch { } }
            });
        }

        [Fact]
        public void PayloadPanel_分架构_Load显示_保存写回()
        {
            Sta.Run(delegate
            {
                StudioProject p = new StudioProject();
                p.PayloadByArch["x64"] = "D:\\bin\\x64";
                p.PayloadByArch["arm64"] = "D:\\bin\\arm; D:\\res";
                StudioViewModel vm = new StudioViewModel();
                vm.LoadProject(p, "x");

                PayloadPanel panel = new PayloadPanel(vm);
                Assert.Equal("D:\\bin\\x64", GetText(panel, "_archX64"));
                Assert.Equal("D:\\bin\\arm; D:\\res", GetText(panel, "_archArm64"));
                Assert.Equal(string.Empty, GetText(panel, "_archX86"));

                SetText(panel, "_archX86", "D:\\bin\\x86");
                MethodInfo onSaveArch = panel.GetType().GetMethod("OnSaveArch", BindingFlags.Instance | BindingFlags.NonPublic);
                onSaveArch.Invoke(panel, new object[] { panel, null });

                Assert.Equal("D:\\bin\\x64", p.PayloadByArch["x64"]);
                Assert.Equal("D:\\bin\\x86", p.PayloadByArch["x86"]);
                Assert.Equal("D:\\bin\\arm; D:\\res", p.PayloadByArch["arm64"]);
            });
        }

        [Fact]
        public void ActionParamsDialog_阶段下拉_写回副本()
        {
            Sta.Run(delegate
            {
                InstallAction a = new InstallAction();
                a.Id = "a1";
                a.Kind = "copyFiles";
                a.Phase = PhasePolicy.Install;
                a.Params["source"] = "C:\\a";

                ActionParamsDialog dlg = new ActionParamsDialog(a);
                Dictionary<string, UIElement> fields = (Dictionary<string, UIElement>)F(dlg, "_fields").GetValue(dlg);
                ComboBox phase = (ComboBox)fields["__phase"];
                phase.Text = PhasePolicy.Finalize;
                MethodInfo onOk = dlg.GetType().GetMethod("OnOk", BindingFlags.Instance | BindingFlags.NonPublic);
                try { onOk.Invoke(dlg, new object[] { dlg, null }); }
                catch (TargetInvocationException tie)
                {
                    // OnOk 末尾设置 DialogResult，未 ShowDialog 的窗口会抛；字段写回在它之前已完成。
                    Assert.IsType<InvalidOperationException>(tie.InnerException);
                }

                Assert.Equal(PhasePolicy.Finalize, a.Phase);
            });
        }

        [Fact]
        public void PrerequisiteDialog_七字段_Load显示_OnOk写回活对象()
        {
            Sta.Run(delegate
            {
                Prerequisite pre = new Prerequisite();
                pre.Id = "vc";
                pre.Name = "VC++ 运行库";
                pre.When = "VcMissing == true";
                pre.PayloadPath = "redist\\vc.exe";
                pre.InstallCommand = "vc.exe /install /quiet";
                pre.SuccessCodes = "0,3010";
                pre.RequiresRestart = true;

                PrerequisiteDialog dlg = new PrerequisiteDialog(pre);
                Assert.Equal("vc", GetText(dlg, "_id"));
                Assert.Equal("VcMissing == true", GetText(dlg, "_when"));
                Assert.Equal("redist\\vc.exe", GetText(dlg, "_payload"));
                Assert.Equal("vc.exe /install /quiet", GetText(dlg, "_command"));
                Assert.Equal("0,3010", GetText(dlg, "_success"));
                Assert.True(((System.Windows.Controls.CheckBox)F(dlg, "_restart").GetValue(dlg)).IsChecked == true);

                SetText(dlg, "_id", "dotnet");
                SetText(dlg, "_name", ".NET Runtime");
                SetText(dlg, "_when", "NetMissing == true");
                SetText(dlg, "_payload", "redist\\dotnet.exe");
                SetText(dlg, "_command", "dotnet.exe /install");
                SetText(dlg, "_success", "");
                ((System.Windows.Controls.CheckBox)F(dlg, "_restart").GetValue(dlg)).IsChecked = false;
                MethodInfo onOk = dlg.GetType().GetMethod("OnOk", BindingFlags.Instance | BindingFlags.NonPublic);
                try { onOk.Invoke(dlg, new object[] { dlg, null }); }
                catch (TargetInvocationException tie)
                {
                    Assert.IsType<InvalidOperationException>(tie.InnerException); // 未 ShowDialog 的窗口设 DialogResult 抛
                }

                Assert.Equal("dotnet", pre.Id);
                Assert.Equal(".NET Runtime", pre.Name);
                Assert.Equal("NetMissing == true", pre.When);
                Assert.Equal("redist\\dotnet.exe", pre.PayloadPath);
                Assert.Equal("dotnet.exe /install", pre.InstallCommand);
                Assert.Equal("0,3010", pre.SuccessCodes); // 空成功码回填默认
                Assert.False(pre.RequiresRestart);
            });
        }

        [Fact]
        public void PrerequisitesPanel_上下移_改模型顺序()
        {
            Sta.Run(delegate
            {
                StudioProject p = new StudioProject();
                Prerequisite a = new Prerequisite { Id = "a", Name = "A" };
                Prerequisite b = new Prerequisite { Id = "b", Name = "B" };
                p.Prerequisites.Add(a);
                p.Prerequisites.Add(b);
                StudioViewModel vm = new StudioViewModel();
                vm.LoadProject(p, "x");

                PrerequisitesPanel panel = new PrerequisitesPanel(vm);
                ListBox list = (ListBox)F(panel, "_list").GetValue(panel);
                Assert.Equal(2, list.Items.Count);

                // 选中第 2 项后上移 → 模型顺序 B,A
                list.SelectedIndex = 1;
                MethodInfo up = panel.GetType().GetMethod("OnMoveUp", BindingFlags.Instance | BindingFlags.NonPublic);
                up.Invoke(panel, new object[] { panel, null });
                Assert.Same(b, p.Prerequisites[0]);
                Assert.Same(a, p.Prerequisites[1]);
                Assert.Equal(0, list.SelectedIndex);

                // 再下移还原
                MethodInfo down = panel.GetType().GetMethod("OnMoveDown", BindingFlags.Instance | BindingFlags.NonPublic);
                down.Invoke(panel, new object[] { panel, null });
                Assert.Same(a, p.Prerequisites[0]);
                Assert.Same(b, p.Prerequisites[1]);
            });
        }

        [Fact]
        public void UpdateActionParamsCommand_Phase_Do撤销还原()
        {
            StudioProject p = new StudioProject();
            InstallAction a = new InstallAction();
            a.Id = "a1";
            a.Kind = "copyFiles";
            a.Phase = PhasePolicy.Install;
            p.Actions.Add(a);

            Dictionary<string, string> np = new Dictionary<string, string>();
            np["source"] = "C:\\new";
            UpdateActionParamsCommand cmd = new UpdateActionParamsCommand(p, a, np, string.Empty, false, PhasePolicy.Prepare);
            cmd.Do();
            Assert.Equal(PhasePolicy.Prepare, a.Phase);
            Assert.Equal("C:\\new", a.Params["source"]);
            cmd.Undo();
            Assert.Equal(PhasePolicy.Install, a.Phase);
            Assert.False(a.Params.ContainsKey("source"));
        }
    }
}
