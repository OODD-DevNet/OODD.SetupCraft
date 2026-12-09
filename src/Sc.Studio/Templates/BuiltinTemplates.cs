using System;
using System.Collections.Generic;
using SetupCraft.Core.Install;
using SetupCraft.Core.Model;
using SetupCraft.Studio.Project;

namespace SetupCraft.Studio.Templates
{
    /// <summary>
    /// 首批 5 套内置模板（docs/05 §5.2）：极简单页 / 标准向导 / 企业许可 / 绿色便携 / 游戏媒体。
    /// 硬要求（Q30）：开箱即用（成品而非示例）——每套都含完整页面 + 默认安装动作，
    /// 用户一路点"下一步"也能得到可用包。
    /// </summary>
    public static class BuiltinTemplates
    {
        public sealed class TemplateInfo
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string Description { get; set; }
        }

        private static readonly TemplateInfo[] _infos = new TemplateInfo[]
        {
            new TemplateInfo { Id = "minimal", Name = "极简单页", Description = "一页完成安装，适合轻量工具" },
            new TemplateInfo { Id = "standard", Name = "标准向导", Description = "欢迎/许可/组件/确认/完成（默认）" },
            new TemplateInfo { Id = "enterprise", Name = "企业许可", Description = "含许可协议与安装密码场景" },
            new TemplateInfo { Id = "portable", Name = "绿色便携", Description = "无注册表写入，仅释放文件" },
            new TemplateInfo { Id = "game", Name = "游戏媒体", Description = "大文件释放 + 进度展示" }
        };

        public static TemplateInfo[] All()
        {
            return _infos;
        }

        public static StudioProject Create(string id)
        {
            StudioProject p;
            if (string.Equals(id, "minimal", StringComparison.OrdinalIgnoreCase)) p = Minimal();
            else if (string.Equals(id, "enterprise", StringComparison.OrdinalIgnoreCase)) p = Enterprise();
            else if (string.Equals(id, "portable", StringComparison.OrdinalIgnoreCase)) p = Portable();
            else if (string.Equals(id, "game", StringComparison.OrdinalIgnoreCase)) p = Game();
            else p = Standard(); // 默认：标准向导
            AddLanguageComboIfMissing(p);
            AddInstallPathUiIfMissing(p);
            return p;
        }

        /// <summary>默认工程在首页面板放一对"路径输入框 + 浏览按钮"，安装位置选择开箱即用且可见可改。</summary>
        private static void AddInstallPathUiIfMissing(StudioProject p)
        {
            if (p.Pages == null || p.Pages.Count == 0) return;
            PageModel page = p.Pages[0];
            foreach (PageElement e in page.Elements)
                if (string.Equals(e.WriteVar, "InstallPath", StringComparison.OrdinalIgnoreCase)) return;
            page.Elements.Add(new PageElement
            {
                Id = "installPath", Type = ElementTypes.TextBox,
                Binding = "InstallPath", WriteVar = "InstallPath",
                X = 56, Y = 200, Width = 400, Height = 36, ToolTip = "安装目录"
            });
            page.Elements.Add(new PageElement
            {
                Id = "browseBtn", Type = ElementTypes.Button, Text = "浏览…",
                Variant = "browse", WriteVar = "InstallPath",
                X = 466, Y = 200, Width = 96, Height = 36
            });
        }

        /// <summary>
        /// 语言下拉是设计页上的普通控件（Variant=language），用户可自由摆放/删除；
        /// 模板只在首页面板右上角给一个默认位置，不再是宿主写死的 chrome。
        /// </summary>
        private static void AddLanguageComboIfMissing(StudioProject p)
        {
            if (p.Pages == null || p.Pages.Count == 0) return;
            foreach (PageElement e in p.Pages[0].Elements)
                if (string.Equals(e.Variant, "language", StringComparison.OrdinalIgnoreCase)) return;
            p.Pages[0].Elements.Add(new PageElement
            {
                Id = "languageCombo", Type = ElementTypes.ComboBox, Variant = "language",
                X = 470, Y = 34, Width = 130, Height = 28, ToolTip = "选择安装语言"
            });
        }

