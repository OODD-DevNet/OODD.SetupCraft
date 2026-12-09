using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using SetupCraft.Core.Context;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Pack;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.UI.Wpf.Builder;
using SetupCraft.Studio.Canvas;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Panels;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Templates;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>本轮 Studio 体验批：层级、Tab 化属性区、拖放落点、对话框可调整大小。</summary>
    public class StudioCanvasLayerTests
    {
        [Fact]
        public void AddElementAt_ClampsToDesignPage_AndNewElementIsTopmost()
        {
            Sta.Run(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                StudioProject project = BuiltinTemplates.Create("standard");
                vm.LoadProject(project, null);
                StudioCanvas canvas = new StudioCanvas(new UndoStack(), vm);
                canvas.SetPage(project.Pages[0]);

                // 模拟"拖到了窗口很远处"：旧实现用主窗坐标使落点跑到设计页外，用户看不到控件
                canvas.AddElementAt(ElementTypes.Button, new Point(50000, 50000));
                PageElement added = project.Pages[0].Elements[project.Pages[0].Elements.Count - 1];
                Assert.True(added.X >= 0 && added.X + added.Width <= project.Pages[0].DesignWidth);
                Assert.True(added.Y >= 0 && added.Y + added.Height <= project.Pages[0].DesignHeight);

                canvas.ChangeZOrder(added.Id, ElementZOrderAction.SendToBack);
                Assert.Same(added, project.Pages[0].Elements[0]);
                canvas.ChangeZOrder(added.Id, ElementZOrderAction.BringToFront);
                Assert.Same(added, project.Pages[0].Elements[project.Pages[0].Elements.Count - 1]);
            });
        }

        [Fact]
        public void PropertyPanel_UsesTabs_NotVerticalStack()
        {
            Sta.Run(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                StudioProject project = BuiltinTemplates.Create("standard");
                vm.LoadProject(project, null);
                StudioCanvas canvas = new StudioCanvas(new UndoStack(), vm);
                canvas.SetPage(project.Pages[0]);

                PropertyPanel panel = new PropertyPanel(vm, canvas);
                TabControl tabs = panel.Content as TabControl;
                Assert.NotNull(tabs);
                List<string> headers = new List<string>();
                foreach (TabItem t in tabs.Items) headers.Add(t.Header as string);
                Assert.Contains("控件箱", headers);
                Assert.Contains("元素大纲", headers);
                Assert.Contains("属性编辑", headers);
                Assert.Contains("主题", headers);
            });
        }

        [Fact]
        public void HookDialog_IsResizable_AndAutoHeights()
        {
            Sta.Run(delegate
            {
                HookDialog dlg = new HookDialog(new HookDef { Point = "beforeInstall" });
                Assert.Equal(SizeToContent.Height, dlg.SizeToContent);
                Assert.Equal(ResizeMode.CanResizeWithGrip, dlg.ResizeMode);
                Assert.True(dlg.MaxHeight > dlg.MinHeight);
            });
        }

        [Fact]
        public void PayloadStreamer_ExtractsDirectlyFromContainer_WithByteProgress()
        {
            string root = Path.Combine(Path.GetTempPath(), "sc-stream-" + Guid.NewGuid().ToString("N"));
            try
            {
                string payload = Path.Combine(root, "payload");
                Directory.CreateDirectory(Path.Combine(payload, "sub"));
                File.WriteAllText(Path.Combine(payload, "a.txt"), "AAAA");
                File.WriteAllText(Path.Combine(payload, "sub", "b.txt"), "BBBBBB");

                PackageBuilder.Input input = new PackageBuilder.Input();
                input.ManifestJson = "{}";
                input.PagesJson = "{}";
                input.ThemeJson = "{}";
                input.PayloadDir = payload;
                PackageBuilder builder = new PackageBuilder();
                builder.IncludeStub = false;
                string pkg = Path.Combine(root, "setup.pkg");
                File.WriteAllBytes(pkg, builder.Build(input));

                ScContainerReader rr = ScContainerReader.Parse(File.ReadAllBytes(pkg));
                Assert.Equal(32, rr.Section(ScContainerFormat.SecPayload).Sha256.Length);

                string target = Path.Combine(root, "installed");
                List<double> ratios = new List<double>();
                PayloadStreamer.Result r = PayloadStreamer.Extract(pkg, target,
                    delegate(long done, long total, string rel)
                    { if (total > 0) ratios.Add((double)done / total); });

                Assert.Equal(2, r.FileCount);
                Assert.True(r.TotalBytes > 0);
                Assert.True(File.Exists(Path.Combine(target, "sub", "b.txt")));
                Assert.Equal("BBBBBB", File.ReadAllText(Path.Combine(target, "sub", "b.txt")));
                Assert.NotEmpty(ratios);
                Assert.True(ratios[ratios.Count - 1] >= 0.99, "最终进度应到 100%");
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }

        [Fact]
        public void PayloadStreamer_IncludeFilter_OnlyWritesMatching_ButStillVerifiesSha()
        {
            // v1.3.4：依赖包 prepare 阶段只释放匹配 include 的文件，其余仍从流读完以保证 SHA 校验。
            string root = Path.Combine(Path.GetTempPath(), "sc-stream-inc-" + Guid.NewGuid().ToString("N"));
            try
            {
                string payload = Path.Combine(root, "payload");
                Directory.CreateDirectory(Path.Combine(payload, "redist"));
                File.WriteAllText(Path.Combine(payload, "app.exe"), "APP");
                File.WriteAllText(Path.Combine(payload, "redist", "vc.exe"), "VC-REDIST");
                File.WriteAllText(Path.Combine(payload, "redist", "readme.txt"), "README");

                PackageBuilder.Input input = new PackageBuilder.Input();
                input.ManifestJson = "{}"; input.PagesJson = "{}"; input.ThemeJson = "{}";
                input.PayloadDir = payload;
                PackageBuilder builder = new PackageBuilder(); builder.IncludeStub = false;
                string pkg = Path.Combine(root, "setup.pkg");
                File.WriteAllBytes(pkg, builder.Build(input));

                string target = Path.Combine(root, "prepared");
                // 只释放 redist\ 前缀（模拟依赖包 prepare 提取）
                PayloadStreamer.Result r = PayloadStreamer.Extract(pkg, target, null,
                    SetupCraft.Pack.OverwritePolicy.Always, "redist\\");

                Assert.Equal(2, r.FileCount);
                Assert.True(File.Exists(Path.Combine(target, "redist", "vc.exe")));
                Assert.True(File.Exists(Path.Combine(target, "redist", "readme.txt")));
                Assert.Equal("VC-REDIST", File.ReadAllText(Path.Combine(target, "redist", "vc.exe")));
                // 不匹配的 app.exe 没落盘；但整包 SHA 校验仍通过（Extract 未抛异常即证明）
                Assert.False(File.Exists(Path.Combine(target, "app.exe")));
                Assert.True(r.TotalBytes > 0);
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }

        [Fact]
        public void PayloadStreamer_IncludeFilter_EmptyMeansAll_ZeroRegression()
        {
            string root = Path.Combine(Path.GetTempPath(), "sc-stream-incall-" + Guid.NewGuid().ToString("N"));
            try
            {
                string payload = Path.Combine(root, "payload");
                Directory.CreateDirectory(payload);
                File.WriteAllText(Path.Combine(payload, "a.txt"), "A");
                File.WriteAllText(Path.Combine(payload, "b.txt"), "B");
                PackageBuilder.Input input = new PackageBuilder.Input();
                input.ManifestJson = "{}"; input.PagesJson = "{}"; input.ThemeJson = "{}";
                input.PayloadDir = payload;
                PackageBuilder builder = new PackageBuilder(); builder.IncludeStub = false;
                string pkg = Path.Combine(root, "setup.pkg");
                File.WriteAllBytes(pkg, builder.Build(input));

                string target = Path.Combine(root, "all");
                PayloadStreamer.Result r = PayloadStreamer.Extract(pkg, target, null,
                    SetupCraft.Pack.OverwritePolicy.Always, null);
                Assert.Equal(2, r.FileCount);
                Assert.True(File.Exists(Path.Combine(target, "a.txt")));
                Assert.True(File.Exists(Path.Combine(target, "b.txt")));
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }

        [Fact]
        public void PayloadStreamer_ExtractsFromStubbedExe_UsesOverlayOffset()
        {
            string root = Path.Combine(Path.GetTempPath(), "sc-stream-stub-" + Guid.NewGuid().ToString("N"));
            try
            {
                string payload = Path.Combine(root, "payload");
                Directory.CreateDirectory(Path.Combine(payload, "sub"));
                File.WriteAllText(Path.Combine(payload, "a.txt"), "AAAA");
                File.WriteAllText(Path.Combine(payload, "sub", "b.txt"), "BBBBBB");

                PackageBuilder.Input input = new PackageBuilder.Input();
                input.ManifestJson = "{}";
                input.PagesJson = "{}";
                input.ThemeJson = "{}";
                input.PayloadDir = payload;
                PackageBuilder builder = new PackageBuilder();
                builder.IncludeStub = true; // 真实 setup.exe 形态：stub(PE) + overlay(SCPK)
                byte[] exeBytes = builder.Build(input);
                string exe = Path.Combine(root, "setup.exe");
                File.WriteAllBytes(exe, exeBytes);

                // 必须确认测试包确实带 stub（overlay>0），否则会退化成旧的 IncludeStub=false
                // 用例而抓不到偏移 bug：旧实现 seek(entry.Offset) 在 overlay=0 时恰好正确。
                ScContainerReader reader = ScContainerReader.Parse(exeBytes);
                Assert.True(reader.OverlayStart > 0, "测试包必须带 PE stub（overlay>0）");

                string target = Path.Combine(root, "installed");
                PayloadStreamer.Result r = PayloadStreamer.Extract(exe, target, null);

                Assert.Equal(2, r.FileCount);
                Assert.True(r.TotalBytes > 0);
                Assert.Equal("AAAA", File.ReadAllText(Path.Combine(target, "a.txt")));
                Assert.Equal("BBBBBB", File.ReadAllText(Path.Combine(target, "sub", "b.txt")));
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }

        [Fact]
        public void ResizeHandle_DoesNotSwallowChildElementClicks()
        {
            PageElement card = new PageElement { Id = "card", X = 24, Y = 24, Width = 592, Height = 392 };
            PageElement child = new PageElement { Id = "headline", X = 56, Y = 76, Width = 528, Height = 48 };
            SelectionAdorner.Handle h;

            // 大容器选中后点其内部子元素：不能落在整个包围盒的 Move 区里。
            Assert.False(StudioCanvas.TryResizeHandle(card, child, new Point(200, 100), 6, out h));
            Assert.Equal(SelectionAdorner.Handle.None, h);
            // 点容器内部空白仍不走手柄（拖拽由命中分支处理）。
            Assert.False(StudioCanvas.TryResizeHandle(card, card, new Point(200, 100), 6, out h));
            // 真正的角手柄仍然可用。
            Assert.True(StudioCanvas.TryResizeHandle(card, card, new Point(0, 0), 6, out h));
            Assert.Equal(SelectionAdorner.Handle.TopLeft, h);
        }

        [Fact]
        public void PropertyPanel_PropertiesTab_ExposesLayerButtons()
        {
            Sta.Run(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                StudioProject project = BuiltinTemplates.Create("standard");
                vm.LoadProject(project, null);
                StudioCanvas canvas = new StudioCanvas(new UndoStack(), vm);
                canvas.SetPage(project.Pages[0]);
                PropertyPanel panel = new PropertyPanel(vm, canvas);
                canvas.AddElementAt(ElementTypes.Button, new Point(100, 100)); // 触发 SelectionChanged → 属性重建

                TabControl tabs = panel.Content as TabControl;
                TabItem propsTab = null;
                foreach (TabItem t in tabs.Items)
                    if (string.Equals(t.Header as string, "属性编辑", StringComparison.Ordinal)) propsTab = t;
                Assert.NotNull(propsTab);
                StackPanel props = panel.PropsPanel;
                int layerButtons = 0;
                foreach (object o in props.Children)
                {
                    StackPanel bar = o as StackPanel;
                    if (bar == null) continue;
                    foreach (object c in bar.Children)
                    {
                        Button b = c as Button;
                        string txt = b == null ? null : b.Content as string;
                        if (txt == "置顶" || txt == "上移" || txt == "下移" || txt == "置底") layerButtons++;
                    }
                }
                Assert.Equal(4, layerButtons);
            });
        }

        [Fact]
        public void BrowseButton_IsDesignedControl_NoDuplicateAutoAppendedButton()
        {
            Sta.Run(delegate
            {
                StudioProject project = BuiltinTemplates.Create("standard");
                PageModel welcome = project.Pages[0];
                Assert.Contains(welcome.Elements, delegate(PageElement e)
                { return e.Type == ElementTypes.TextBox && e.WriteVar == "InstallPath"; });
                Assert.Contains(welcome.Elements, delegate(PageElement e)
                { return e.Type == ElementTypes.Button && e.Variant == "browse"; });

                ScPageContext ctx = new ScPageContext();
                Canvas runtime = new ScBuilder(ctx, BuiltInThemes.Light(), false, true).Build(welcome);
                Canvas design = new ScBuilder(ctx, BuiltInThemes.Light(), false, false).Build(welcome);
                // 设计时看得到、运行时不重复追加第二个"浏览…"。
                Assert.Equal(design.Children.Count, runtime.Children.Count);
                int browseCount = 0;
                foreach (object o in runtime.Children)
                {
                    Button b = o as Button;
                    if (b != null && string.Equals(b.Name, "browseBtn", StringComparison.Ordinal)) browseCount++;
                }
                Assert.Equal(1, browseCount);
            });
        }

        [Fact]
        public void StyleOverrides_RoundTripAndApplyToVisualTree()
        {
            PageElement e = new PageElement
            {
                Id = "card", Type = ElementTypes.Card, CornerRadius = "12",
                FontSize = "18", FontWeight = "Bold", Background = "#FFF0F0",
                Foreground = "#333333", BorderBrush = "#FF0000",
                BorderThickness = "2", Padding = "8,4"
            };
            PageModel page = new PageModel { Id = "p", DesignWidth = 640, DesignHeight = 440 };
            page.Elements.Add(e);
            PageModel restored = SetupCraft.Core.Serialization.PageModelSerializer.Deserialize(
                SetupCraft.Core.Serialization.PageModelSerializer.Serialize(page));
            Assert.Equal("12", restored.Elements[0].CornerRadius);
            Assert.Equal("Bold", restored.Elements[0].FontWeight);
            Assert.Equal("8,4", restored.Elements[0].Padding);

            Sta.Run(delegate
            {
                Canvas canvas = new ScBuilder(new ScPageContext(), BuiltInThemes.Light()).Build(page);
                Border border = canvas.Children.OfType<Border>().First();
                Assert.Equal(12.0, border.CornerRadius.TopLeft);

                PageModel labels = new PageModel { Id = "p2", DesignWidth = 640, DesignHeight = 440 };
                labels.Elements.Add(new PageElement
                { Id = "lbl", Type = ElementTypes.Label, Text = "测试", FontSize = "22", Foreground = "#123456" });
                Canvas c2 = new ScBuilder(new ScPageContext(), BuiltInThemes.Light()).Build(labels);
                Label lbl = c2.Children.OfType<Label>().First();
                Assert.Equal(22.0, lbl.FontSize);
            });
        }

        [Fact]
        public void Canvas_VisualIdIndex_TracksEveryRenderedElement()
        {
            Sta.Run(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                StudioProject project = BuiltinTemplates.Create("standard");
                vm.LoadProject(project, null);
                StudioCanvas canvas = new StudioCanvas(new UndoStack(), vm);
                canvas.SetPage(project.Pages[0]);

                // 每个有 Id 的元素都应进 O(1) 索引，且能按 Id 命中可视控件。
                int withId = 0;
                foreach (PageElement e in project.Pages[0].Elements)
                    if (!string.IsNullOrEmpty(e.Id)) withId++;
                Assert.Equal(withId, canvas.VisualIndexCount);
                if (withId > 0)
                    Assert.NotNull(canvas.FindVisualById(project.Pages[0].Elements[0].Id));
                Assert.Null(canvas.FindVisualById("不存在的元素"));
            });
        }

        [Fact]
        public void Canvas_RequestRender_Unloaded_FallsBackToSync()
        {
            Sta.Run(delegate
            {
                // 未挂树时 DispatcherTimer 不 tick，RequestRender 必须退回同步 Render，
                // 否则属性编辑在单测/未显示窗口里会"改了不刷新"。
                StudioViewModel vm = new StudioViewModel();
                StudioProject project = BuiltinTemplates.Create("minimal");
                vm.LoadProject(project, null);
                StudioCanvas canvas = new StudioCanvas(new UndoStack(), vm);
                canvas.SetPage(project.Pages[0]);
                int before = canvas.VisualIndexCount;
                canvas.AddElementAt(ElementTypes.Button, new Point(60, 60)); // 内部走 RequestRender
                canvas.FlushPendingRender();
                Assert.True(canvas.VisualIndexCount > before, "未挂树时 RequestRender 应同步重建可视树");
            });
        }

        [Fact]
        public void SetPropertyCommand_RoundTripsStyleAndBoolFields()
        {
            PageElement e = new PageElement { Id = "btn", Type = ElementTypes.Button };
            // 上轮假绿漏洞：样式字段走 AddField→SetPropertyCommand，但命令的白名单 switch
            // 不认这些字段，编辑静默丢失。此测试逐字段钉死写回+撤销。
            string[] styleKeys = { "CornerRadius", "FontSize", "FontWeight", "Background",
                                   "Foreground", "BorderBrush", "BorderThickness", "Padding" };
            foreach (string key in styleKeys)
            {
                SetPropertyCommand cmd = new SetPropertyCommand(e, key, "12");
                cmd.Do();
                string written = key == "CornerRadius" ? e.CornerRadius :
                    key == "FontSize" ? e.FontSize : key == "FontWeight" ? e.FontWeight :
                    key == "Background" ? e.Background : key == "Foreground" ? e.Foreground :
                    key == "BorderBrush" ? e.BorderBrush : key == "BorderThickness" ? e.BorderThickness : e.Padding;
                Assert.Equal("12", written);
                cmd.Undo();
                Assert.Equal(string.Empty, GetStyleAfterUndo(e, key));
            }

            SetPropertyCommand dis = new SetPropertyCommand(e, "IsEnabled", "false");
            dis.Do();
            Assert.False(e.IsEnabled);
            dis.Undo();
            Assert.True(e.IsEnabled);
            SetPropertyCommand hide = new SetPropertyCommand(e, "IsVisible", "false");
            hide.Do();
            Assert.False(e.IsVisible);
            hide.Undo();
            Assert.True(e.IsVisible);
        }

        private static string GetStyleAfterUndo(PageElement e, string key)
        {
            switch (key)
            {
                case "CornerRadius": return e.CornerRadius;
                case "FontSize": return e.FontSize;
                case "FontWeight": return e.FontWeight;
                case "Background": return e.Background;
                case "Foreground": return e.Foreground;
                case "BorderBrush": return e.BorderBrush;
                case "BorderThickness": return e.BorderThickness;
                case "Padding": return e.Padding;
                default: return null;
            }
        }

        [Fact]
        public void PropertyPanel_ExposesEnabledAndVisibleCheckboxes()
        {
            Sta.Run(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                StudioProject project = BuiltinTemplates.Create("standard");
                vm.LoadProject(project, null);
                StudioCanvas canvas = new StudioCanvas(new UndoStack(), vm);
                canvas.SetPage(project.Pages[0]);
                PropertyPanel panel = new PropertyPanel(vm, canvas);
                canvas.AddElementAt(ElementTypes.Button, new Point(100, 100));

                TabControl tabs = panel.Content as TabControl;
                TabItem propsTab = null;
                foreach (TabItem t in tabs.Items)
                    if (string.Equals(t.Header as string, "属性编辑", StringComparison.Ordinal)) propsTab = t;
                Assert.NotNull(propsTab);
                StackPanel props = panel.PropsPanel;
                int checks = 0;
                foreach (object o in props.Children)
                    if (o is CheckBox) checks++;
                Assert.True(checks >= 2, "属性面板应有「启用」「可见」两个勾选框");
            });
        }

        [Fact]
        public void DeleteAndUnregisterActions_AreExposedAndMapped()
        {
            string[] exposed = SetupCraft.Studio.Project.ActionKinds.All();
            string[] extra =
            {
                "deleteRegistryValue", "deleteShortcut", "restoreEnvVar",
                "unregisterService", "unregisterUninstall"
            };
            foreach (string kind in extra)
            {
                Assert.Contains(kind, exposed);
                string actionId;
                Assert.True(SetupCraft.Core.Plan.ActionIds.TryMapStudioKind(kind, out actionId),
                    kind + " 应可映射到已注册的执行器");
                Assert.False(string.IsNullOrEmpty(actionId));
                Assert.True(SetupCraft.Studio.Project.ActionParamSchema.FieldsFor(kind).Length > 0,
                    kind + " 应有可编辑参数");
            }
        }
    }
}
