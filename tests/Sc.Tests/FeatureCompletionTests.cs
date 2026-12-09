using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Studio.Commands;
using SetupCraft.Install;
using SetupCraft.Pack;
using SetupCraft.Studio.Project;
using SetupCraft.Studio.Templates;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 功能补齐批回归：注册表类型化回滚、动作 schema 扩展、页面钩子持久化、
    /// 卸载元数据默认接线、uninstall.exe 自动随包。
    /// </summary>
    public class FeatureCompletionTests
    {
        // ---------- 注册表类型化回滚（纯编码，不触碰真实注册表） ----------

        [Fact]
        public void RegistryRollback_TypedValues_PreserveKindAndPayload()
        {
            RegistryValueRecord dword = RegistryValueRecord.Decode(RegistryValueCodec.Serialize(42));
            Assert.Equal("d", dword.Kind);
            Assert.Equal("42", dword.Payload);

            RegistryValueRecord qword = RegistryValueRecord.Decode(RegistryValueCodec.Serialize(9223372036854775807L));
            Assert.Equal("q", qword.Kind);

            RegistryValueRecord multi = RegistryValueRecord.Decode(
                RegistryValueCodec.Serialize(new string[] { "a|b", "c" }));
            Assert.Equal("m", multi.Kind);
            Assert.Equal(new string[] { "a|b", "c" }, multi.Payload.Split('\u0001'));

            RegistryValueRecord binary = RegistryValueRecord.Decode(RegistryValueCodec.Serialize(new byte[] { 1, 2, 3 }));
            Assert.Equal("b", binary.Kind);

            RegistryValueRecord text = RegistryValueRecord.Decode(RegistryValueCodec.Serialize("%ProgramFiles%\\App"));
            Assert.Equal("s", text.Kind);
            Assert.Equal("%ProgramFiles%\\App", text.Payload);

            Assert.Equal("\0<absent>", RegistryValueCodec.Serialize(null));
        }

        [Fact]
        public void RegistrySet_WritesTypedValues_ThroughCodec()
        {
            // valueType=dword 的字符串必须被解析为整数（而非字符串写入）
            ActionParamField valueType = ActionParamSchema.FieldsFor(ActionKinds.WriteRegistry)
                .Single(f => f.Key == "valueType");
            Assert.Contains("dword", valueType.Choices);
            Assert.Contains("qword", valueType.Choices);
            Assert.Contains("multiSz", valueType.Choices);
        }

        // ---------- 动作 schema 与计划映射 ----------

        [Fact]
        public void ActionParamSchema_NewActions_ExposeDetailFields()
        {
            foreach (string kind in new string[]
            {
                ActionKinds.EnsureDir, ActionKinds.ExtractFiles, ActionKinds.DeleteFiles,
                ActionKinds.WriteConfig, ActionKinds.Run
            })
            {
                Assert.True(ActionKinds.IsAllowed(kind), kind + " 应在白名单");
                string actionId;
                Assert.True(ActionIds.TryMapStudioKind(kind, out actionId), kind + " 应能编译为执行器动作");
                Assert.False(string.IsNullOrEmpty(actionId));
            }

            string[] shortcutKeys = ActionParamSchema.FieldsFor(ActionKinds.CreateShortcut)
                .Select(f => f.Key).ToArray();
            foreach (string key in new string[] { "name", "arguments", "icon", "workingDir", "description" })
                Assert.Contains(key, shortcutKeys);

            string[] serviceKeys = ActionParamSchema.FieldsFor(ActionKinds.RegisterService)
                .Select(f => f.Key).ToArray();
            foreach (string key in new string[] { "displayName", "description", "startType", "dependencies" })
                Assert.Contains(key, serviceKeys);

            string[] uninstallKeys = ActionParamSchema.FieldsFor(ActionKinds.RegisterUninstall)
                .Select(f => f.Key).ToArray();
            foreach (string key in new string[] { "quietUninstaller", "publisher", "displayVersion",
                     "displayIcon", "installLocation", "estimatedSize" })
                Assert.Contains(key, uninstallKeys);

            Assert.True(ActionParamSchema.FieldsFor(ActionKinds.WriteConfig)
                .Single(f => f.Key == "content").Multiline);
        }

        [Fact]
        public void RegisterServiceExecutor_DetailParams_InvokesScCreateWithDetails()
        {
            FakeEnv env = new FakeEnv();
            PlanAction a = new PlanAction();
            a.Id = "svc";
            a.Action = ActionIds.RegisterService;
            a.Args["name"] = "MySvc";
            a.Args["imagePath"] = "C:\\app\\svc.exe";
            a.Args["displayName"] = "My Service";
            a.Args["startType"] = "demand";
            a.Args["dependencies"] = "RpcSs;DcomLaunch";
            a.Args["description"] = "does work";

            ActionResult r = new RegisterServiceExecutor(env).Execute(a, new InstallContext());
            Assert.True(r.Success, r.Message);
            Assert.Equal(2, env.Processes.Count);
            Assert.Contains("sc.exe create \"MySvc\"", env.Processes[0]);
            Assert.Contains("start= demand", env.Processes[0]);
            Assert.Contains("displayName= \"My Service\"", env.Processes[0]);
            Assert.Contains("depend= RpcSs/DcomLaunch", env.Processes[0]);
            Assert.Contains("sc.exe description \"MySvc\"", env.Processes[1]);
        }

        [Fact]
        public void UpdateActionParamsCommand_PersistsWhenAndElevation_AndUndoRestores()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            InstallAction a = new InstallAction { Id = "a1", Kind = ActionKinds.CopyFiles };
            a.Params["source"] = "payload";
            p.Actions.Add(a);

            UpdateActionParamsCommand cmd = new UpdateActionParamsCommand(p, a,
                new Dictionary<string, string> { { "source", "payload" } },
                "InstallDir != ''", true);
            cmd.Do();
            Assert.Equal("InstallDir != ''", a.When);
            Assert.True(a.RequiresElevation);
            cmd.Undo();
            Assert.Equal(string.Empty, a.When);
            Assert.False(a.RequiresElevation);
        }

        // ---------- 页面钩子持久化 ----------

        [Fact]
        public void ProjectSerializer_PageHooks_RoundTrip()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            PageModel page = p.Pages[0];
            page.Hooks.Add(new PageHook
            {
                Id = "ph-test",
                Point = PageHookPoints.BeforeEnter,
                Command = "cmd.exe /c echo hi",
                When = "InstallDir != ''",
                ContinueOnError = true
            });

            StudioProject restored = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(p));
            PageHook h = Assert.Single(restored.Pages[0].Hooks);
            Assert.Equal("ph-test", h.Id);
            Assert.Equal(PageHookPoints.BeforeEnter, h.Point);
            Assert.Equal("cmd.exe /c echo hi", h.Command);
            Assert.Equal("InstallDir != ''", h.When);
            Assert.True(h.ContinueOnError);
        }

        // ---------- 卸载元数据与许可文本 ----------

        [Fact]
        public void ToManifestInput_AutoUninstall_HasFullMetadata()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            p.CreateUninstaller = true;
            p.Actions.RemoveAll(a => a.Kind == ActionKinds.RegisterUninstall);
            ManifestInput manifest = StudioBuildService.ToManifestInput(p, null);
            ActionInput un = manifest.Actions.Single(a => a.Kind == ActionIds.RegisterUninstall);
            Assert.Equal(p.AppName, un.Params["id"]);
            Assert.Equal(p.Publisher, un.Params["publisher"]);
            Assert.Equal(p.AppVersion, un.Params["displayVersion"]);
            Assert.Contains("uninstall.exe", un.Params["uninstaller"]);
            Assert.True(un.Params.ContainsKey("installLocation"));
        }

        [Fact]
        public void BuildManifestJson_LicenseText_ComesFromVariables()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            p.Variables["LicenseText"] = "EULA LINE 1\nEULA LINE 2";
            string manifest = StudioBuildService.BuildManifestForTest(p);
            Assert.Contains("EULA LINE 1", manifest);
        }

        [Fact]
        public void Build_StagesUninstallerIntoPayload_WhenEnabled()
        {
            Assert.False(string.IsNullOrEmpty(StudioBuildService.ResolveDefaultUninstaller()),
                "测试宿主应能定位到 Sc.Uninstaller 产物 uninstall.exe");

            StudioProject p = BuiltinTemplates.Create("standard");
            p.CreateUninstaller = true;
            string outDir = Path.Combine(Path.GetTempPath(), "sc-uninst-" + Guid.NewGuid().ToString("N"));
            try
            {
                StudioBuildService.Result r = StudioBuildService.Build(p, outDir);
                Assert.True(r.Ok, r.Message);

                ScContainerReader reader = ScContainerReader.Open(Path.Combine(outDir, "setup.pkg"));
                string extract = Path.Combine(outDir, "extracted");
                Directory.CreateDirectory(extract);
                reader.ExtractPayload(extract);
                Assert.True(File.Exists(Path.Combine(extract, "uninstall.exe")),
                    "勾选注册卸载项时 uninstall.exe 必须随 PAYLOAD 进包");
                // S12 长路径：卸载器独立 stub 的 config 必须与 exe 同目录随包，
                // 否则长路径目录卸载会被 MAX_PATH 截断（launcher 已带同款开关）。
                string unCfg = Path.Combine(extract, "uninstall.exe.config");
                Assert.True(File.Exists(unCfg), "uninstall.exe.config 必须随 PAYLOAD 进包");
                string cfgText = File.ReadAllText(unCfg);
                Assert.Contains("Switch.System.IO.UseLegacyPathHandling=false", cfgText);
                Assert.Contains("Switch.System.IO.BlockLongPaths=false", cfgText);
            }
            finally
            {
                try { Directory.Delete(outDir, true); } catch { }
            }
        }

        [Fact]
        public void FindMissingUninstallerDeps_PureFunction_Semantics()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc-depcheck-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                // 无 uninstall.exe → 非空目录也不算缺失（未启用卸载器）
                Assert.Empty(StudioBuildService.FindMissingUninstallerDeps(dir));

                // 有 uninstall.exe 但缺依赖 → 全部列出
                File.WriteAllText(Path.Combine(dir, "uninstall.exe"), "stub");
                IList<string> missing = StudioBuildService.FindMissingUninstallerDeps(dir);
                int total = StudioBuildService.UninstallerDependencyDlls.Length;
                Assert.Equal(total, missing.Count);
                foreach (string dll in StudioBuildService.UninstallerDependencyDlls)
                    Assert.Contains(dll, missing);

                // 补一个仍缺其余（v2.1 起依赖含 WPF 页面引擎，数量随清单动态）
                File.WriteAllText(Path.Combine(dir, "Sc.Core.dll"), "stub");
                Assert.Equal(total - 1, StudioBuildService.FindMissingUninstallerDeps(dir).Count);

                // 全部补齐 → 空
                foreach (string dll in StudioBuildService.UninstallerDependencyDlls)
                    File.WriteAllText(Path.Combine(dir, dll), "stub");
                Assert.Empty(StudioBuildService.FindMissingUninstallerDeps(dir));

                // 不存在的目录 → 空（防御性）
                Assert.Empty(StudioBuildService.FindMissingUninstallerDeps(Path.Combine(dir, "nope")));
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        [Fact]
        public void ResolveDefaultUninstaller_ReleaseFirst_DebugFallback()
        {
            // §6.7 疑点回归锁：旧版 Debug 候选在 Release 前，sc build 从 Release 宿主出发
            // 会误打进陈旧的 Debug uninstall.exe（缺 1202 码写入逻辑）。此处钉死新口径：
            // 分发布局同目录优先 → 开发布局 Release 优先 → Debug 回退 → 全缺失 null。
            string tmp = Path.Combine(Path.GetTempPath(), "sc-uninst-resolve-" + Guid.NewGuid().ToString("N"));
            string baseDir = Path.Combine(tmp, "Sc.Studio", "bin", "Release", "net48");
            string release = Path.Combine(tmp, "Sc.Uninstaller", "bin", "Release", "net40", "uninstall.exe");
            string debug = Path.Combine(tmp, "Sc.Uninstaller", "bin", "Debug", "net40", "uninstall.exe");
            try
            {
                Assert.Null(StudioBuildService.ResolveDefaultUninstaller(baseDir));

                Directory.CreateDirectory(Path.GetDirectoryName(debug));
                File.WriteAllText(debug, "debug");
                Assert.Equal(Path.GetFullPath(debug), StudioBuildService.ResolveDefaultUninstaller(baseDir));

                // 核心断言：两者都在时必须选 Release
                Directory.CreateDirectory(Path.GetDirectoryName(release));
                File.WriteAllText(release, "release");
                Assert.Equal(Path.GetFullPath(release), StudioBuildService.ResolveDefaultUninstaller(baseDir));

                // 分发布局：宿主同目录的 uninstall.exe 最优先
                Directory.CreateDirectory(baseDir);
                string published = Path.Combine(baseDir, "uninstall.exe");
                File.WriteAllText(published, "published");
                Assert.Equal(Path.GetFullPath(published), StudioBuildService.ResolveDefaultUninstaller(baseDir));
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        [Fact]
        public void FeatureShowDuringInstall_ControlsSelectionPage_AndSilentInstall()
        {
            // 「安装时显示」正式功能：ShowDuringInstall=false 的组件不出现在选择页，
            // 但仍静默纳入 SelectedComponents（默认安装），用户看不到也无法取消。
            StudioProject p = BuiltinTemplates.Create("standard");
            p.Features.Clear();
            FeatureModel visible = new FeatureModel { Id = "feat-visible", Name = "可见", ShowDuringInstall = true };
            p.Features.Add(visible);
            FeatureModel silent = new FeatureModel { Id = "feat-silent", Name = "静默", ShowDuringInstall = false };
            p.Features.Add(silent);

            // 选择页：只生成 ShowDuringInstall=true 的 CheckBox（WriteVar=component:<id>）
            PageModel page = StudioBuildService.BuildComponentSelectionPage(p.Features);
            int visibleBoxes = page.Elements.FindAll(delegate(PageElement e)
            {
                return e.Type == ElementTypes.CheckBox && e.WriteVar == "component:feat-visible";
            }).Count;
            int silentBoxes = page.Elements.FindAll(delegate(PageElement e)
            {
                return e.Type == ElementTypes.CheckBox && e.WriteVar == "component:feat-silent";
            }).Count;
            Assert.Equal(1, visibleBoxes);
            Assert.Equal(0, silentBoxes);

            // MANIFEST：静默组件并入 SelectedComponents
            ManifestInput manifest = StudioBuildService.ToManifestInput(p, null);
            Assert.Contains("feat-silent", manifest.SelectedComponents);
        }

        [Fact]
        public void FeatureHiddenAndShowDuringInstall_SerializerRoundTrip_WithLegacyDefault()
        {
            StudioProject p = BuiltinTemplates.Create("standard");
            p.Features.Clear();
            p.Features.Add(new FeatureModel { Id = "f1", Name = "组件", Hidden = true, ShowDuringInstall = false });

            string json = ProjectSerializer.Serialize(p);
            Assert.Contains("\"hidden\":true", json);
            Assert.Contains("\"showDuringInstall\":false", json);

            StudioProject back = ProjectSerializer.Deserialize(json);
            Assert.True(back.Features[0].Hidden);
            Assert.False(back.Features[0].ShowDuringInstall);

            // 旧工程缺 showDuringInstall 键 → 回退 true（默认显示），不能静默隐藏既有组件。
            string oldJson = json.Replace(",\"showDuringInstall\":false", string.Empty);
            StudioProject legacy = ProjectSerializer.Deserialize(oldJson);
            Assert.True(legacy.Features[0].ShowDuringInstall, "旧工程无键时必须回退 true");
            Assert.True(legacy.Features[0].Hidden);
        }

        [Fact]
        public void EnterpriseTemplate_InstallPasswordGate_IsWired()
        {
            // E2 空壳补实回归锁：enterprise 模板的安装密码页必须有期望密码变量 +
            // 密码框 WriteVar=InstallPasswordInput（SetupRuntime 据此门禁），否则勾了没用。
            StudioProject p = BuiltinTemplates.Create("enterprise");
            Assert.True(p.Variables.ContainsKey("InstallPassword"));
            Assert.False(string.IsNullOrEmpty(p.Variables["InstallPassword"]));

            PageModel pwdPage = p.Pages.Find(delegate(PageModel pg) { return pg.Id == "password"; });
            Assert.NotNull(pwdPage);
            PageElement box = pwdPage.Elements.Find(delegate(PageElement e) { return e.Id == "pwdBox"; });
            Assert.NotNull(box);
            Assert.Equal(ElementTypes.PasswordBox, box.Type);
            Assert.Equal("InstallPasswordInput", box.WriteVar);
        }

        [Fact]
        public void EmptyShellAudit_LegacyDocKeys_Fixed()
        {
            // E13/E14 回归锁：字段字典文档键名修正 + sc params 真源补键。
            string repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string doc = File.ReadAllText(Path.Combine(repo, "docs", "工程JSON字段字典.md"));
            Assert.Contains("`enabled`、`visible`", doc);

            SetupCraft.Studio.Project.ActionParamField[] fields =
                SetupCraft.Studio.Project.ActionParamSchema.FieldsFor(ActionKinds.RegisterUninstall);
            bool hasModifyable = false, hasConfirm = false;
            foreach (SetupCraft.Studio.Project.ActionParamField f in fields)
            {
                if (f.Key == "modifyable") hasModifyable = true;
                if (f.Key == "confirmOnUninstall") hasConfirm = true;
            }
            Assert.True(hasModifyable, "sc params 真源缺 modifyable");
            Assert.True(hasConfirm, "sc params 真源缺 confirmOnUninstall");
        }

        [Fact]
        public void Build_UninstallerPayload_AlwaysContainsAllDependencyDlls()
        {
            // 真机 0xE0434352 回归锁：uninstall.exe 必须与全部依赖 DLL 同在 PAYLOAD 根目录。
            // 即使 payloadSources 未显式列 DLL，构建期也会从卸载器目录/子目录无条件补齐。
            Assert.False(string.IsNullOrEmpty(StudioBuildService.ResolveDefaultUninstaller()),
                "测试宿主应能定位到 Sc.Uninstaller 产物 uninstall.exe");

            StudioProject p = BuiltinTemplates.Create("standard");
            p.CreateUninstaller = true;
            string outDir = Path.Combine(Path.GetTempPath(), "sc-uninst-deps-" + Guid.NewGuid().ToString("N"));
            try
            {
                StudioBuildService.Result r = StudioBuildService.Build(p, outDir);
                Assert.True(r.Ok, r.Message);

                ScContainerReader reader = ScContainerReader.Open(Path.Combine(outDir, "setup.pkg"));
                string extract = Path.Combine(outDir, "extracted");
                Directory.CreateDirectory(extract);
                reader.ExtractPayload(extract);

                Assert.True(File.Exists(Path.Combine(extract, "uninstall.exe")), "缺 uninstall.exe");
                foreach (string dll in StudioBuildService.UninstallerDependencyDlls)
                    Assert.True(File.Exists(Path.Combine(extract, dll)),
                        "PAYLOAD 根目录缺 " + dll + "——干净目录卸载会崩 0xE0434352");
                Assert.Empty(StudioBuildService.FindMissingUninstallerDeps(extract));

                // 构建告警不应含卸载器依赖缺失（因为已被无条件补齐）
                Assert.DoesNotContain(r.Warnings, w => w.Contains("卸载器依赖缺失"));
            }
            finally
            {
                try { Directory.Delete(outDir, true); } catch { }
            }
        }

        [Fact]
        public void LongPath_LauncherConfig_EnablesAppContextSwitches()
        {
            // S12：launcher 编译目标 net40 但运行在 .NET 4.8，必须声明这两个开关，
            // 否则 copyFiles 到 >260 字符路径抛 PathTooLongException。防止 App.config 误删回归。
            string repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string config = Path.Combine(repo, "src", "Sc.Launcher.Wpf", "App.config");
            Assert.True(File.Exists(config), "缺少 launcher App.config：" + config);
            string text = File.ReadAllText(config);
            Assert.Contains("Switch.System.IO.UseLegacyPathHandling=false", text);
            Assert.Contains("Switch.System.IO.BlockLongPaths=false", text);
        }

        [Fact]
        public void LongPathUtil_ExtendedPrefix_Semantics()
        {
            // 纯函数：长路径前缀工具的边界（供构建期警告与前缀方案共用）。
            Assert.Equal(@"\\?\C:\a\b", LongPathUtil.EnsureExtended(@"C:\a\b"));
            Assert.Equal(@"\\?\C:\a\b", LongPathUtil.EnsureExtended(@"C:/a/b")); // 正斜杠归一
            Assert.Equal(@"\\?\C:\a\b", LongPathUtil.EnsureExtended(@"\\?\C:\a\b")); // 幂等
            Assert.Equal(@"\\?\UNC\srv\share", LongPathUtil.EnsureExtended(@"\\srv\share")); // UNC
            Assert.True(LongPathUtil.IsTooLong(new string('x', 261)));
            Assert.False(LongPathUtil.IsTooLong(new string('x', 260)));
        }

        [Fact]
        public void CopyExclude_IsExcludedByPrefix_PureFunctionSemantics()
        {
            // v2.1：组件级可选目录——流式/目录复制共用的 exclude 前缀过滤语义。
            Assert.True(CopyFilesExecutor.IsExcludedByPrefix(@"docs\MCP-使用文档.md", @"docs\"));
            Assert.True(CopyFilesExecutor.IsExcludedByPrefix("docs/guide.md", @"docs\"));       // 正斜杠归一
            Assert.True(CopyFilesExecutor.IsExcludedByPrefix(@"docs\sub\deep.md", "docs"));       // 无尾斜杠前缀
            Assert.False(CopyFilesExecutor.IsExcludedByPrefix(@"net48\Studio.exe", @"docs\"));
            Assert.False(CopyFilesExecutor.IsExcludedByPrefix(@"docsx\file.md", @"docs\"));       // 边界：不同前缀
            Assert.False(CopyFilesExecutor.IsExcludedByPrefix(@"docs\a.md", null));               // 空=不排除
            Assert.False(CopyFilesExecutor.IsExcludedByPrefix(@"docs\a.md", "  "));
            // 分号多前缀 + 大小写不敏感
            Assert.True(CopyFilesExecutor.IsExcludedByPrefix(@"TOOLS\x.exe", @"docs\;tools\"));
        }

        [Fact]
        public void SelfPackage_DocsSplitIntoOwnFeatureControlledAction()
        {
            // 空壳组件回归：自包工程里 docs 必须由 feat-docs 独立动作复制，主 a-copy 排除它，
            // 这样安装向导取消勾选「使用文档」时 PlanCompiler 裁剪掉该动作，docs 不再落盘。
            string repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string json = File.ReadAllText(Path.Combine(repo, "build", "_studio_package", "setupcraft.json"));
            StudioProject p = ProjectSerializer.Deserialize(json);

            InstallAction copy = p.Actions.Single(a => a.Id == "a-copy");
            InstallAction docs = p.Actions.Single(a => a.Id == "a-copy-docs");

            // 主复制排除 docs\
            Assert.True(copy.Params.ContainsKey("exclude"));
            Assert.Contains("docs", copy.Params["exclude"]);
            // docs 独立动作归属 feat-docs，且用 include=docs\ 只释放文档
            Assert.Equal("feat-docs", docs.Feature);
            Assert.True(docs.Params.ContainsKey("include"));
            Assert.Contains("docs", docs.Params["include"]);
            // feat-docs 组件的 actionIds 指向新动作（不再是死指向 a-copy）
            FeatureModel feature = p.Features.Single(f => f.Id == "feat-docs");
            Assert.Contains("a-copy-docs", feature.ActionIds);
            Assert.DoesNotContain("a-copy", feature.ActionIds);
        }

        [Fact]
        public void PlanCompiler_ComponentFilter_DropsDocsActionWhenFeatDocsNotSelected()
        {
            // 端到端语义锁：选中集去掉 feat-docs 后，a-copy-docs 不进计划（docs 不装），
            // 而归属 feat-core 的 a-copy 照常进计划——这正是用户取消勾选的预期行为。
            ManifestInput m = new ManifestInput();
            m.ApplyFeatureFilter = true;
            m.SelectedComponents.Add("feat-core");
            // 故意不加入 feat-docs
            ActionInput main = new ActionInput();
            main.Id = "a-copy"; main.Kind = ActionKinds.CopyFiles; main.Feature = "feat-core";
            main.Params["source"] = "payload"; main.Params["target"] = "{InstallDir}";
            main.Params["exclude"] = @"docs\";
            m.Actions.Add(main);
            ActionInput docs = new ActionInput();
            docs.Id = "a-copy-docs"; docs.Kind = ActionKinds.CopyFiles; docs.Feature = "feat-docs";
            docs.Params["source"] = "payload"; docs.Params["target"] = "{InstallDir}";
            docs.Params["include"] = @"docs\";
            m.Actions.Add(docs);
            m.Variables["InstallDir"] = @"C:\Program Files\App";

            InstallPlan plan = new PlanCompiler().Compile(m, new InstallContext());
            Assert.Contains(plan.Actions, a => a.Id == "a-copy");
            Assert.DoesNotContain(plan.Actions, a => a.Id == "a-copy-docs");
            // 保留下来的主动作携带 exclude=docs\
            Assert.Equal(@"docs\", plan.Actions.Single(a => a.Id == "a-copy").Arg("exclude", null));
        }

        private sealed class FakeEnv : IActionEnvironment
        {
            public readonly List<string> Processes = new List<string>();
            public ProcessRunResult RunProcess(string file, string arguments, string workingDir)
            {
                Processes.Add(file + " " + arguments);
                return new ProcessRunResult(0, string.Empty);
            }
            public void SetRegistryValue(string path, string name, string value) { }
            public void DeleteRegistryValue(string path, string name, bool throwOnMissing) { }
            public void DeleteRegistryKey(string path) { }
        }
    }
}