        private static StudioProject Base(string title)
        {
            StudioProject p = new StudioProject();
            p.AppName = title;
            p.AppVersion = "1.0.0";
            p.Publisher = "我的公司";
            p.Variables["InstallDir"] = @"C:\Program Files\" + title;
            // 默认只启用两种语言；用户在「多语言」页增删语种即决定安装器下拉里出现什么。
            p.I18n["zh-CN"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            p.I18n["en"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            return p;
        }

        private static StudioProject Minimal()
        {
            StudioProject p = Base("我的应用");
            p.Pages.Add(QuickPage("welcome", "安装", "欢迎安装 {AppName}", true));
            AddDefaultActions(p);
            return p;
        }

        private static StudioProject Standard()
        {
            StudioProject p = Base("我的应用");
            p.Pages.Add(QuickPage("welcome", "欢迎", "欢迎安装 {AppName}", true));
            // 许可页也放可编辑的页内导航按钮：否则运行时只有宿主兜底条（不是 PageElement，属性面板选不中），
            // 用户无法调整按钮样式/位置。勾选许可前 next 仍被 LicenseGate 禁用，门禁语义不变。
            PageModel lic = QuickPage("license", "许可协议", "请阅读并同意许可协议", true);
            // 只放一个带文案的 CheckBox：此前再加一条 Label("我已阅读…", x=60) 与
            // Check() 自带 Text="我同意" 在 x≈60 处叠字（用户截图"我我阅读…"）。
            lic.Elements.Add(Check("accept", 40, 262, "我已阅读并同意许可协议"));
            p.Pages.Add(lic);
            // U32：confirm 页用 install variant —— 点它立即开始安装，装完继续走后面的页。
            PageModel confirm = QuickPage("confirm", "确认安装", "一切就绪。点击“开始安装”，安装后将继续配置。", false);
            confirm.Elements.Add(Button("installBtn", "开始安装", "install", 460, 330));
            p.Pages.Add(confirm);
            // 安装成功后进入本页（配置/完成页）；可在 Studio 里加配置控件。末页完成按钮只关闭安装器。
            PageModel done = QuickPage("finish", "安装完成", "安装已完成。如需额外配置可在本页添加控件，点击“完成”退出。", false);
            done.Elements.Add(Button("finishBtn", "完成", "finish", 460, 330));
            p.Pages.Add(done);
            AddDefaultActions(p);
            AddDefaultFeatures(p);
            return p;
        }

        private static StudioProject Enterprise()
        {
            StudioProject p = Standard();
            p.AppName = "企业应用";
            // 安装密码门禁（空壳补实）：期望密码放工程变量 InstallPassword（明文，防误装非安全认证）；
            // 密码框 WriteVar=InstallPasswordInput，SetupRuntime 到达本页后比对，错误则禁止前进。
            p.Variables["InstallPassword"] = "123456";
            PageModel pwd = QuickPage("password", "安装密码", "请输入安装密码（演示模板默认 123456）", true);
            pwd.Elements.Add(new PageElement
            {
                Id = "pwdBox", Type = ElementTypes.PasswordBox, X = 200, Y = 200, Width = 240, Height = 36,
                WriteVar = "InstallPasswordInput", Binding = "InstallPasswordInput"
            });
            p.Pages.Insert(2, pwd);
            InstallAction reg = new InstallAction();
            reg.Id = "a-reg";
            reg.Kind = ActionKinds.WriteRegistry;
            reg.Params["key"] = @"HKLM\Software\OODD\MyApp";
            reg.Params["name"] = "Installed";
            reg.Params["value"] = "1";
            p.Actions.Add(reg);

            // Enterprise 在 Standard 基础上已含组件；此处不重复添加（Standard 已调用 AddDefaultFeatures）
            // L4：开箱即用的 Lua 示例脚本——用户在「Lua 脚本」页可直接看到"活的"钩子，
            // 演示白名单 API（Log/SetVar/FileExists）与安装前/后、卸载前/后四个时机。
            p.Scripts.Add(new ScriptEntry
            {
                Name = "示例：生命周期钩子",
                Source =
                    "-- 这些函数由安装器在对应时机自动调用；脚本页「试运行」可选钩子模拟。\r\n" +
                    "function on_before_install(ctx)\r\n" +
                    "  Log('安装前：检测到安装环境')\r\n" +
                    "  SetVar('DemoHookFired', 'before_install')\r\n" +
                    "end\r\n" +
                    "function on_after_install(ctx)\r\n" +
                    "  Log('安装后：安装完成')\r\n" +
                    "end\r\n" +
                    "function on_before_uninstall(ctx)\r\n" +
                    "  Log('卸载前：即将开始卸载')\r\n" +
                    "end\r\n" +
                    "function on_after_uninstall(ctx)\r\n" +
                    "  Log('卸载后：卸载完成')\r\n" +
                    "end\r\n",
                TimeoutMs = 0,
                MaxMemoryMb = 0
            });
            return p;
        }

        private static StudioProject Portable()
        {
            StudioProject p = Minimal();
            p.AppName = "便携工具";
            p.CreateShortcut = false;
            p.CreateUninstaller = false;
            p.InstallDirHint = "当前目录";
            p.Actions.Clear(); // 绿色版：仅释放文件，由 CopyFiles 默认动作承担
            p.Actions.Add(CopyAction());
            return p;
        }

        private static StudioProject Game()
        {
            StudioProject p = Standard();
            p.AppName = "游戏安装包";
            PageModel prog = QuickPage("progress", "正在安装", "正在释放游戏文件…", false);
            prog.Elements.Add(new PageElement { Id = "prog", Type = ElementTypes.ProgressBar, X = 60, Y = 230, Width = 520, Height = 14, Binding = "Progress" });
            p.Pages.Insert(3, prog);
            return p;
        }

        private static void AddDefaultFeatures(StudioProject p)
        {
            // 组件示例：核心程序必选；桌面快捷方式可选。让"组件"Tab 开箱即有内容，不再空白。
            FeatureModel core = new FeatureModel
            {
                Id = "feat-core", Name = "核心程序", Description = "主程序文件（必选）",
                Required = true, SelectedByDefault = true
            };
            core.ActionIds.Add("a-copy");
            p.Features.Add(core);
            FeatureModel shortcut = new FeatureModel
            {
                Id = "feat-shortcut", Name = "桌面快捷方式", Description = "在桌面创建启动图标",
                SelectedByDefault = true
            };
            shortcut.ActionIds.Add("a-shortcut");
            p.Features.Add(shortcut);
            foreach (InstallAction a in p.Actions)
            {
                if (a.Id == "a-copy") a.Feature = core.Id;
                if (a.Id == "a-shortcut") a.Feature = shortcut.Id;
            }
        }

        private static void AddDefaultActions(StudioProject p)
        {
            p.Actions.Add(CopyAction());
            InstallAction sc = new InstallAction();
            sc.Id = "a-shortcut";
            sc.Kind = ActionKinds.CreateShortcut;
            sc.Params["target"] = "{InstallDir}\\app.exe";
            sc.Params["location"] = "Desktop";
            p.Actions.Add(sc);
        }

        private static InstallAction CopyAction()
        {
            InstallAction a = new InstallAction();
            a.Id = "a-copy";
            a.Kind = ActionKinds.CopyFiles;
            a.Params["source"] = "payload";
            a.Params["target"] = "{InstallDir}";
            return a;
        }

        private static PageModel QuickPage(string id, string title, string headline, bool withButtons)
        {
            PageModel page = new PageModel();
            page.Id = id;
            page.Title = title;
            page.DesignWidth = 640;
            page.DesignHeight = 440;
            page.Elements.Add(Label("card", string.Empty, 24, 24, 592, 392).WithType(ElementTypes.Card));
            page.Elements.Add(Label("headline", headline, 56, 76, 528, 48).WithVariant("title"));
            page.Elements.Add(Label("subtitle", "本向导将引导您完成应用程序的安装，请按步骤操作。", 56, 130, 528, 28).WithVariant("subtitle"));
            if (withButtons)
            {
                // 次按钮描边、主按钮实心，整体右对齐于卡片底部（间距 12）
                page.Elements.Add(Button("backBtn", "上一步", "back", 400, 344));
                page.Elements.Add(Button("nextBtn", "下一步", "next", 508, 344));
            }
            return page;
        }

        private static PageElement Label(string id, string text, double x, double y, double w, double h)
        {
            PageElement e = new PageElement();
            e.Id = id; e.Type = ElementTypes.Label; e.Text = text;
            e.X = x; e.Y = y; e.Width = w; e.Height = h;
            return e;
        }

        private static PageElement Check(string id, double x, double y)
        {
            return Check(id, x, y, "我同意");
        }

        private static PageElement Check(string id, double x, double y, string text)
        {
            PageElement e = new PageElement();
            e.Id = id; e.Type = ElementTypes.CheckBox; e.Text = text;
            e.Binding = "LicenseAccepted"; e.WriteVar = "LicenseAccepted"; // 许可勾选真值来源（驱动门禁）
            e.X = x; e.Y = y; e.Width = 300; e.Height = 32;
            return e;
        }

        private static PageElement Button(string id, string text, string variant, double x, double y)
        {
            PageElement e = new PageElement();
            e.Id = id; e.Type = ElementTypes.Button; e.Text = text; e.Variant = variant;
            e.X = x; e.Y = y; e.Width = 96; e.Height = 40;
            return e;
        }
    }

    internal static class PageElementFluent
    {
        public static PageElement WithType(this PageElement e, string type) { e.Type = type; return e; }
        public static PageElement WithVariant(this PageElement e, string v) { e.Variant = v; return e; }
    }
}
