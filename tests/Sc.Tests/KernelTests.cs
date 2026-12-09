using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SetupCraft.Core.Context;
using SetupCraft.Core.Install;
using SetupCraft.Core.Plan;
using SetupCraft.Install;
using SetupCraft.Pack;
using Xunit;

namespace SetupCraft.Tests
{
    /// <summary>
    /// 安装内核测试（轨道 A + W10）：
    /// Plan 编译确定性、条件求值、事务/回滚、Journal 防篡改、区段容器往返/确定性/损坏检测。
    /// 全部在临时目录进行，不触碰真实系统状态（O41：注册表动作在本机按平台降级）。
    /// </summary>
    public class KernelTests
    {
        // ---------- 容器（W10） ----------

        private static PackageBuilder.Input SamplePackage()
        {
            PackageBuilder.Input p = new PackageBuilder.Input();
            p.ManifestJson = "{\"schemaVersion\":1,\"project\":{\"appName\":\"Demo\"}}";
            p.PagesJson = "{\"pages\":[{\"id\":\"welcome\"}]}";
            p.ThemeJson = "{\"preset\":\"Light\"}";
            p.PayloadDir = null;
            return p;
        }

        [Fact]
        public void Container_RoundTrip_AllFiveSections()
        {
            byte[] pkg = new PackageBuilder().Build(SamplePackage());
            ScContainerReader r = ScContainerReader.Parse(pkg);
            Assert.Equal(5, r.Entries.Count);
            foreach (string name in ScContainerFormat.AllSections) Assert.True(r.HasSection(name));
            Assert.True(r.VerifyAll());
            Assert.Contains("Demo", r.ReadText(ScContainerFormat.SecManifest, true));
            Assert.Contains("welcome", r.ReadText(ScContainerFormat.SecPages, true));
            Assert.Equal("{\"preset\":\"Light\"}", r.ReadText(ScContainerFormat.SecTheme, true));
        }

