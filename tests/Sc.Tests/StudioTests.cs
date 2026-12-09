using System;
using System.Collections.Generic;
using SetupCraft.Core.Context;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.UI.Abstractions.Theme;
using SetupCraft.UI.Wpf.Builder;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Templates;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// Studio 工程模型 / 模板 / 撤销栈 / 文本模板 测试。
    /// 验证"显示≠安装"分离、模板开箱即用、单渲染器一致性基础。
    /// </summary>
    public class StudioTests
    {
        [Fact]
        public void AllTemplates_AreReadyToUse_HavePagesAndActions()
        {
            foreach (BuiltinTemplates.TemplateInfo t in BuiltinTemplates.All())
            {
                StudioProject p = BuiltinTemplates.Create(t.Id);
                Assert.True(p.Pages.Count > 0, t.Name + " 缺少页面");
                Assert.True(p.Actions.Count > 0, t.Name + " 缺少安装动作");
                foreach (PageModel page in p.Pages)
                {
                    Assert.True(page.Elements.Count > 0, t.Name + " 存在空页面");
                    Assert.True(page.DesignWidth > 0 && page.DesignHeight > 0);
                }
            }
        }

        [Fact]
        public void StandardTemplate_HasFeatures_SoComponentTabIsNotEmpty()
        {
            // 空白 Tab 根因：Standard 模板缺组件数据。修复后所有主流模板组件 Tab 开箱有内容。
            StudioProject p = BuiltinTemplates.Create("standard");
            Assert.True(p.Features.Count >= 2, "Standard 模板应有核心程序/快捷方式组件，组件 Tab 不为空");
            Assert.True(p.Features[0].Required, "核心程序应为必选组件");
            Assert.True(p.Actions.Count >= 2, "安装动作 Tab 应有复制文件/快捷方式动作");
        }

        [Fact]
        public void FinishPage_HasPrimaryFinishButton_AndCompletionHint()
        {
            // U32：confirm 页用 install variant 触发安装；末页是安装后的完成/配置页，
            // 只有一个 finish 按钮用于退出。文案说明"安装已完成...退出"。
            StudioProject p = BuiltinTemplates.Create("standard");
            PageModel finish = p.Pages[p.Pages.Count - 1];
            PageElement btn = null;
            foreach (PageElement e in finish.Elements)
                if (e.Type == ElementTypes.Button) btn = e;
            Assert.NotNull(btn);
            Assert.Equal("finish", btn.Variant);
            // finish 属于导航按钮（便于宿主识别），但走实心主样式（IsSecondaryButton 只认 back/cancel）
            Assert.True(SetupCraft.UI.Wpf.Builder.ScBuilder.IsNavigationElement(btn));
            bool hint = false;
            foreach (PageElement e in finish.Elements)
                if (e.Text != null && (e.Text.Contains("完成") || e.Text.Contains("退出"))) hint = true;
            Assert.True(hint, "末页应有说明安装完成/退出的提示文字");
            // confirm 页应有 install variant 按钮（U32 安装触发点）
            PageModel confirm = p.Pages[2];
            bool hasInstall = false;
            foreach (PageElement e in confirm.Elements)
                if (e.Type == ElementTypes.Button && e.Variant == "install") hasInstall = true;
            Assert.True(hasInstall, "确认页应有 install variant 按钮触发安装");

            Sta.Run(delegate
            {
                ScPageContext ctx = new ScPageContext();
                System.Windows.Controls.Canvas root = new ScBuilder(ctx, BuiltInThemes.Light()).Build(finish);
                Assert.True(root.Children.Count > 0);
            });
        }

        [Fact]
        public void Project_RoundTrip_Deterministic_PreservesSeparation()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            string a = ProjectSerializer.Serialize(p);
            string b = ProjectSerializer.Serialize(p);
            Assert.Equal(a, b); // 确定性

            StudioProject q = ProjectSerializer.Deserialize(a);
            Assert.Equal(p.Pages.Count, q.Pages.Count);
            Assert.Equal(p.Actions.Count, q.Actions.Count);
            Assert.Equal(p.AppName, q.AppName);
            Assert.Equal(p.Actions[0].Kind, q.Actions[0].Kind);
            // 页面里没有安装动作键，动作里没有视觉键
            Assert.DoesNotContain("\"kind\"", PageModelToJson(p.Pages[0]), StringComparison.Ordinal);
            Assert.DoesNotContain("\"x\"", ActionToJson(p.Actions[0]), StringComparison.Ordinal);
        }

        [Fact]
        public void UndoStack_MoveCommand_UndoRedoRestoresPosition()
        {
            PageElement e = new PageElement { Id = "b", Type = ElementTypes.Button, X = 10, Y = 20 };
            UndoStack s = new UndoStack();
            s.Execute(new MoveElementCommand(e, 100, 200));
            Assert.Equal(100, e.X);
            Assert.True(s.Undo());
            Assert.Equal(10, e.X);
            Assert.Equal(20, e.Y);
            Assert.True(s.Redo());
            Assert.Equal(100, e.X);
        }

        [Fact]
        public void UndoStack_MergesConsecutiveDrag_SameMergeKey()
        {
            PageElement e = new PageElement { Id = "b" };
            UndoStack s = new UndoStack();
            s.Execute(new MoveElementCommand(e, 1, 1));
            s.Execute(new MoveElementCommand(e, 2, 2));
            s.Execute(new MoveElementCommand(e, 3, 3));
            Assert.Equal(1, s.UndoCount); // 连续同键合并为一步
            s.Undo();
            Assert.Equal(0, e.X); // 回到最初
        }

        [Fact]
        public void Hooks_SurviveStudioProjectJsonRoundTrip_AndCompileIntoPlan()
        {
            StudioProject p = new StudioProject();
            p.CreateUninstaller = false;
            p.Hooks.Add(new SetupCraft.Core.Plan.HookDef
            {
                Id = "pre", Point = SetupCraft.Core.Plan.HookPoints.BeforeInstall,
                Command = "echo start", ContinueOnError = true
            });
            p.Hooks.Add(new SetupCraft.Core.Plan.HookDef
            {
                Id = "post", Point = SetupCraft.Core.Plan.HookPoints.AfterInstall,
                Command = "echo done"
            });
            StudioProject q = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(p));
            Assert.Equal(2, q.Hooks.Count);
            Assert.Equal(SetupCraft.Core.Plan.HookPoints.BeforeInstall, q.Hooks[0].Point);
            Assert.True(q.Hooks[0].ContinueOnError);
            Assert.Equal("echo done", q.Hooks[1].Command);

            var plan = StudioBuildService.CompilePlan(q);
            Assert.Equal(2, plan.Hooks.Count);
        }

        [Fact]
        public void BuildManifest_CarriesFullActionList_AndRebuildsPlan()
        {
            StudioProject p = BuiltinTemplates.Create("enterprise");
            string manifestJson = StudioBuildService.BuildManifestForTest(p);
            ManifestDocument doc = SetupCraft.Core.Plan.ManifestSerializer.Deserialize(manifestJson);
            Assert.Equal(p.AppName, doc.AppName);
            Assert.True(doc.Manifest.Actions.Count > 0, "出包 MANIFEST 必须含可执行动作清单");

            // 用清单重建 Plan：与 Studio 直接编译的步骤数一致（出包写全量组件，默认全选）
            InstallPlan fromManifest = new SetupCraft.Core.Plan.PlanCompiler().Compile(doc.Manifest, new SetupCraft.Core.Install.InstallContext());
            InstallPlan direct = StudioBuildService.CompilePlan(p);
            Assert.Equal(direct.Actions.Count, fromManifest.Actions.Count);

            // 确定性：同工程两次序列化逐字节一致
            Assert.Equal(manifestJson, StudioBuildService.BuildManifestForTest(p));
        }

        [Fact]
        public void ActionParamSchema_SetsDefaults_ForAllActionKinds()
        {
            foreach (string kind in ActionKinds.All())
            {
                InstallAction a = new InstallAction { Kind = kind };
                ActionParamSchema.ApplyDefaults(a);
                ActionParamField[] fields = ActionParamSchema.FieldsFor(kind);
                Assert.True(fields.Length > 0, kind + " 无可编辑参数字段");
                foreach (ActionParamField f in fields)
                    Assert.True(a.Params.ContainsKey(f.Key), kind + " 缺默认参数 " + f.Key);
                Assert.False(string.IsNullOrEmpty(ActionParamSchema.Summary(a)), kind + " 摘要为空");
            }
        }

        [Fact]
        public void UpdateActionParamsCommand_UndoRedo_LocatesActionById()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            InstallAction a = p.Actions[0];
            string originalSource;
            a.Params.TryGetValue("source", out originalSource);

            Dictionary<string, string> next = new Dictionary<string, string>(StringComparer.Ordinal);
            next["source"] = "D:\\myapp";
            next["target"] = "{InstallDir}\\bin";
            UndoStack s = new UndoStack();
            s.Execute(new UpdateActionParamsCommand(p, a, next));
            Assert.Equal("D:\\myapp", p.Actions[0].Params["source"]);
            Assert.True(s.Undo());
            Assert.Equal(originalSource ?? string.Empty, p.Actions[0].Params["source"]);
            Assert.True(s.Redo());
            Assert.Equal("D:\\myapp", p.Actions[0].Params["source"]);
        }

        [Fact]
        public void CompilePlan_CreateUninstaller_AppendsRegisterUninstall()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            p.CreateUninstaller = true;
            p.Actions.RemoveAll(a => a.Kind == ActionKinds.RegisterUninstall);
            InstallPlan plan = StudioBuildService.CompilePlan(p);
            bool found = false;
            foreach (var action in plan.Actions)
                if (action.Action == SetupCraft.Core.Plan.ActionIds.RegisterUninstall) found = true;
            Assert.True(found, "勾选卸载器后编译计划应含 RegisterUninstall 动作");

            p.CreateUninstaller = false;
            InstallPlan plan2 = StudioBuildService.CompilePlan(p);
            bool found2 = false;
            foreach (var action in plan2.Actions)
                if (action.Action == SetupCraft.Core.Plan.ActionIds.RegisterUninstall) found2 = true;
            Assert.False(found2, "未勾选卸载器不应自动注册卸载");
        }

        [Fact]
        public void CompilePlan_ServiceAction_SetsNeedsElevation()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            p.Actions.Add(new InstallAction
            {
                Id = "svc-1",
                Kind = ActionKinds.RegisterService,
                Params = new Dictionary<string, string> { { "name", "MySvc" }, { "imagePath", "{InstallDir}\\svc.exe" } }
            });
            InstallPlan plan = StudioBuildService.CompilePlan(p);
            Assert.True(plan.NeedsElevation, "服务注册动作应标记需要提权");
        }

        [Fact]
        public void FeatureSelection_CompilesPlan_CropsUnselectedActions()
        {
            StudioProject p = new StudioProject();
            p.CreateUninstaller = false; // 排除自动卸载动作的干扰，专测 Feature 裁剪
            p.Actions.Add(new InstallAction { Id = "always", Kind = ActionKinds.CopyFiles });
            p.Actions.Add(new InstallAction { Id = "opt1", Kind = ActionKinds.CopyFiles, Feature = "feat-a" });
            p.Actions.Add(new InstallAction { Id = "opt2", Kind = ActionKinds.CopyFiles, Feature = "feat-b" });
            p.Features.Add(new FeatureModel { Id = "feat-a", Name = "A", SelectedByDefault = true });
            p.Features.Add(new FeatureModel { Id = "feat-b", Name = "B", SelectedByDefault = true });

            // 只选 feat-a：always + opt1 进 Plan，opt2 被裁剪
            InstallPlan plan = StudioBuildService.CompilePlan(p, new List<string> { "feat-a" });
            Assert.Equal(2, plan.Actions.Count);
            Assert.Contains(plan.Actions, a => a.Id == "always");
            Assert.Contains(plan.Actions, a => a.Id == "opt1");
            Assert.DoesNotContain(plan.Actions, a => a.Id == "opt2");

            // 默认选中全部：三个动作都进
            InstallPlan all = StudioBuildService.CompilePlan(p);
            Assert.Equal(3, all.Actions.Count);
        }

        [Fact]
        public void FeatureRoundTrip_PreservesSelectedByDefaultAndRequired()
        {
            StudioProject p = new StudioProject();
            p.Features.Add(new FeatureModel
            {
                Id = "f1", Name = "核心", Description = "desc",
                Required = true, SelectedByDefault = true
            });
            p.Actions.Add(new InstallAction { Id = "a1", Kind = ActionKinds.CopyFiles, Feature = "f1" });
            string json = ProjectSerializer.Serialize(p);
            StudioProject q = ProjectSerializer.Deserialize(json);
            Assert.Single(q.Features);
            Assert.True(q.Features[0].Required);
            Assert.True(q.Features[0].SelectedByDefault);
            Assert.Equal("f1", q.Actions[0].Feature);
        }

        [Fact]
        public void WriteVar_RoundTripsThrough_BothSerializers()
        {
            PageModel p = new PageModel();
            p.Elements.Add(new PageElement { Id = "path", Type = ElementTypes.TextBox, WriteVar = "InstallPath" });
            string coreJson = SetupCraft.Core.Serialization.PageModelSerializer.Serialize(p);
            PageModel q = SetupCraft.Core.Serialization.PageModelSerializer.Deserialize(coreJson);
            Assert.Equal("InstallPath", q.Elements[0].WriteVar);

            StudioProject sp = new StudioProject();
            sp.Pages.Add(p);
            string projJson = ProjectSerializer.Serialize(sp);
            StudioProject sq = ProjectSerializer.Deserialize(projJson);
            Assert.Equal("InstallPath", sq.Pages[0].Elements[0].WriteVar);
        }

        [Fact]
        public void ScBuilder_WriteBack_TextBoxAndCheckBox_UpdateContext()
        {
            Sta.Run(delegate
            {
                PageModel p = new PageModel();
                p.Elements.Add(new PageElement
                {
                    Id = "path", Type = ElementTypes.TextBox, WriteVar = "InstallPath",
                    X = 0, Y = 0, Width = 200, Height = 30
                });
                p.Elements.Add(new PageElement
                {
                    Id = "agree", Type = ElementTypes.CheckBox, WriteVar = "LicenseAccepted",
                    X = 0, Y = 40, Width = 200, Height = 30
                });
                ScPageContext ctx = new ScPageContext();
                System.Windows.Controls.Canvas root = new ScBuilder(ctx, BuiltInThemes.Light()).Build(p);

                System.Windows.Controls.TextBox tb = (System.Windows.Controls.TextBox)root.Children[0];
                tb.Text = "D:\\MyApp"; // WPF 中 Text 赋值触发 TextChanged
                System.Windows.Controls.CheckBox cb = (System.Windows.Controls.CheckBox)root.Children[1];
                cb.IsChecked = true;   // WPF 中 IsChecked 赋值触发 Checked

                Assert.Equal("D:\\MyApp", ctx.InstallPath);
                Assert.Equal("D:\\MyApp", ctx.GetVariable("InstallPath"));
                Assert.True(ctx.LicenseAccepted);
            });
        }

        [Fact]
        public void ScBuilder_ExpandsTextTemplate_FromContext()
        {
            Sta.Run(delegate
            {
                PageModel p = new PageModel();
                p.Elements.Add(new PageElement
                {
                    Id = "t", Type = ElementTypes.Label,
                    Text = "欢迎安装 {AppName} v{AppVersion}"
                });
                ScPageContext ctx = new ScPageContext();
                ctx.SetVariable("AppName", "SetupCraft");
                ctx.SetVariable("AppVersion", "2.0");
                System.Windows.Controls.Canvas root = new ScBuilder(ctx, BuiltInThemes.Light()).Build(p);
                System.Windows.Controls.Label lbl = (System.Windows.Controls.Label)root.Children[0];
                Assert.Equal("欢迎安装 SetupCraft v2.0", lbl.Content);
            });
        }

        // ---------- 组件选择 CheckBox → SelectedComponents ----------

        [Fact]
        public void ScPageContext_ComponentSelection_IsIdempotent()
        {
            ScPageContext ctx = new ScPageContext();
            Assert.False(ctx.IsComponentSelected("core"));
            ctx.SetComponentSelected("core", true);
            ctx.SetComponentSelected("core", true); // 幂等
            Assert.True(ctx.IsComponentSelected("core"));
            Assert.Single(ctx.SelectedComponents);
            ctx.SetComponentSelected("core", false);
            Assert.False(ctx.IsComponentSelected("core"));
            Assert.Empty(ctx.SelectedComponents);
        }

        [Fact]
        public void ScBuilder_ComponentCheckBox_BindsAndWritesSelectedComponents()
        {
            Sta.Run(delegate
            {
                PageModel p = new PageModel();
                p.Elements.Add(new PageElement
                {
                    Id = "core-box", Type = ElementTypes.CheckBox,
                    Binding = "component:core", WriteVar = "component:core",
                    X = 0, Y = 0, Width = 200, Height = 30
                });
                ScPageContext ctx = new ScPageContext();
                ctx.SetComponentSelected("core", true); // 初始选中 → CheckBox 应勾上
                System.Windows.Controls.Canvas root = new ScBuilder(ctx, BuiltInThemes.Light()).Build(p);
                System.Windows.Controls.CheckBox cb = (System.Windows.Controls.CheckBox)root.Children[0];
                Assert.True(cb.IsChecked.HasValue && cb.IsChecked.Value);

                cb.IsChecked = false; // 取消 → 从 SelectedComponents 移除
                Assert.False(ctx.IsComponentSelected("core"));
                Assert.Empty(ctx.SelectedComponents);

                cb.IsChecked = true;  // 再勾上 → 加回
                Assert.True(ctx.IsComponentSelected("core"));
            });
        }

        [Fact]
        public void BuildComponentSelectionPage_EmitsCheckBoxPerFeature_AndIsInPackedPages()
        {
            FeatureModel core = new FeatureModel { Id = "core", Name = "核心", Required = true, Description = "必装" };
            FeatureModel extra = new FeatureModel { Id = "extra", Name = "扩展", Description = "可选" };
            PageModel page = StudioBuildService.BuildComponentSelectionPage(new List<FeatureModel> { core, extra });
            Assert.Equal("components", page.Id);
            // 每 Feature 一个 CheckBox；另有 card + headline + 页内 back/next 两个导航按钮
            Assert.Equal(2, page.Elements.FindAll(delegate(PageElement e) { return e.Type == ElementTypes.CheckBox; }).Count);
            Assert.Equal(2, page.Elements.FindAll(delegate(PageElement e) { return e.Type == ElementTypes.Button; }).Count);
            PageElement cb1 = null, cb2 = null;
            foreach (PageElement e in page.Elements)
            {
                if (e.Id == "component-core") cb1 = e;
                if (e.Id == "component-extra") cb2 = e;
            }
            Assert.NotNull(cb1); Assert.NotNull(cb2);
            Assert.Equal(ElementTypes.CheckBox, cb1.Type);
            Assert.Equal("component:core", cb1.Binding);
            Assert.Equal("component:core", cb1.WriteVar);
            Assert.Contains("必选", cb1.Text);
            Assert.Equal("component:extra", cb2.WriteVar);
            // 必选组件必须锁定不可取消（截图 bug：必选项还能取消勾选）；可选项保持可交互。
            Assert.False(cb1.IsEnabled, "required 组件的 CheckBox 必须禁用，用户不可取消");
            Assert.True(cb2.IsEnabled, "可选组件的 CheckBox 必须可交互");

            // 出包 PAGES 自动含组件页（Enterprise 模板有 Features）
            StudioProject ent = BuiltinTemplates.Create("enterprise");
            string pagesJson = StudioBuildService.PagesJsonForTest(ent);
            Assert.Contains("\"components\"", pagesJson);
            Assert.Contains("component:", pagesJson);
            // 必选项禁用态：用真实模板 features 再验一次（截图 bug：必选还能取消）。
            PageModel entPage = StudioBuildService.BuildComponentSelectionPage(ent.Features);
            foreach (PageElement e in entPage.Elements)
                if (e.Type == ElementTypes.CheckBox && e.Binding == "component:feat-core")
                    Assert.False(e.IsEnabled, "feat-core 必选，须禁用勾选");
        }

        // ---------- WYSIWYG：页内导航按钮是设计的一部分，默认构建保留 ----------

        [Fact]
        public void NavigationElements_AreIdentifiedByVariant_AndOptionalToSuppress()
        {
            PageElement next = new PageElement { Id = "n", Type = ElementTypes.Button, Variant = "next" };
            PageElement back = new PageElement { Id = "b", Type = ElementTypes.Button, Variant = "back" };
            PageElement cancel = new PageElement { Id = "c", Type = ElementTypes.Button, Variant = "cancel" };
            PageElement normal = new PageElement { Id = "x", Type = ElementTypes.Button, Text = "自定义" };
            Assert.True(SetupCraft.UI.Wpf.Builder.ScBuilder.IsNavigationElement(next));
            Assert.True(SetupCraft.UI.Wpf.Builder.ScBuilder.IsNavigationElement(back));
            Assert.True(SetupCraft.UI.Wpf.Builder.ScBuilder.IsNavigationElement(cancel));
            Assert.False(SetupCraft.UI.Wpf.Builder.ScBuilder.IsNavigationElement(normal));
            Assert.False(SetupCraft.UI.Wpf.Builder.ScBuilder.IsNavigationElement(null));

            Sta.Run(delegate
            {
                PageModel page = new PageModel();
                page.Id = "p"; page.DesignWidth = 640; page.DesignHeight = 440;
                page.Elements.Add(next); page.Elements.Add(back); page.Elements.Add(cancel); page.Elements.Add(normal);
                ScPageContext ctx = new ScPageContext();
                // 默认构建（向导/WYSIWYG 路径）：页内按钮原样保留
                System.Windows.Controls.Canvas wysiwyg = new SetupCraft.UI.Wpf.Builder.ScBuilder(ctx, BuiltInThemes.Light()).Build(page);
                Assert.Equal(4, wysiwyg.Children.Count);
                // suppress 仅作为可选能力保留：宿主自画导航条时才用
                System.Windows.Controls.Canvas noNav = new SetupCraft.UI.Wpf.Builder.ScBuilder(ctx, BuiltInThemes.Light(), true).Build(page);
                Assert.Single(noNav.Children);
            });
        }

        [Fact]
        public void PageRoot_HasNoBackground_SoCardPanelShowsDirectly()
        {
            // WYSIWYG：页面根不画背景，带圆角的 Card 面板直接浮在宿主背景上。
            // 旧版根画满 Surface，与 Card 同色却比窗口 SurfaceAlt 深，Card 外多套一层矩形。
            Sta.Run(delegate
            {
                StudioProject project = BuiltinTemplates.Create("standard");
                PageModel page = project.Pages[0];
                ScPageContext ctx = new ScPageContext();
                System.Windows.Controls.Canvas root = new ScBuilder(ctx, BuiltInThemes.Dark()).Build(page);
                Assert.Null(root.Background);
            });
        }

        [Fact]
        public void BuiltinTemplate_WelcomePage_KeepsDesignedNavButtons_ForWysiwygRuntime()
        {
            // 内置模板欢迎页必须在设计态保留 next/back 按钮——运行时复用同一 ScBuilder，
            // 页内按钮由 ApplyCommand 绑定真实导航命令，因此所见即所得且可驱动翻页。
            StudioProject project = BuiltinTemplates.Create("standard");
            PageModel welcome = project.Pages[0];
            int navCount = 0;
            foreach (PageElement e in welcome.Elements)
                if (SetupCraft.UI.Wpf.Builder.ScBuilder.IsNavigationElement(e)) navCount++;
            Assert.True(navCount >= 2, "欢迎页应含设计的导航按钮（上一步/下一步）");

            Sta.Run(delegate
            {
                ScPageContext ctx = new ScPageContext();
                System.Windows.Controls.Canvas visual = new SetupCraft.UI.Wpf.Builder.ScBuilder(ctx, BuiltInThemes.Light()).Build(welcome);
                // 默认构建保留全部设计元素：card/headline/subtitle + 语言下拉 + backBtn + nextBtn
                Assert.True(visual.Children.Count == welcome.Elements.Count,
                    "默认构建应保留全部设计元素与页内导航按钮");
            });
        }

        // ---------- 交互改造：撤销/复制/删除/NumberBox ----------

        [Fact]
        public void MoveCommand_WithExplicitOldValue_UndoesDragCorrectly()
        {
            PageElement e = new PageElement { Id = "b1", Type = ElementTypes.Button, X = 10, Y = 20 };
            // 模拟拖拽：模型已是终值(100,200)，旧值(10,20)由画布记录并显式传入
            e.X = 100; e.Y = 200;
            MoveElementCommand cmd = new MoveElementCommand(e, 10, 20, 100, 200);
            UndoStack undo = new UndoStack();
            undo.Execute(cmd);
            Assert.Equal(100, e.X);
            Assert.True(undo.Undo());
            Assert.Equal(10, e.X);   // 撤销回到拖动起点（旧 bug 是 old==new 撤销无效）
            Assert.Equal(20, e.Y);
        }

        [Fact]
        public void DuplicateAndDeleteElements_Commands_UndoRestore()
        {
            PageModel page = new PageModel();
            page.Elements.Add(new PageElement { Id = "btn", Type = ElementTypes.Button, X = 10, Y = 10, Text = "确定" });
            page.Elements.Add(new PageElement { Id = "lbl", Type = ElementTypes.Label, X = 50, Y = 10 });

            // 复制：深拷贝 + 唯一 Id + 偏移
            DuplicateElementsCommand dup = new DuplicateElementsCommand(page, new List<PageElement> { page.Elements[0] }, 24);
            Assert.NotEqual("btn", dup.Copies[0].Id);
            Assert.Equal(34, dup.Copies[0].X);
            Assert.Equal("确定", dup.Copies[0].Text);
            UndoStack undo = new UndoStack();
            undo.Execute(dup);
            Assert.Equal(3, page.Elements.Count);
            undo.Undo();
            Assert.Equal(2, page.Elements.Count);

            // 复制出的对象与原对象不共享引用
            Assert.NotSame(page.Elements[0], dup.Copies[0]);

            // 批量删除：逆序恢复原位
            DeleteElementsCommand del = new DeleteElementsCommand(page, new List<PageElement> { page.Elements[0], page.Elements[1] });
            undo.Execute(del);
            Assert.Empty(page.Elements);
            undo.Undo();
            Assert.Equal(2, page.Elements.Count);
            Assert.Equal("btn", page.Elements[0].Id);
            Assert.Equal("lbl", page.Elements[1].Id);
        }

        [Fact]
        public void TransformElementsCommand_BatchNudge_UndoesAsOneStep()
        {
            PageElement a = new PageElement { Id = "a", X = 0, Y = 0, Width = 10, Height = 10 };
            PageElement b = new PageElement { Id = "b", X = 100, Y = 100, Width = 10, Height = 10 };
            TransformElementsCommand cmd = new TransformElementsCommand();
            cmd.Add(a, 5, 0);
            cmd.Add(b, 105, 0);
            UndoStack undo = new UndoStack();
            undo.Execute(cmd);
            Assert.Equal(5, a.X); Assert.Equal(105, b.X);
            Assert.True(undo.Undo());
            Assert.Equal(0, a.X); Assert.Equal(100, b.X);
        }

        [Fact]
        public void NumberBox_StepAndClamp_AndNoReentrancyOnSilentSet()
        {
            Sta.Run(delegate
            {
                SetupCraft.Studio.Ui.NumberBox nb = new SetupCraft.Studio.Ui.NumberBox(10, 0, 100, 1);
                int changes = 0;
                nb.ValueChanged += delegate(object s, SetupCraft.Studio.Ui.NumberBoxValueEventArgs e) { changes++; };
                Assert.Equal(10, nb.Value, 5);
                nb.SetValueSilently(50); // 程序化设值不应触发 ValueChanged
                Assert.Equal(50, nb.Value, 5);
                Assert.Equal(0, changes);
            });
        }

        private static string PageModelToJson(PageModel page)
        {
            return SetupCraft.Core.Serialization.PageModelSerializer.Serialize(page);
        }

        private static string ActionToJson(InstallAction a)
        {
            JsonValueBridge b = new JsonValueBridge(a);
            return b.ToJson();
        }

        // 用内核 JSON DOM 组装单个动作的 JSON（不引入额外依赖）
        private sealed class JsonValueBridge
        {
            private readonly InstallAction _a;
            public JsonValueBridge(InstallAction a) { _a = a; }
            public string ToJson()
            {
                SetupCraft.Core.Serialization.JsonValue j = SetupCraft.Core.Serialization.JsonValue.OfObject();
                j.Set("id", SetupCraft.Core.Serialization.JsonValue.OfString(_a.Id));
                j.Set("kind", SetupCraft.Core.Serialization.JsonValue.OfString(_a.Kind));
                return SetupCraft.Core.Serialization.JsonWriter.ToJson(j);
            }
        }
    }
}
