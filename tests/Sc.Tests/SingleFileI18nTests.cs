using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SetupCraft.Core.Context;
using SetupCraft.Core.Model;
using SetupCraft.Core.Text;
using SetupCraft.Pack;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.UI.Wpf.Builder;
using SetupCraft.Studio.Panels;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Templates;
using SetupCraft.Studio.Ui;
using Xunit;

namespace SetupCraft.Tests
{
    [CollectionDefinition("ScLocalization")]
    public class ScLocalizationCollection { }

    /// <summary>
    /// 单文件交付 + 工程内多语言 + 左导航回归：
    /// 1. 多语言表随 setupcraft.json 往返；
    /// 2. 构建直接把 I18n 写进 I18N 区段，不依赖外部 i18n.json；
    /// 3. 交付目录根只有 setup.exe，工程副本/报告进 _build 子目录；
    /// 4. 右侧 Tab 用左侧竖排导航。
    /// </summary>
    [Collection("ScLocalization")]
    public class SingleFileI18nTests
    {
        [Fact]
        public void StudioProject_I18n_RoundTrips()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            p.I18n["en"] = new Dictionary<string, string>
            {
                { "下一步", "Next" }, { "欢迎使用", "Welcome" }
            };
            p.I18n["ja"] = new Dictionary<string, string> { { "下一步", "次へ" } };