        [Fact]
        public void DirectoryPackage_RoundTrip_PreservesNamesAndContent()
        {
            // 回归拦截：写入=名长+名字+内容长+内容；读取必须同序（曾因顺序错位解出 0 个文件）
            string src = Path.Combine(Path.GetTempPath(), "sc-pack-src-" + Guid.NewGuid().ToString("N"));
            string dst = Path.Combine(Path.GetTempPath(), "sc-pack-dst-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(src, "sub"));
            try
            {
                File.WriteAllText(Path.Combine(src, "a.txt"), "hello");
                File.WriteAllText(Path.Combine(src, "sub", "b.txt"), "world");
                byte[] pkg = PackageBuilder.PackDirectory(src);

                PackageBuilder.Input inp = SamplePackage();
                inp.PayloadDir = src;
                byte[] container = new PackageBuilder().Build(inp);
                ScContainerReader r = ScContainerReader.Parse(container);
                r.ExtractPayload(dst);

                Assert.True(File.Exists(Path.Combine(dst, "a.txt")));
                Assert.True(File.Exists(Path.Combine(dst, "sub", "b.txt")));
                Assert.Equal("hello", File.ReadAllText(Path.Combine(dst, "a.txt")));
                Assert.Equal("world", File.ReadAllText(Path.Combine(dst, "sub", "b.txt")));
            }
            finally
            {
                if (Directory.Exists(src)) Directory.Delete(src, true);
                if (Directory.Exists(dst)) Directory.Delete(dst, true);
            }
        }

        [Fact]
        public void Container_IsDeterministic_ByteForByte()
        {
            byte[] a = new PackageBuilder().Build(SamplePackage());
            byte[] b = new PackageBuilder().Build(SamplePackage());
            Assert.Equal(a.Length, b.Length);
            for (int i = 0; i < a.Length; i++) Assert.Equal(a[i], b[i]);
        }

        [Fact]
        public void Container_DetectsTampering()
        {
            byte[] pkg = new PackageBuilder().Build(SamplePackage());
            ScContainerReader ok = ScContainerReader.Parse(pkg);
            Assert.True(ok.VerifyAll());

            // 篡改 MANIFEST 区段表条目中的 SHA-256 字段（条目起始 +48）
            // 直接改存储字节在 Deflate 下可能不改变解压结果，故改哈希更确定
            int manifestEntry = -1;
            for (int i = 0; i < ok.Entries.Count; i++)
                if (ok.Entries[i].Name == ScContainerFormat.SecManifest) manifestEntry = i;
            int idx = (int)ok.OverlayStart + ScContainerFormat.HeaderSize + manifestEntry * ScContainerFormat.EntrySize + 48;
            byte[] bad = (byte[])pkg.Clone();
            bad[idx] = (byte)(bad[idx] ^ 0xFF);

            ScContainerReader r = ScContainerReader.Parse(bad);
            Assert.False(r.VerifyAll()); // SHA 校验失败
            Assert.Throws<ScContainerException>(delegate { r.ReadSection(ScContainerFormat.SecManifest, true); });
        }

        [Fact]
        public void Container_BootstrapHeader_IsFirst24Bytes()
        {
            byte[] pkg = new PackageBuilder().Build(SamplePackage());
            ScContainerReader r = ScContainerReader.Parse(pkg);
            Assert.Equal(StubPlaceholder.Size, r.OverlayStart); // stub 在前
            int o = (int)r.OverlayStart;
            // stub 窄契约：overlay 前 24 字节 = magic[4] + version u32 + runtimeOffset i64 + runtimeSize i64
            Assert.Equal('S', (char)pkg[o]);
            Assert.Equal('C', (char)pkg[o + 1]);
            Assert.Equal('P', (char)pkg[o + 2]);
            Assert.Equal('K', (char)pkg[o + 3]);
            Assert.Equal(ScContainerFormat.FormatVersion, ReadU32(pkg, o + 4));
        }

        // ---------- Plan 编译 ----------

        private static ManifestInput SampleManifest()
        {
            ManifestInput m = new ManifestInput();
            m.Variables["InstallDir"] = @"C:\Apps\Demo";
            ActionInput a = new ActionInput();
            a.Id = "a-copy";
            a.Kind = ActionIds.CopyFiles;
            a.Params["source"] = "payload";
            a.Params["target"] = "{InstallDir}";
            m.Actions.Add(a);
            ActionInput b = new ActionInput();
            b.Id = "a-env";
            b.Kind = ActionIds.SetEnvVar;
            b.Params["name"] = "DEMO_HOME";
            b.Params["value"] = "{InstallDir}";
            m.Actions.Add(b);
            return m;
        }

        [Fact]
        public void CopyFilesExecutor_StreamPayloadFromStubbedExe_NoDeflateError()
        {
            // 端到端钉死用户报障："块的长度与它的补集不匹配"= PayloadStreamer 漏加 overlay。
            // 用带 stub 的 setup.exe（overlay>0）走真实 CopyFilesExecutor 的 payload://stream 分支，
            // 旧实现 seek 到 stub 的 PE 字节里会抛 InvalidDataException；修复后文件应原样落地。
            string root = Path.Combine(Path.GetTempPath(), "sc-e2e-copy-" + Guid.NewGuid().ToString("N"));
            try
            {
                string payload = Path.Combine(root, "payload");
                Directory.CreateDirectory(Path.Combine(payload, "bin"));
                File.WriteAllText(Path.Combine(payload, "app.exe"), "APP-BYTES");
                File.WriteAllText(Path.Combine(payload, "bin", "lib.dll"), "LIB-BYTES-LONG");

                PackageBuilder.Input input = new PackageBuilder.Input();
                input.ManifestJson = "{}";
                input.PagesJson = "{}";
                input.ThemeJson = "{}";
                input.PayloadDir = payload;
                PackageBuilder builder = new PackageBuilder();
                builder.IncludeStub = true; // 关键：制造 overlay>0，复现真实 setup.exe 形态
                string setup = Path.Combine(root, "setup.exe");
                File.WriteAllBytes(setup, builder.Build(input));

                string target = Path.Combine(root, "installed");
                PlanAction a = new PlanAction();
                a.Id = "a-copy";
                a.Action = ActionIds.CopyFiles;
                a.Args["source"] = "payload";
                a.Args["target"] = target;
                InstallContext ctx = new InstallContext();
                ctx.Set("payloadPackage", setup);

                ActionResult result = new CopyFilesExecutor().Execute(a, ctx);
                Assert.True(result.Success, result.Message);
                Assert.True(File.Exists(Path.Combine(target, "app.exe")));
                Assert.Equal("APP-BYTES", File.ReadAllText(Path.Combine(target, "app.exe")));
                Assert.Equal("LIB-BYTES-LONG", File.ReadAllText(Path.Combine(target, "bin", "lib.dll")));
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }

        [Fact]
        public void PlanCompiler_IsDeterministic_SameHash()
        {
            InstallPlan p1 = new PlanCompiler().Compile(SampleManifest(), new InstallContext());
            InstallPlan p2 = new PlanCompiler().Compile(SampleManifest(), new InstallContext());
            Assert.Equal(2, p1.Actions.Count);
            Assert.Equal(p1.PlanHash, p2.PlanHash);
            Assert.False(string.IsNullOrEmpty(p1.PlanHash));
            Assert.Equal(64, p1.PlanHash.Length); // SHA-256 hex
        }

        [Fact]
        public void PlanCompiler_ExpandsVariables_AndBuildsRollback()
        {
            InstallPlan p = new PlanCompiler().Compile(SampleManifest(), new InstallContext());
            Assert.Equal(@"C:\Apps\Demo", p.Actions[0].Arg("target", "")); // {InstallDir} 已展开
            Assert.NotNull(p.Actions[0].Rollback);
            Assert.Equal(ActionIds.DeleteFiles, p.Actions[0].Rollback.Action);
            Assert.NotNull(p.Actions[1].Rollback);
            Assert.Equal(ActionIds.RestoreEnvVar, p.Actions[1].Rollback.Action);
        }

        [Fact]
        public void PlanCondition_EvaluatesLimitedGrammar()
        {
            InstallContext ctx = new InstallContext();
            ctx.Set("components", "core;cli");
            ctx.Set("launchNow", "true");
            Assert.True(PlanCondition.Evaluate("osIs('windows')", ctx));
            Assert.False(PlanCondition.Evaluate("osIs('linux')", ctx));
            Assert.True(PlanCondition.Evaluate("components contains 'cli'", ctx));
            Assert.False(PlanCondition.Evaluate("components contains 'sdk'", ctx));
            Assert.True(PlanCondition.Evaluate("launchNow == true && osIs('windows')", ctx));
            Assert.True(PlanCondition.Evaluate("", ctx));
        }

        [Fact]
        public void PlanCompiler_FiltersFalseConditions()
        {
            ManifestInput m = SampleManifest();
            m.Actions[1].When = "osIs('linux')"; // Windows 上为假
            InstallPlan p = new PlanCompiler().Compile(m, new InstallContext());
            Assert.Single(p.Actions);
        }

        // ---------- 事务 / 回滚 ----------

        [Fact]
        public void Transaction_AllSucceed_Commits()
        {
            string temp = Path.Combine(Path.GetTempPath(), "sc-tx-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                InstallPlan plan = new PlanCompiler().Compile(SampleManifest(), new InstallContext());
                // 用 EnsureDir 替换 CopyFiles，避免依赖真实 payload
                plan.Actions.Clear();
                PlanAction a = new PlanAction();
                a.Id = "d1";
                a.Action = ActionIds.EnsureDir;
                a.Args["path"] = Path.Combine(temp, "sub");
                plan.Actions.Add(a);
                plan.Seal();

                TransactionRunner runner = NewRunner();
                using (Journal j = new Journal(Path.Combine(temp, "j.log")))
                {
                    InstallOutcome o = runner.Execute(plan, j, new InstallContext());
                    Assert.True(o.Success);
                    Assert.Equal("Committed", o.State);
                    Assert.True(Directory.Exists(Path.Combine(temp, "sub")));
                    Assert.True(j.Committed);
                }
                Assert.Equal("COMMIT", Journal.Inspect(Path.Combine(temp, "j.log")).Phase);
            }
            finally { Directory.Delete(temp, true); }
        }

        [Fact]
        public void Transaction_SecondStepFails_RollsBackFirst()
        {
            string temp = Path.Combine(Path.GetTempPath(), "sc-tx-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                // 步骤1：建目录（有逆动作 RemoveDirIfEmpty）；步骤2：缺少执行器 → 失败
                InstallPlan plan = new InstallPlan();
                PlanAction a = new PlanAction();
                a.Id = "d1"; a.Action = ActionIds.EnsureDir;
                a.Args["path"] = Path.Combine(temp, "sub");
                a.Rollback = new PlanAction();
                a.Rollback.Id = "rb-d1"; a.Rollback.Action = ActionIds.RemoveDirIfEmpty;
                a.Rollback.Args["path"] = Path.Combine(temp, "sub");
                plan.Actions.Add(a);

                PlanAction bad = new PlanAction();
                bad.Id = "bad"; bad.Action = "NoSuchAction"; bad.Args["x"] = "y";
                plan.Actions.Add(bad);
                plan.Seal();

                TransactionRunner runner = NewRunner();
                using (Journal j = new Journal(Path.Combine(temp, "j.log")))
                {
                    InstallOutcome o = runner.Execute(plan, j, new InstallContext());
                    Assert.False(o.Success);
                    Assert.Equal("RolledBack", o.State);
                    Assert.False(Directory.Exists(Path.Combine(temp, "sub"))); // 逆动作已执行
                    Assert.False(j.Committed); // 未 Commit
                }
                Assert.Equal("ROLLBACK", Journal.Inspect(Path.Combine(temp, "j.log")).Phase);
            }
            finally { Directory.Delete(temp, true); }
        }

        [Fact]
        public void Journal_DetectsTampering()
        {
            string temp = Path.Combine(Path.GetTempPath(), "sc-j-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                string path = Path.Combine(temp, "j.log");
                using (Journal j = new Journal(path)) { j.Open(); j.Intent("a1", "k1"); j.Done("a1", "k1"); j.Commit(); }
                Assert.Equal("COMMIT", Journal.Inspect(path).Phase);

                string[] lines = File.ReadAllLines(path);
                string[] f = lines[1].Split('|');
                f[4] = "tampered"; // 改 Result 字段
                lines[1] = string.Join("|", f);
                File.WriteAllLines(path, lines);

                Assert.Throws<JournalTamperException>(delegate { Journal.Inspect(path); });
            }
            finally { Directory.Delete(temp, true); }
        }

        [Fact]
        public void InstallSession_WritesProgressAndUninstallManifest_OnCommit()
        {
            FakeEnv env = new FakeEnv();
            TransactionRunner runner = new TransactionRunner();
            runner.Register(new RunExecutor(env));

            string dir = Path.Combine(Path.GetTempPath(), "sc-session-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                PlanAction a = Act("run1", ActionIds.Run, "command", "tool.exe /install");
                a.Rollback = Act("rb", "UndoRun", "command", "tool.exe /undo");
                runner.Register(new UndoRunExecutor(env)); // 逆动作执行器
                InstallPlan plan = new InstallPlan();
                plan.Actions.Add(a);
                plan.Seal();

                ScPageContext page = new ScPageContext();
                InstallSession session = new InstallSession(runner, dir);
                InstallOutcome o = session.Run(plan, new InstallContext(), page, Path.Combine(dir, "j.log"));

                Assert.True(o.Success, o.Error);
                Assert.Equal(1.0, page.Progress, 5); // 进度写回 context
                string um = Path.Combine(dir, "setupcraft-uninstall.json");
                Assert.True(File.Exists(um), "提交后应写卸载清单");
                UninstallManifest m = UninstallManifest.FromJson(File.ReadAllText(um));
                Assert.Single(m.Steps);
                Assert.Equal("UndoRun", m.Steps[0].RollbackAction);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void InstallPhaseStateMachine_FiresEvents_AndClampsProgress()
        {
            ScPageContext page = new ScPageContext();
            int phaseEvents = 0, progressEvents = 0;
            page.PhaseChanged += delegate(object s, EventArgs e) { phaseEvents++; };
            page.ProgressChanged += delegate(object s, EventArgs e) { progressEvents++; };

            Assert.Equal(InstallPhase.Wizard, page.Phase);
            page.SetPhase(InstallPhase.Wizard); // 同态不触发事件
            Assert.Equal(0, phaseEvents);
            page.SetPhase(InstallPhase.Installing);
            Assert.Equal(InstallPhase.Installing, page.Phase);
            Assert.Equal(1, phaseEvents);

            page.SetProgress(-1, "a1", "执行中");
            Assert.Equal(0, page.Progress, 5);
            page.SetProgress(2, "a2", "完成");
            Assert.Equal(1, page.Progress, 5);
            Assert.Equal("a2", page.ProgressActionId);
            Assert.Equal("完成", page.ProgressLabel);
            Assert.Equal(2, progressEvents);

            page.SetPhase(InstallPhase.Succeeded);
            Assert.Equal(InstallPhase.Succeeded, page.Phase);
            Assert.Equal(2, phaseEvents);
        }

        [Fact]
        public void InstallSession_ReportsDetailedProgress_ActionIdAndPhase()
        {
            FakeEnv env = new FakeEnv();
            TransactionRunner runner = new TransactionRunner();
            runner.Register(new RunExecutor(env));
            string dir = Path.Combine(Path.GetTempPath(), "sc-prog-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                PlanAction a = Act("run1", ActionIds.Run, "command", "tool.exe /install");
                a.Rollback = Act("rb", "UndoRun", "command", "tool.exe /undo");
                runner.Register(new UndoRunExecutor(env));
                InstallPlan plan = new InstallPlan();
                plan.Actions.Add(a);
                plan.Seal();

                ScPageContext page = new ScPageContext();
                InstallSession session = new InstallSession(runner, dir);
                session.Run(plan, new InstallContext(), page, Path.Combine(dir, "j.log"));

                Assert.Equal(1.0, page.Progress, 5);
                Assert.Equal("完成", page.ProgressLabel); // 末帧 Report(..., "完成")
            }
            finally { Directory.Delete(dir, true); }
        }

        private sealed class UndoRunExecutor : IActionExecutor
        {
            private readonly FakeEnv _env;
            public UndoRunExecutor(FakeEnv env) { _env = env; }
            public string ActionId { get { return "UndoRun"; } }
            public ActionResult Execute(PlanAction action, InstallContext ctx)
            {
                _env.Processes.Add("UNDO:" + action.Arg("command", ""));
                return ActionResult.Ok("undo");
            }
        }

        [Fact]
        public void UninstallManifest_FromPlan_ReversesRollbacks_AndRoundTrips()
        {
            PlanAction a1 = Act("copy", ActionIds.CopyFiles);
            a1.Rollback = Act("rb-copy", ActionIds.DeleteFiles, "target", "C:\\app");
            PlanAction a2 = Act("reg", ActionIds.WriteRegistry);
            a2.Rollback = Act("rb-reg", ActionIds.DeleteRegistryValue, "key", "HKCU\\Software\\App");
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(a1);
            plan.Actions.Add(a2);
            plan.Seal();

            InstallContext ctx = new InstallContext();
            ctx.Set("AppName", "Demo");
            ctx.Set("AppVersion", "2.0");
            ctx.Set("InstallPath", "C:\\app");
            UninstallManifest m = UninstallManifest.FromPlan(plan, ctx);
            Assert.Equal("Demo", m.AppName);
            Assert.Equal(2, m.Steps.Count);
            Assert.Equal(ActionIds.DeleteFiles, m.Steps[0].RollbackAction);
            Assert.Equal(ActionIds.DeleteRegistryValue, m.Steps[1].RollbackAction);

            string json = m.ToJson();
            UninstallManifest q = UninstallManifest.FromJson(json);
            Assert.Equal(2, q.Steps.Count);
            Assert.Equal("C:\\app", q.Steps[0].Args["target"]);
            Assert.Equal(m.ToJson(), q.ToJson()); // 确定性
        }

        [Fact]
        public void UninstallRunner_NullManifest_WritesErrorCode1201()
        {
            UninstallOutcome o = new UninstallRunner(new TransactionRunner()).Run(null, new InstallContext());
            Assert.False(o.Success);
            Assert.Equal(InstallErrorCodes.UninstallManifestEmpty, o.ErrorCode);
            Assert.Equal("卸载清单为空", o.Error);
        }

        [Fact]
        public void UninstallRunner_BeforeHookFails_WritesErrorCode1202()
        {
            InstallContext ctx = new InstallContext();
            ctx.Set("InstallPath", "C:\\app");
            UninstallManifest m = new UninstallManifest();
            m.InstallDir = "C:\\app";
            m.BeforeHooks.Add(new UninstallManifest.UninstallHook
            {
                Id = "ub-fail", Command = "cmd /c exit 1", ContinueOnError = false
            });
            RecordingHook hooks = new RecordingHook { Fail = true };
            UninstallOutcome o = new UninstallRunner(new TransactionRunner(), hooks).Run(m, ctx);
            Assert.False(o.Success);
            Assert.Equal(InstallErrorCodes.UninstallHookFailed, o.ErrorCode);
            Assert.Contains("卸载前钩子失败", o.Error);
        }

        [Fact]
        public void UninstallRunner_Success_WritesNoErrorCode()
        {
            UninstallManifest m = new UninstallManifest();
            m.InstallDir = "C:\\app";
            UninstallOutcome o = new UninstallRunner(new TransactionRunner()).Run(m, new InstallContext());
            Assert.True(o.Success);
            Assert.Equal(InstallErrorCodes.None, o.ErrorCode);
        }

        [Fact]
        public void UninstallRunner_ExecutesSteps_InReverseOrder()
        {
            FakeEnv env = new FakeEnv();
            TransactionRunner runner = new TransactionRunner();
            runner.Register(new RunExecutor(env));

            UninstallManifest m = new UninstallManifest();
            UninstallManifest.UninstallStep s1 = new UninstallManifest.UninstallStep
            { SourceActionId = "first", RollbackAction = ActionIds.Run };
            s1.Args["command"] = "undo-first.exe";
            UninstallManifest.UninstallStep s2 = new UninstallManifest.UninstallStep
            { SourceActionId = "second", RollbackAction = ActionIds.Run };
            s2.Args["command"] = "undo-second.exe";
            m.Steps.Add(s1);
            m.Steps.Add(s2);

            UninstallOutcome o = new UninstallRunner(runner).Run(m, new InstallContext());
            Assert.True(o.Success);
            Assert.Equal(2, env.Processes.Count);
            // 逆序：后加入的 second 先撤销
            Assert.Contains("undo-second.exe", env.Processes[0]);
            Assert.Contains("undo-first.exe", env.Processes[1]);
        }

        // ---------- 生命周期钩子 ----------
        private sealed class RecordingHook : IHookExecutor
        {
            public readonly List<string> Fired = new List<string>();
            public bool Fail = false;
            public HookResult Execute(PlanHook hook, InstallContext ctx)
            {
                Fired.Add(hook.Point + ":" + hook.Id + (string.IsNullOrEmpty(hook.ActionFilter) ? "" : "@" + hook.ActionFilter));
                return Fail ? new HookResult(false, "hook-fail") : new HookResult(true, "ok");
            }
        }

        private static PlanAction HookStep(string id)
        {
            PlanAction a = Act(id, ActionIds.Run, "command", "tool-" + id + ".exe");
            a.Rollback = Act("rb-" + id, "UndoRun", "command", "undo-" + id + ".exe");
            return a;
        }

        private static PlanHook Hook(string id, string point, bool cont = false, string filter = "")
        {
            PlanHook h = new PlanHook();
            h.Id = id; h.Point = point; h.Command = "cmd " + id; h.ContinueOnError = cont; h.ActionFilter = filter;
            return h;
        }

        [Fact]
        public void Hooks_FireAtAllLifecyclePoints_OnSuccess()
        {
            RecordingHook hooks = new RecordingHook();
            TransactionRunner runner = new TransactionRunner();
            runner.Register(new RunExecutor(new FakeEnv()));
            runner.Register(new UndoRunExecutor(new FakeEnv()));
            runner.OnHookExecutor(hooks);

            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(HookStep("s1"));
            plan.Hooks.Add(Hook("h1", HookPoints.BeforeInstall));
            plan.Hooks.Add(Hook("h2", HookPoints.BeforeStep, filter: "s1"));
            plan.Hooks.Add(Hook("h3", HookPoints.AfterStep, filter: "s1"));
            plan.Hooks.Add(Hook("h4", HookPoints.AfterInstall));
            plan.Seal();

            string dir = Path.Combine(Path.GetTempPath(), "sc-hook-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                using (Journal j = new Journal(Path.Combine(dir, "j.log")))
                {
                    InstallOutcome o = runner.Execute(plan, j, new InstallContext());
                    Assert.True(o.Success, o.Error);
                }
                Assert.Equal("beforeInstall:h1", hooks.Fired[0]);
                Assert.Contains("beforeStep:h2@s1", hooks.Fired);
                Assert.Contains("afterStep:h3@s1", hooks.Fired);
                Assert.Equal("afterInstall:h4", hooks.Fired[hooks.Fired.Count - 1]);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void Hook_BeforeInstallFailure_AbortsWithoutExecutingActions()
        {
            RecordingHook hooks = new RecordingHook { Fail = true };
            FakeEnv env = new FakeEnv();
            TransactionRunner runner = new TransactionRunner();
            runner.Register(new RunExecutor(env));
            runner.OnHookExecutor(hooks);
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(HookStep("s1"));
            plan.Hooks.Add(Hook("h", HookPoints.BeforeInstall)); // 不可忽略失败
            plan.Seal();

            string dir = Path.Combine(Path.GetTempPath(), "sc-hook-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                using (Journal j = new Journal(Path.Combine(dir, "j.log")))
                {
                    InstallOutcome o = runner.Execute(plan, j, new InstallContext());
                    Assert.False(o.Success);
                    Assert.Equal("Failed", o.State);
                }
                Assert.Empty(env.Processes); // 安装前失败，动作一个都没跑
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void Hook_ContinueOnError_DoesNotAbort()
        {
            RecordingHook hooks = new RecordingHook { Fail = true };
            FakeEnv env = new FakeEnv();
            TransactionRunner runner = new TransactionRunner();
            runner.Register(new RunExecutor(env));
            runner.Register(new UndoRunExecutor(new FakeEnv()));
            runner.OnHookExecutor(hooks);
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(HookStep("s1"));
            plan.Hooks.Add(Hook("h", HookPoints.BeforeInstall, cont: true)); // 忽略失败
            plan.Seal();

            string dir = Path.Combine(Path.GetTempPath(), "sc-hook-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                using (Journal j = new Journal(Path.Combine(dir, "j.log")))
                {
                    InstallOutcome o = runner.Execute(plan, j, new InstallContext());
                    Assert.True(o.Success, o.Error);
                }
                Assert.Single(env.Processes); // 动作照常执行
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void RunHookExecutor_ActuallyInvokesCommand()
        {
            FakeEnv env = new FakeEnv();
            RunHookExecutor exec = new RunHookExecutor(env);
            PlanHook h = Hook("h", HookPoints.BeforeInstall);
            h.Command = "notifier.exe /begin";

            HookResult ok = exec.Execute(h, new InstallContext());
            Assert.True(ok.Success, ok.Message);
            Assert.Single(env.Processes);
            Assert.Contains("notifier.exe /begin", env.Processes[0]);

            env.ExitCode = 5; // 非零退出码 = 钩子失败
            HookResult fail = exec.Execute(h, new InstallContext());
            Assert.False(fail.Success);
            Assert.Contains("退出码 5", fail.Message);
        }

        [Fact]
        public void Hooks_ArePartOfPlanHash_AndSurviveManifestRoundTrip()
        {
            ManifestInput m = new ManifestInput();
            m.Hooks.Add(new HookDef { Id = "h", Point = HookPoints.BeforeInstall, Command = "echo hi" });
            InstallPlan p1 = new PlanCompiler().Compile(m, new InstallContext());
            ManifestInput m2 = new ManifestInput();
            m2.Hooks.Add(new HookDef { Id = "h", Point = HookPoints.BeforeInstall, Command = "echo hi" });
            InstallPlan p2 = new PlanCompiler().Compile(m2, new InstallContext());
            Assert.Equal(p1.PlanHash, p2.PlanHash); // 确定性

            ManifestInput m3 = new ManifestInput();
            m3.Hooks.Add(new HookDef { Id = "h", Point = HookPoints.BeforeInstall, Command = "echo different" });
            InstallPlan p3 = new PlanCompiler().Compile(m3, new InstallContext());
            Assert.NotEqual(p1.PlanHash, p3.PlanHash); // 钩子变化 → hash 变化

            ManifestDocument doc = new ManifestDocument();
            doc.Manifest = m;
            ManifestDocument back = ManifestSerializer.Deserialize(ManifestSerializer.Serialize(doc));
            Assert.Single(back.Manifest.Hooks);
            Assert.Equal(HookPoints.BeforeInstall, back.Manifest.Hooks[0].Point);
            Assert.Equal("echo hi", back.Manifest.Hooks[0].Command);
        }

        [Fact]
        public void ExtractFiles_PayloadPlaceholder_CopiesFromCtxPayloadDir()
        {
            string payload = Path.Combine(Path.GetTempPath(), "sc-payload-" + Guid.NewGuid().ToString("N"));
            string target = Path.Combine(Path.GetTempPath(), "sc-target-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(payload);
            File.WriteAllText(Path.Combine(payload, "app.exe"), "APP");
            Directory.CreateDirectory(Path.Combine(payload, "lib"));
            File.WriteAllText(Path.Combine(payload, "lib", "core.dll"), "CORE");
            try
            {
                InstallContext ctx = new InstallContext();
                ctx.Set("payloadDir", payload);
                ctx.Set("InstallPath", target);
                PlanAction a = Act("extract", ActionIds.ExtractFiles, "source", "payload", "target", "");
                a.IdempotencyKey = "ExtractFiles:" + target;

                ActionResult r = new ExtractFilesExecutor().Execute(a, ctx);
                Assert.True(r.Success, r.Message);
                Assert.True(File.Exists(Path.Combine(target, "app.exe")));
                Assert.True(File.Exists(Path.Combine(target, "lib", "core.dll")));

                // 缺省 target（空）回退到 InstallPath；回滚清单登记到幂等键
                Assert.False(string.IsNullOrEmpty(ctx.Get("__copied_" + a.IdempotencyKey, null)));

                // {payloadDir} 占位符形式同样解析
                PlanAction b = Act("extract2", ActionIds.ExtractFiles, "source", "{payloadDir}", "target", "");
                b.IdempotencyKey = "ExtractFiles:2";
                ActionResult r2 = new ExtractFilesExecutor().Execute(b, ctx);
                Assert.True(r2.Success, r2.Message);
            }
            finally
            {
                if (Directory.Exists(payload)) Directory.Delete(payload, true);
                if (Directory.Exists(target)) Directory.Delete(target, true);
            }
        }

        [Fact]
        public void Hooks_WrittenToJournal_AndSkippedOnResume()
        {
            RecordingHook hooks = new RecordingHook();
            FakeEnv env = new FakeEnv();
            TransactionRunner runner = new TransactionRunner();
            runner.Register(new RunExecutor(env));
            runner.OnHookExecutor(hooks);

            PlanAction a1 = Act("step1", ActionIds.Run, "command", "first.exe");
            a1.IdempotencyKey = "k-first";
            PlanHook before = Hook("hb", HookPoints.BeforeInstall);
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(a1);
            plan.Hooks.Add(before);
            plan.Seal();

            string dir = Path.Combine(Path.GetTempPath(), "sc-hookj-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string jpath = Path.Combine(dir, "j.log");
            try
            {
                // 第一次执行成功，钩子应写入 Journal（hook: 幂等键）
                using (Journal j = new Journal(jpath))
                {
                    InstallOutcome o = runner.Execute(plan, j, new InstallContext());
                    Assert.True(o.Success, o.Error);
                }
                Journal.JournalState st = Journal.Inspect(jpath);
                Assert.Contains("hook:beforeInstall:hb", st.CompletedKeys);

                // 续装：钩子已完成 → 跳过，不再触发；动作也跳过
                RecordingHook hooks2 = new RecordingHook();
                TransactionRunner runner2 = new TransactionRunner();
                runner2.Register(new RunExecutor(env));
                runner2.OnHookExecutor(hooks2);
                string resumeLog;
                using (Journal j2 = new Journal(jpath))
                {
                    j2.Resume();
                    InstallOutcome o2 = runner2.ExecuteResumable(plan, j2, new InstallContext(), st);
                    Assert.True(o2.Success, o2.Error);
                    resumeLog = string.Join("|", o2.Log.ToArray());
                }
                Assert.Empty(hooks2.Fired); // 续装不重跑钩子
                Assert.Contains("续装跳过", resumeLog);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void UninstallManifest_CapturesUninstallHooks_AndRunnerExecutesThem()
        {
            PlanAction a1 = Act("copy", ActionIds.CopyFiles);
            a1.Rollback = Act("rb-copy", ActionIds.DeleteFiles, "target", "C:\\app");
            InstallPlan plan = new InstallPlan();
            plan.Actions.Add(a1);
            plan.Hooks.Add(Hook("ub", HookPoints.BeforeUninstall));
            plan.Hooks.Add(Hook("ua", HookPoints.AfterUninstall));
            plan.Seal();

            InstallContext ctx = new InstallContext();
            ctx.Set("AppName", "Demo");
            ctx.Set("InstallPath", "C:\\app");
            UninstallManifest m = UninstallManifest.FromPlan(plan, ctx);
            Assert.Single(m.BeforeHooks);
            Assert.Single(m.AfterHooks);
            Assert.Equal("ub", m.BeforeHooks[0].Id);
            Assert.Equal("ua", m.AfterHooks[0].Id);

            // JSON 往返保留钩子
            UninstallManifest back = UninstallManifest.FromJson(m.ToJson());
            Assert.Single(back.BeforeHooks);
            Assert.Single(back.AfterHooks);

            // UninstallRunner 真执行 before/after 钩子（用 RecordingHook 观察点）
            RecordingHook hooks = new RecordingHook();
            TransactionRunner runner = new TransactionRunner();
            UninstallRunner ur = new UninstallRunner(runner, hooks);
            UninstallOutcome o = ur.Run(m, new InstallContext());
            Assert.Equal("beforeUninstall:ub", hooks.Fired[0]);
            Assert.Equal("afterUninstall:ua", hooks.Fired[hooks.Fired.Count - 1]);
        }

        [Fact]
        public void CrashResume_SkipsCompletedSteps_AndStillWritesDone()
        {
            FakeEnv env = new FakeEnv();
            TransactionRunner runner = new TransactionRunner();
            runner.Register(new RunExecutor(env));

            string dir = Path.Combine(Path.GetTempPath(), "sc-resume-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string jpath = Path.Combine(dir, "j.log");
            try
            {
                PlanAction a1 = Act("step1", ActionIds.Run, "command", "first.exe");
                a1.IdempotencyKey = "k-first";
                PlanAction a2 = Act("step2", ActionIds.Run, "command", "second.exe");
                a2.IdempotencyKey = "k-second";
                InstallPlan plan = new InstallPlan();
                plan.Actions.Add(a1);
                plan.Actions.Add(a2);
                plan.Seal();

                // 伪造"崩溃前已完成第一步"的 journal：写 HEAD + Intent/DONE(step1)，不写 COMMIT
                using (Journal j = new Journal(jpath))
                {
                    j.Open();
                    j.Intent("step1", "k-first");
                    j.Done("step1", "k-first");
                }
                Journal.JournalState st = Journal.Inspect(jpath);
                Assert.False(st.Commited);
                Assert.Contains("k-first", st.CompletedKeys);

                // 续装：应跳过 step1、只执行 step2
                using (Journal j2 = new Journal(jpath))
                {
                    j2.Resume();
                    InstallOutcome o = runner.ExecuteResumable(plan, j2, new InstallContext(), st);
                    Assert.True(o.Success, o.Error);
                    Assert.Equal("Committed", o.State);
                    Assert.Single(env.Processes);
                    Assert.Contains("second.exe", env.Processes[0]);
                }
                Assert.True(Journal.Inspect(jpath).Commited, "续装完成应写 COMMIT");
            }
            finally { Directory.Delete(dir, true); }
        }

        private static TransactionRunner NewRunner()
        {
            TransactionRunner r = new TransactionRunner();
            ExecutorRegistry.RegisterAll(r);
            return r;
        }

        // ---------- 做实的平台动作（Fake 环境，不触碰真实系统） ----------

        private sealed class FakeEnv : IActionEnvironment
        {
            public readonly List<string> Processes = new List<string>();
            public readonly List<string> SetValues = new List<string>();
            public readonly List<string> DeletedKeys = new List<string>();
            public int ExitCode = 0;

            public ProcessRunResult RunProcess(string file, string arguments, string workingDir)
            {
                Processes.Add(file + " " + arguments);
                return new ProcessRunResult(ExitCode, "fake-output");
            }
            public void SetRegistryValue(string path, string name, string value)
            { SetValues.Add(path + "|" + name + "|" + value); }
            public void DeleteRegistryValue(string path, string name, bool throwOnMissing)
            { DeletedKeys.Add(path + "|" + name); }
            public void DeleteRegistryKey(string path) { DeletedKeys.Add("KEY:" + path); }
        }

        private static PlanAction Act(string id, string action, params string[] kv)
        {
            PlanAction a = new PlanAction();
            a.Id = id;
            a.Action = action;
            for (int i = 0; i + 1 < kv.Length; i += 2) a.Args[kv[i]] = kv[i + 1];
            return a;
        }

        [Fact]
        public void RegisterServiceExecutor_InvokesScCreate_AndRollbackDeletes()
        {
            FakeEnv env = new FakeEnv();
            RegisterServiceExecutor exec = new RegisterServiceExecutor(env);
            UnregisterServiceExecutor undo = new UnregisterServiceExecutor(env);
            InstallContext ctx = new InstallContext();
            PlanAction a = Act("svc", ActionIds.RegisterService, "name", "MySvc", "imagePath", "C:\\app\\svc.exe");
            a.IdempotencyKey = "k1";
            ActionResult r = exec.Execute(a, ctx);
            Assert.True(r.Success, r.Message);
            Assert.Single(env.Processes);
            Assert.Contains("sc.exe create \"MySvc\"", env.Processes[0]);
            Assert.Contains("binPath= \"C:\\app\\svc.exe\"", env.Processes[0]);

            PlanAction rb = Act("rb-svc", ActionIds.UnregisterService, "name", "MySvc");
            rb.IdempotencyKey = "rb:k1";
            Assert.True(undo.Execute(rb, ctx).Success);
            Assert.Equal(2, env.Processes.Count);
            Assert.Contains("sc.exe delete \"MySvc\"", env.Processes[1]);
        }

        [Fact]
        public void FileAssociationExecutor_WritesClasses_AndRollbackDeletes()
        {
            FakeEnv env = new FakeEnv();
            FileAssociationExecutor exec = new FileAssociationExecutor(env);
            RemoveFileAssociationExecutor undo = new RemoveFileAssociationExecutor(env);
            InstallContext ctx = new InstallContext();
            PlanAction a = Act("fa", ActionIds.FileAssociation, "ext", ".myapp", "progId", "MyApp.File");
            a.IdempotencyKey = "k2";
            Assert.True(exec.Execute(a, ctx).Success);
            Assert.Equal(2, env.SetValues.Count);
            Assert.Contains(@"HKCU\Software\Classes\.myapp|", env.SetValues[0]);
            Assert.Contains(@"MyApp.File\shell\open\command", env.SetValues[1]);

            PlanAction rb = Act("rb-fa", ActionIds.RemoveFileAssociation);
            rb.IdempotencyKey = "rb:k2";
            Assert.True(undo.Execute(rb, ctx).Success);
            Assert.Equal(2, env.DeletedKeys.Count); // ext 键 + ProgID 键
        }

        [Fact]
        public void RunExecutor_ExecutesCommand_AndSplitsQuotedPath()
        {
            FakeEnv env = new FakeEnv();
            RunExecutor exec = new RunExecutor(env);
            InstallContext ctx = new InstallContext();
            PlanAction a = Act("run", ActionIds.Run, "command", "\"C:\\Program Files\\app\\setup.exe\" /quiet");
            Assert.True(exec.Execute(a, ctx).Success);
            Assert.Single(env.Processes);
            // env 收到的是拆分后的 file(去引号) + arguments
            Assert.Contains("setup.exe /quiet", env.Processes[0]);

            string file, args;
            RunExecutor.SplitCommand("\"C:\\Program Files\\app\\setup.exe\" /quiet", out file, out args);
            Assert.Equal("C:\\Program Files\\app\\setup.exe", file);
            Assert.Equal("/quiet", args);
        }

        [Fact]
        public void RunExecutor_NonZeroExit_FailsForRollback()
        {
            FakeEnv env = new FakeEnv();
            env.ExitCode = 3;
            RunExecutor exec = new RunExecutor(env);
            PlanAction a = Act("run", ActionIds.Run, "command", "bad.exe");
            ActionResult r = exec.Execute(a, new InstallContext());
            Assert.False(r.Success);
            Assert.Contains("退出码 3", r.Message);
        }

        [Fact]
        public void Transaction_RunAction_NoLongerMissingExecutor()
        {
            // 回归拦截：过去 ActionIds.Run 有 ID 但 ExecutorRegistry 没注册，进 Plan 必回滚。
            FakeEnv env = new FakeEnv();
            TransactionRunner runner = new TransactionRunner();
            runner.Register(new RunExecutor(env));

            string temp = Path.Combine(Path.GetTempPath(), "sc-run-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                PlanAction a = Act("run1", ActionIds.Run, "command", "mytool.exe /install");
                a.IdempotencyKey = "run:k1";
                InstallPlan plan = new InstallPlan();
                plan.Actions.Add(a);
                plan.Seal();

                using (Journal j = new Journal(Path.Combine(temp, "j.log")))
                {
                    InstallOutcome o = runner.Execute(plan, j, new InstallContext());
                    Assert.True(o.Success, o.Error);
                    Assert.Equal("Committed", o.State);
                    Assert.DoesNotContain("缺少执行器", string.Join(" ", o.Log));
                }
                Assert.Single(env.Processes);
            }
            finally { Directory.Delete(temp, true); }
        }

        private static uint ReadU32(byte[] b, int o)
        {
            uint v = 0;
            for (int i = 3; i >= 0; i--) v = (v << 8) | b[o + i];
            return v;
        }
    }
}
