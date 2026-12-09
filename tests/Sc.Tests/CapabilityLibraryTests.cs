using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using SetupCraft.Core.Context;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Studio.Canvas;
using SetupCraft.Studio.Commands;
using SetupCraft.Studio.Panels;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Shell;
using SetupCraft.Studio.Templates;
using SetupCraft.UI.Wpf.Builder;
using SetupCraft.UI.Abstractions.Theme;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 按钮能力库回归：17 项声明式能力（零代码执行，Lua 已搁置）、白名单队列消费、
    /// 设计态零副作用、finish 命令不再误绑 Cancel、受限表达式护栏。
    /// </summary>
    public class CapabilityLibraryTests
    {
        private static void OnUi(Action a) { Sta.Run(delegate { a(); }); }

        [Fact]
        public void Catalog_ExposesAll17_WithRiskAndFind()
        {
            Assert.Equal(17, CapabilityCatalog.Count);
            Assert.Equal(17, CapabilityCatalog.All().Length);
            Assert.NotNull(CapabilityCatalog.Find("run"));
            Assert.NotNull(CapabilityCatalog.Find("writeRegistry"));
            Assert.Null(CapabilityCatalog.Find("os.execute")); // 恶意 kind 不在白名单
            Assert.Equal("high", CapabilityCatalog.Find("run").Risk);
            Assert.Contains("写注册表值", CapabilityCatalog.DisplayName("writeRegistry"));
        }

        [Fact]
        public void Queue_ConsumesOnlyWhitelisted_ParsesParams_Deterministic()
        {
            Dictionary<string, string> vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            vars[CapabilityCatalog.PendingVarPrefix + "writeRegistry"] = "{\"key\":\"HKCU\\\\Software\\\\X\",\"name\":\"N\",\"value\":\"V\"}";
            vars[CapabilityCatalog.PendingVarPrefix + "run"] = "{\"command\":\"echo hi\"}";
            vars[CapabilityCatalog.PendingVarPrefix + "os.execute"] = "{\"command\":\"format c:\"}"; // 未知 → 丢弃

            CapabilityQueueResult r = CapabilityQueue.Consume(vars);
            Assert.Equal(2, r.Actions.Count);
            Assert.Single(r.Warnings);
            ActionInput reg = null, run = null;
            foreach (ActionInput a in r.Actions)
            {
                if (a.Kind == "writeRegistry") reg = a;
                if (a.Kind == "run") run = a;
            }
            Assert.NotNull(reg);
            Assert.NotNull(run);
            Assert.Equal("HKCU\\Software\\X", reg.Params["key"]);
            Assert.True(run.RequiresElevation); // high 风险动作标提权
            Assert.Equal("echo hi", run.Params["command"]);
        }

        [Fact]
        public void Queue_MalformedParams_FallbackToValue_NoThrow()
        {
            Dictionary<string, string> vars = new Dictionary<string, string>();
            vars[CapabilityCatalog.PendingVarPrefix + "ensureDir"] = "not-json";
            CapabilityQueueResult r = CapabilityQueue.Consume(vars);
            Assert.Single(r.Actions);
            Assert.Equal("not-json", r.Actions[0].Params["value"]);
        }

        [Fact]
        public void CapabilityButton_Click_WritesPendingVarOnly_NoSideEffect()
        {
            OnUi(delegate
            {
                ScPageContext ctx = new ScPageContext();
                PageModel page = new PageModel();
                page.Elements.Add(new PageElement
                {
                    Id = "capBtn", Type = ElementTypes.Button,
                    Variant = "capability:writeRegistry",
                    WriteVar = "{\"key\":\"K\",\"name\":\"N\"}"
                });
                Canvas canvas = new ScBuilder(ctx, BuiltInThemes.Light()).Build(page);
                Button btn = (Button)canvas.Children[0];
                Assert.Equal("sc:capability:writeRegistry", btn.Tag as string);
                // 创建阶段不得写 pending（否则页面一打开就入队 = 副作用提前）
                Assert.Null(ctx.GetVariable(CapabilityCatalog.PendingVarPrefix + "writeRegistry"));
                btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                string pending = ctx.GetVariable(CapabilityCatalog.PendingVarPrefix + "writeRegistry") as string;
                Assert.Equal("{\"key\":\"K\",\"name\":\"N\"}", pending);
            });
        }

        [Fact]
        public void FinishVariant_BindsFinishCommand_NotCancel()
        {
            OnUi(delegate
            {
                ScPageContext ctx = new ScPageContext();
                bool finish = false, cancel = false;
                ctx.FinishCommand = new ScDelegateCommand(delegate(object p) { finish = true; });
                ctx.CancelCommand = new ScDelegateCommand(delegate(object p) { cancel = true; });
                PageModel page = new PageModel();
                page.Elements.Add(new PageElement { Id = "f", Type = ElementTypes.Button, Variant = "finish" });
                Canvas canvas = new ScBuilder(ctx, BuiltInThemes.Light()).Build(page);
                Button btn = (Button)canvas.Children[0];
                // Button.Command 不走 ClickEvent，测试必须直接 Execute Command（与真实点击等价）。
                Assert.NotNull(btn.Command);
                btn.Command.Execute(null);
                Assert.True(finish, "finish 应触发 FinishCommand");
                Assert.False(cancel, "finish 不应误绑 CancelCommand");
            });
        }

        [Fact]
        public void PropertyPanel_ButtonActionDropdown_ListsAllCapabilities()
        {
            OnUi(delegate
            {
                StudioViewModel vm = new StudioViewModel();
                StudioProject project = BuiltinTemplates.Create("minimal");
                vm.LoadProject(project, null);
                StudioCanvas canvas = new StudioCanvas(new UndoStack(), vm);
                canvas.SetPage(project.Pages[0]);
                PropertyPanel panel = new PropertyPanel(vm, canvas);
                canvas.AddElementAt(ElementTypes.Button, new Point(40, 40));

                TabControl tabs = (TabControl)panel.Content;
                TabItem propsTab = null;
                foreach (TabItem t in tabs.Items)
                    if (string.Equals(t.Header as string, "属性编辑", StringComparison.Ordinal)) propsTab = t;
                StackPanel props = panel.PropsPanel;
                ComboBox variant = null;
                foreach (object o in props.Children)
                {
                    ComboBox cb = o as ComboBox; // FieldRow 里 ComboBox 是子级，这里精确找 Tag 由文本不便，遍历逻辑树下的组合
                    if (cb != null && cb.Items.Count > 17) variant = cb;
                }
                // 属性面板用 FieldRow 包裹，直接找子级 ComboBox 兜底
                if (variant == null)
                {
                    foreach (object o in props.Children)
                    {
                        Grid row = o as Grid;
                        if (row == null) continue;
                        foreach (object c in row.Children)
                        {
                            ComboBox cb = c as ComboBox;
                            if (cb != null && cb.Items.Count > 17) variant = cb;
                        }
                    }
                }
                Assert.NotNull(variant);
                Assert.True(variant.Items.Count >= 23, "下拉应含 6 导航 + 17 能力 = 23 项");
            });
        }

        [Fact]
        public void PlanCondition_GuardsAgainstHugeExpression()
        {
            InstallContext ctx = new InstallContext();
            string tooLong = new string('a', PlanCondition.MaxExpressionChars + 1);
            Assert.False(PlanCondition.Evaluate(tooLong, ctx)); // 护栏求 false，不抛不溢出
            Assert.True(PlanCondition.Evaluate("true", ctx));
        }
    }
}