            StudioProject restored = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(p));
            Assert.Equal("Next", restored.I18n["en"]["下一步"]);
            Assert.Equal("次へ", restored.I18n["ja"]["下一步"]);
        }

        [Fact]
        public void Build_EmbedsI18nFromProject_NoLooseFileNeeded()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            p.I18n["en"] = new Dictionary<string, string> { { "欢迎使用", "Welcome" } };
            string outDir = Path.Combine(Path.GetTempPath(), "sc-i18n-" + Guid.NewGuid().ToString("N"));
            try
            {
                StudioBuildService.Result r = StudioBuildService.Build(p, outDir);
                Assert.True(r.Ok, r.Message);
                // 产物目录根不应有任何 i18n.json
                Assert.False(File.Exists(Path.Combine(outDir, "i18n.json")));

                string pkg = Path.Combine(outDir, "setup.pkg");
                ScContainerReader reader = ScContainerReader.Open(pkg);
                Assert.True(reader.HasSection(ScContainerFormat.SecI18n));
                string text = reader.ReadText(ScContainerFormat.SecI18n, true);
                Assert.Contains("Welcome", text);
                Assert.Contains("欢迎使用", text);
            }
            finally { try { Directory.Delete(outDir, true); } catch { } }
        }

        [Fact]
        public void Build_DeliveryRoot_KeepsOnlyInstaller()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            string outDir = Path.Combine(Path.GetTempPath(), "sc-single-" + Guid.NewGuid().ToString("N"));
            try
            {
                StudioBuildService.Build(p, outDir);
                string[] rootFiles = Directory.GetFiles(outDir);
                Assert.Single(rootFiles);
                Assert.EndsWith("setup.pkg", rootFiles[0]);
                // 构建元数据在 _build 子目录
                Assert.True(File.Exists(Path.Combine(outDir, "_build", "build-report.txt")));
                Assert.True(File.Exists(Path.Combine(outDir, "_build", "setupcraft.json")));
            }
            finally { try { Directory.Delete(outDir, true); } catch { } }
        }

        [Fact]
        public void PropertyPanel_UsesLeftVerticalTabs()
        {
            Sta.Run(delegate
            {
                Style style = StudioUi.ModernVerticalTabControlStyle();
                Assert.NotNull(style);
                Assert.Equal(System.Windows.Controls.Dock.Left,
                    style.Setters.OfType<System.Windows.Setter>()
                        .Where(s => s.Property == System.Windows.Controls.TabControl.TabStripPlacementProperty)
                        .Select(s => (System.Windows.Controls.Dock)s.Value)
                        .FirstOrDefault());
            });
        }

        [Fact]
        public void LanguageCombo_IsDesignElement_DrivenByProjectI18n()
        {
            Sta.Run(delegate
            {
                // 工程只配置两种语言：安装器下拉必须只列这两种，不再由宿主塞一堆写死语种。
                ScLocalization.LoadProjectTable("{\"ja\":{\"欢迎\":\"ようこそ\"},\"de\":{}}");
                try
                {
                    List<ScLanguageInfo> supported = new List<ScLanguageInfo>(ScLocalization.SupportedLanguages);
                    Assert.Equal(2, supported.Count);
                    Assert.Contains(supported, delegate(ScLanguageInfo x) { return x.Code == "ja"; });
                    Assert.Contains(supported, delegate(ScLanguageInfo x) { return x.Code == "de"; });

                    PageModel page = new PageModel();
                    page.Elements.Add(new PageElement
                    {
                        Id = "lang", Type = ElementTypes.ComboBox, Variant = "language",
                        X = 0, Y = 0, Width = 120, Height = 28
                    });
                    Canvas canvas = new ScBuilder(new ScPageContext(), BuiltInThemes.Light()).Build(page);
                    ComboBox combo = canvas.Children.OfType<ComboBox>().Single();
                    Assert.Equal(2, ((System.Collections.IEnumerable)combo.ItemsSource).Cast<object>().Count());
                    Assert.Equal("NativeName", combo.DisplayMemberPath);
                }
                finally
                {
                    ScLocalization.ClearProjectTable();
                    ScLocalization.SetLanguage(ScLocalization.DefaultCode);
                }

                // 模板把语言下拉当作可拖动的设计元素放在首页面板，不再是宿主 chrome。
                StudioProject tpl = BuiltinTemplates.Create("standard");
                Assert.True(tpl.I18n.ContainsKey("zh-CN"));
                Assert.True(tpl.I18n.ContainsKey("en"));
                Assert.Contains(tpl.Pages[0].Elements, delegate(PageElement e)
                { return e.Type == ElementTypes.ComboBox && e.Variant == "language"; });
            });
        }

        [Fact]
        public void I18nPanel_AddPhraseButton_WorksAfterProgrammaticLanguageSelect()
        {
            Sta.Run(delegate
            {
                StudioProject project = BuiltinTemplates.Create("standard");
                project.I18n.Clear();
                project.I18n["en"] = new Dictionary<string, string>();
                StudioViewModel vm = new StudioViewModel();
                vm.LoadProject(project, null);

                I18nPanel panel = new I18nPanel(vm);
                StackPanel rows = (StackPanel)typeof(I18nPanel)
                    .GetField("_rows", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(panel);
                Assert.Empty(rows.Children);

                // Load() 程序化选中语种后必须同步 _currentLang；否则此 handler early-return、点了没反应。
                MethodInfo addPhrase = typeof(I18nPanel)
                    .GetMethod("OnAddPhrase", BindingFlags.NonPublic | BindingFlags.Instance);
                addPhrase.Invoke(panel, new object[] { panel, null });
                Assert.Single(rows.Children);
            });
        }

        [Fact]
        public void I18nPanel_CollectFromPages_AddsPageTextsAsTranslationKeys()
        {
            Sta.Run(delegate
            {
                StudioProject project = BuiltinTemplates.Create("standard");
                project.I18n.Clear();
                project.Pages.Clear();
                project.I18n["en"] = new Dictionary<string, string>();
                SetupCraft.Core.Model.PageModel page = new SetupCraft.Core.Model.PageModel { Id = "welcome" };
                page.Elements.Add(new SetupCraft.Core.Model.PageElement
                { Id = "txt", Text = "欢迎使用" });
                project.Pages.Add(page);

                StudioViewModel vm = new StudioViewModel();
                vm.LoadProject(project, null);
                I18nPanel panel = new I18nPanel(vm);

                // 直接调无模态框的核心方法（MessageBox 会阻塞 STA 测试线程）。
                MethodInfo collect = typeof(I18nPanel)
                    .GetMethod("CollectFromPagesCore", BindingFlags.NonPublic | BindingFlags.Instance);
                int added = (int)collect.Invoke(panel, null);
                Assert.Equal(1, added);
                Assert.True(project.I18n["en"].ContainsKey("欢迎使用"));
            });
        }
        [Fact]
        public void I18nPanel_RemoveLanguage_DeletesCurrentLanguageAndRefreshesList()
        {
            Sta.Run(delegate
            {
                StudioProject project = BuiltinTemplates.Create("standard");
                project.I18n.Clear();
                project.I18n["en"] = new Dictionary<string, string> { { "下一步", "Next" } };
                project.I18n["pt-BR"] = new Dictionary<string, string> { { "下一步", "Próximo" } };
                project.I18n["zh-CN"] = new Dictionary<string, string> { { "下一步", "下一步" } };
                StudioViewModel vm = new StudioViewModel();
                vm.LoadProject(project, null);

                I18nPanel panel = new I18nPanel(vm);
                Type panelType = typeof(I18nPanel);
                BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                ListBox list = (ListBox)panelType.GetField("_langList", flags).GetValue(panel);
                FieldInfo currentField = panelType.GetField("_currentLang", flags);
                Button removeButton = (Button)panelType.GetField("_removeLanguageButton", flags).GetValue(panel);

                Assert.Equal(3, list.Items.Count);
                Assert.True(removeButton.IsEnabled);
                Assert.Equal("删除当前语种", removeButton.ToolTip);

                int changes = 0;
                EventHandler handler = delegate(object s, EventArgs e) { changes++; };
                vm.ProjectChanged += handler;
                try
                {
                    MethodInfo removeCore = panelType.GetMethod("RemoveLanguageCore", flags);
                    bool removed = (bool)removeCore.Invoke(panel, new object[] { "en" });
                    Assert.True(removed);
                    Assert.False(project.I18n.ContainsKey("en"));
                    Assert.Equal(2, list.Items.Count);
                    // 删除当前语种后必须切到剩余首项，不能让 RenderRows 把 en 空表重新造出来。
                    Assert.Equal("pt-BR", (string)currentField.GetValue(panel));
                    Assert.True(changes >= 1);

                    Assert.True((bool)removeCore.Invoke(panel, new object[] { "pt-BR" }));
                    Assert.True((bool)removeCore.Invoke(panel, new object[] { "zh-CN" }));
                    Assert.Empty(project.I18n);
                    Assert.Empty(list.Items);
                    Assert.Null(currentField.GetValue(panel));
                    Assert.False(removeButton.IsEnabled);
                }
                finally { vm.ProjectChanged -= handler; }
            });
        }
    }
}
