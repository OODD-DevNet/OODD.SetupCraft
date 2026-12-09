using System;
using System.Collections.Generic;
using SetupCraft.Core.Model;
using SetupCraft.Core.Plan;
using SetupCraft.Core.Serialization;

namespace SetupCraft.Studio.Project
{
    /// <summary>
    /// 工程 <-> JSON（setupcraft.json）。复用 Sc.Core 的确定性 JSON DOM（键排序）。
    /// 页面部分委托 PageModelSerializer，但这里把 PageModel 作为 JsonValue 内嵌，
    /// 保证整份工程文件确定性（W11 ③）。
    /// MANIFEST 与 PAGES 的边界在结构层就分开：actions[] 不含视觉键，pages[] 不含动作键。
    /// </summary>
    public static class ProjectSerializer
    {
        /// <summary>把工程多语言表转成 I18N 区段 JSON DOM（也是构建期唯一来源）。</summary>
        public static JsonValue I18nToJson(Dictionary<string, Dictionary<string, string>> table)
        {
            JsonValue root = JsonValue.OfObject();
            if (table != null)
                foreach (KeyValuePair<string, Dictionary<string, string>> lang in table)
                {
                    JsonValue t = JsonValue.OfObject();
                    if (lang.Value != null)
                        foreach (KeyValuePair<string, string> pair in lang.Value)
                            t.Set(pair.Key, JsonValue.OfString(pair.Value ?? string.Empty));
                    root.Set(lang.Key, t);
                }
            return root;
        }

        public static string Serialize(StudioProject p)
        {
            JsonValue root = JsonValue.OfObject();
            root.Set("schemaVersion", JsonValue.OfNumber(p.SchemaVersion));
            JsonValue proj = JsonValue.OfObject();
            proj.Set("appName", JsonValue.OfString(p.AppName));
            proj.Set("appVersion", JsonValue.OfString(p.AppVersion));
            proj.Set("publisher", JsonValue.OfString(p.Publisher));
            proj.Set("installDirHint", JsonValue.OfString(p.InstallDirHint));
            proj.Set("appendDirNameOnBrowse", JsonValue.OfBool(p.AppendDirNameOnBrowse));
            proj.Set("createShortcut", JsonValue.OfBool(p.CreateShortcut));
            proj.Set("createUninstaller", JsonValue.OfBool(p.CreateUninstaller));
            proj.Set("upgradePolicy", JsonValue.OfString(SetupCraft.Core.Install.InstallVersionStrategies.Normalize(p.UpgradePolicy)));
            proj.Set("enableComponentModify", JsonValue.OfBool(p.EnableComponentModify));
            proj.Set("supportUrl", JsonValue.OfString(p.SupportUrl ?? string.Empty));
            proj.Set("helpUrl", JsonValue.OfString(p.HelpUrl ?? string.Empty));
            proj.Set("updateUrl", JsonValue.OfString(p.UpdateUrl ?? string.Empty));
            proj.Set("showModifyInControlPanel", JsonValue.OfBool(p.ShowModifyInControlPanel));
            proj.Set("confirmOnUninstall", JsonValue.OfBool(p.ConfirmOnUninstall));
            proj.Set("enableUninstallWizard", JsonValue.OfBool(p.EnableUninstallWizard));
            proj.Set("elevationMode", JsonValue.OfString(p.ElevationMode ?? ElevationPolicy.RequireAdministrator));
            proj.Set("outputFileName", JsonValue.OfString(p.OutputFileName ?? string.Empty));
            proj.Set("applicationIcon", JsonValue.OfString(p.ApplicationIcon ?? string.Empty));
            proj.Set("versionCompany", JsonValue.OfString(p.VersionCompany ?? string.Empty));
            proj.Set("signCertPath", JsonValue.OfString(p.SignCertPath ?? string.Empty));
            proj.Set("signPassword", JsonValue.OfString(p.SignPassword ?? string.Empty));
            proj.Set("signTimestampUrl", JsonValue.OfString(p.SignTimestampUrl ?? string.Empty));
            proj.Set("signDualSign", JsonValue.OfBool(p.SignDualSign));
            proj.Set("signVerifyAfter", JsonValue.OfBool(p.SignVerifyAfter));
            root.Set("project", proj);

            JsonValue theme = JsonValue.OfObject();
            theme.Set("preset", JsonValue.OfString(p.ThemeName));
            root.Set("theme", theme);

            JsonValue vars = JsonValue.OfObject();
            foreach (KeyValuePair<string, string> kv in p.Variables) vars.Set(kv.Key, JsonValue.OfString(kv.Value));
            root.Set("variables", vars);

            root.Set("i18n", I18nToJson(p.I18n));

            JsonValue pages = JsonValue.OfArray();
            foreach (PageModel page in p.Pages) pages.Add(PageToJson(page));
            root.Set("pages", pages);

            JsonValue uninstallPages = JsonValue.OfArray();
            if (p.UninstallPages != null)
                foreach (PageModel page in p.UninstallPages) uninstallPages.Add(PageToJson(page));
            root.Set("uninstallPages", uninstallPages);

            JsonValue actions = JsonValue.OfArray();
            foreach (InstallAction a in p.Actions)
            {
                JsonValue j = JsonValue.OfObject();
                j.Set("id", JsonValue.OfString(a.Id));
                j.Set("kind", JsonValue.OfString(a.Kind));
                j.Set("when", JsonValue.OfString(a.When ?? string.Empty));
                j.Set("requiresElevation", JsonValue.OfBool(a.RequiresElevation));
                j.Set("feature", JsonValue.OfString(a.Feature));
                j.Set("phase", JsonValue.OfString(PhasePolicy.Normalize(a.Phase)));
                JsonValue pars = JsonValue.OfObject();
                foreach (KeyValuePair<string, string> kv in a.Params) pars.Set(kv.Key, JsonValue.OfString(kv.Value));
                j.Set("params", pars);
                actions.Add(j);
            }
            root.Set("actions", actions);

            JsonValue features = JsonValue.OfArray();
            foreach (FeatureModel f in p.Features)
            {
                JsonValue j = JsonValue.OfObject();
                j.Set("id", JsonValue.OfString(f.Id));
                j.Set("name", JsonValue.OfString(f.Name));
                j.Set("description", JsonValue.OfString(f.Description));
                j.Set("selectedByDefault", JsonValue.OfBool(f.SelectedByDefault));
                j.Set("required", JsonValue.OfBool(f.Required));
                j.Set("hidden", JsonValue.OfBool(f.Hidden));
                j.Set("showDuringInstall", JsonValue.OfBool(f.ShowDuringInstall));
                JsonValue ids = JsonValue.OfArray();
                foreach (string aid in f.ActionIds) ids.Add(JsonValue.OfString(aid));
                j.Set("actionIds", ids);
                features.Add(j);
            }
            root.Set("features", features);

            JsonValue hooks = JsonValue.OfArray();
            foreach (HookDef h in p.Hooks)
            {
                JsonValue j = JsonValue.OfObject();
                j.Set("id", JsonValue.OfString(h.Id));
                j.Set("point", JsonValue.OfString(h.Point));
                j.Set("command", JsonValue.OfString(h.Command));
                j.Set("when", JsonValue.OfString(h.When));
                j.Set("continueOnError", JsonValue.OfBool(h.ContinueOnError));
                j.Set("actionFilter", JsonValue.OfString(h.ActionFilter));
                j.Set("timeoutMs", JsonValue.OfNumber(h.TimeoutMs));
                hooks.Add(j);
            }
            root.Set("hooks", hooks);

            // 待打包文件/目录（构建时物化为 payload）
            JsonValue payload = JsonValue.OfArray();
            foreach (string src in p.PayloadSources) payload.Add(JsonValue.OfString(src ?? string.Empty));
            root.Set("payloadSources", payload);
            // Issue #33：载荷 glob 过滤规则
            JsonValue pInc = JsonValue.OfArray();
            if (p.PayloadInclude != null)
                foreach (string r in p.PayloadInclude) pInc.Add(JsonValue.OfString(r ?? string.Empty));
            root.Set("payloadInclude", pInc);
            JsonValue pExc = JsonValue.OfArray();
            if (p.PayloadExclude != null)
                foreach (string r in p.PayloadExclude) pExc.Add(JsonValue.OfString(r ?? string.Empty));
            root.Set("payloadExclude", pExc);
            // Issue #41/#38/#7/#8：卸载排除/系统要求/升级/保留数据
            JsonValue uExc = JsonValue.OfArray();
            if (p.UninstallExclude != null)
                foreach (string r in p.UninstallExclude) uExc.Add(JsonValue.OfString(r ?? string.Empty));
            root.Set("uninstallExclude", uExc);
            root.Set("minOsVersion", JsonValue.OfString(p.MinOsVersion ?? string.Empty));
            JsonValue archs = JsonValue.OfArray();
            if (p.Architectures != null)
                foreach (string r in p.Architectures) archs.Add(JsonValue.OfString(r ?? string.Empty));
            root.Set("architectures", archs);
            root.Set("upgradeUninstallCommand", JsonValue.OfString(p.UpgradeUninstallCommand ?? string.Empty));
            root.Set("uninstallKeepDataText", JsonValue.OfString(p.UninstallKeepDataText ?? string.Empty));
            JsonValue preqs = JsonValue.OfArray();
            if (p.Prerequisites != null)
                foreach (Prerequisite pr in p.Prerequisites)
                {
                    JsonValue pj = JsonValue.OfObject();
                    pj.Set("id", JsonValue.OfString(pr.Id ?? string.Empty));
                    pj.Set("name", JsonValue.OfString(pr.Name ?? string.Empty));
                    pj.Set("when", JsonValue.OfString(pr.When ?? string.Empty));
                    pj.Set("payloadPath", JsonValue.OfString(pr.PayloadPath ?? string.Empty));
                    pj.Set("installCommand", JsonValue.OfString(pr.InstallCommand ?? string.Empty));
                    pj.Set("successCodes", JsonValue.OfString(pr.SuccessCodes ?? "0,3010"));
                    pj.Set("requiresRestart", JsonValue.OfBool(pr.RequiresRestart));
                    preqs.Add(pj);
                }
            root.Set("prerequisites", preqs);

            // Issue #5/#32：完成后运行 + 分架构 payload
            root.Set("runAfterFinishPath", JsonValue.OfString(p.RunAfterFinishPath ?? string.Empty));
            root.Set("runAfterFinishArgs", JsonValue.OfString(p.RunAfterFinishArgs ?? string.Empty));
            root.Set("runAfterFinishWorkDir", JsonValue.OfString(p.RunAfterFinishWorkDir ?? string.Empty));
            JsonValue byArch = JsonValue.OfObject();
            if (p.PayloadByArch != null)
                foreach (KeyValuePair<string, string> kv in p.PayloadByArch) byArch.Set(kv.Key, JsonValue.OfString(kv.Value ?? string.Empty));
            root.Set("payloadByArch", byArch);

            // Lua 脚本（随工程往返，构建嵌入 SCRIPTS 区段）
            JsonValue scripts = JsonValue.OfArray();
            foreach (SetupCraft.Core.Install.ScriptEntry s in p.Scripts)
            {
                JsonValue sj = JsonValue.OfObject();
                sj.Set("name", JsonValue.OfString(s.Name ?? string.Empty));
                sj.Set("source", JsonValue.OfString(s.Source ?? string.Empty));
                sj.Set("timeoutMs", JsonValue.OfNumber(s.TimeoutMs));
                sj.Set("maxMemoryMb", JsonValue.OfNumber(s.MaxMemoryMb));
                scripts.Add(sj);
            }
            root.Set("scripts", scripts);

            JsonValue resources = JsonValue.OfArray();
            if (p.Resources != null)
                foreach (ResourceEntry r in p.Resources)
                {
                    if (r == null || string.IsNullOrWhiteSpace(r.Key)) continue;
                    JsonValue rj = JsonValue.OfObject();
                    rj.Set("key", JsonValue.OfString(r.Key));
                    rj.Set("name", JsonValue.OfString(r.Name ?? r.Key));
                    rj.Set("mime", JsonValue.OfString(r.Mime ?? string.Empty));
                    rj.Set("dataBase64", JsonValue.OfString(r.DataBase64 ?? string.Empty));
                    resources.Add(rj);
                }
            root.Set("resources", resources);
            return JsonWriter.ToJson(root);
        }

        public static StudioProject Deserialize(string json)
        {
            JsonValue root = JsonParser.Parse(json);
            StudioProject p = new StudioProject();
            p.SchemaVersion = (int)root.GetNumber("schemaVersion", 1);

            JsonValue proj = root.Get("project");
            if (proj != null)
            {
                p.AppName = proj.GetString("appName", p.AppName);
                p.AppVersion = proj.GetString("appVersion", p.AppVersion);
                p.Publisher = proj.GetString("publisher", p.Publisher);
                p.InstallDirHint = proj.GetString("installDirHint", p.InstallDirHint);
                p.AppendDirNameOnBrowse = proj.GetBool("appendDirNameOnBrowse", true); // 旧工程缺省 true：零回归
                p.CreateShortcut = proj.GetBool("createShortcut", true);
                p.CreateUninstaller = proj.GetBool("createUninstaller", true);
                p.UpgradePolicy = SetupCraft.Core.Install.InstallVersionStrategies.Normalize(
                    proj.GetString("upgradePolicy", SetupCraft.Core.Install.InstallVersionStrategies.Upgrade));
                p.EnableComponentModify = proj.GetBool("enableComponentModify", false);
                p.SupportUrl = proj.GetString("supportUrl", string.Empty);
                p.HelpUrl = proj.GetString("helpUrl", string.Empty);
                p.UpdateUrl = proj.GetString("updateUrl", string.Empty);
                p.ShowModifyInControlPanel = proj.GetBool("showModifyInControlPanel", false);
                p.ConfirmOnUninstall = proj.GetBool("confirmOnUninstall", true); // 安全默认：旧工程也获得卸载确认保护
                p.EnableUninstallWizard = proj.GetBool("enableUninstallWizard", true); // v2.1：旧工程默认也获得向导
                p.ElevationMode = ElevationPolicy.Normalize(proj.GetString("elevationMode", ElevationPolicy.RequireAdministrator));
                p.OutputFileName = proj.GetString("outputFileName", string.Empty);
                p.ApplicationIcon = proj.GetString("applicationIcon", string.Empty);
                p.VersionCompany = proj.GetString("versionCompany", string.Empty);
                p.SignCertPath = proj.GetString("signCertPath", string.Empty);
                p.SignPassword = proj.GetString("signPassword", string.Empty);
                p.SignTimestampUrl = proj.GetString("signTimestampUrl", string.Empty);
                p.SignDualSign = proj.GetBool("signDualSign", false);
                p.SignVerifyAfter = proj.GetBool("signVerifyAfter", true); // 旧工程默认开启验签自检（安全默认）
            }
            JsonValue theme = root.Get("theme");
            if (theme != null) p.ThemeName = theme.GetString("preset", p.ThemeName);

            JsonValue vars = root.Get("variables");
            if (vars != null && vars.Kind == JsonValue.JsonKind.Object)
                foreach (KeyValuePair<string, JsonValue> kv in vars.ObjectValue)
                    p.Variables[kv.Key] = kv.Value.Kind == JsonValue.JsonKind.String ? kv.Value.StringValue : string.Empty;

            JsonValue i18n = root.Get("i18n");
            if (i18n != null && i18n.Kind == JsonValue.JsonKind.Object)
                foreach (KeyValuePair<string, JsonValue> lang in i18n.ObjectValue)
                {
                    if (lang.Value == null || lang.Value.Kind != JsonValue.JsonKind.Object) continue;
                    Dictionary<string, string> table = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (KeyValuePair<string, JsonValue> pair in lang.Value.ObjectValue)
                        if (pair.Value != null && pair.Value.Kind == JsonValue.JsonKind.String)
                            table[pair.Key] = pair.Value.StringValue;
                    p.I18n[lang.Key] = table;
                }

            JsonValue pages = root.Get("pages");
            if (pages != null && pages.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue j in pages.ArrayValue) p.Pages.Add(JsonToPage(j));

            JsonValue uninstallPages = root.Get("uninstallPages");
            if (uninstallPages != null && uninstallPages.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue j in uninstallPages.ArrayValue) p.UninstallPages.Add(JsonToPage(j));

            JsonValue actions = root.Get("actions");
            if (actions != null && actions.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue j in actions.ArrayValue)
                {
                    InstallAction a = new InstallAction();
                    a.Id = j.GetString("id", string.Empty);
                    a.Kind = j.GetString("kind", ActionKinds.CopyFiles);
                    a.When = j.GetString("when", string.Empty);
                    a.RequiresElevation = j.GetBool("requiresElevation", false);
                    a.Feature = j.GetString("feature", string.Empty);
                    a.Phase = PhasePolicy.Normalize(j.GetString("phase", PhasePolicy.Install));
                    JsonValue pars = j.Get("params");
                    if (pars != null && pars.Kind == JsonValue.JsonKind.Object)
                        foreach (KeyValuePair<string, JsonValue> kv in pars.ObjectValue)
                            a.Params[kv.Key] = kv.Value.Kind == JsonValue.JsonKind.String ? kv.Value.StringValue : string.Empty;
                    p.Actions.Add(a);
                }

            JsonValue features = root.Get("features");
            if (features != null && features.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue j in features.ArrayValue)
                {
                    FeatureModel f = new FeatureModel();
                    f.Id = j.GetString("id", string.Empty);
                    f.Name = j.GetString("name", string.Empty);
                    f.Description = j.GetString("description", string.Empty);
                    f.SelectedByDefault = j.GetBool("selectedByDefault", false);
                    f.Required = j.GetBool("required", false);
                    f.Hidden = j.GetBool("hidden", false);
                    // 旧工程无此键时回退 true（默认显示），否则会静默隐藏所有既有组件。
                    f.ShowDuringInstall = j.GetBool("showDuringInstall", true);
                    JsonValue ids = j.Get("actionIds");
                    if (ids != null && ids.Kind == JsonValue.JsonKind.Array)
                        foreach (JsonValue idv in ids.ArrayValue)
                            if (idv.Kind == JsonValue.JsonKind.String) f.ActionIds.Add(idv.StringValue);
                    p.Features.Add(f);
                }

            JsonValue hooks = root.Get("hooks");
            if (hooks != null && hooks.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue j in hooks.ArrayValue)
                {
                    HookDef h = new HookDef();
                    h.Id = j.GetString("id", string.Empty);
                    h.Point = j.GetString("point", string.Empty);
                    h.Command = j.GetString("command", string.Empty);
                    h.When = j.GetString("when", string.Empty);
                    h.ContinueOnError = j.GetBool("continueOnError", false);
                    h.ActionFilter = j.GetString("actionFilter", string.Empty);
                    h.TimeoutMs = (int)j.GetNumber("timeoutMs", 0);
                    p.Hooks.Add(h);
                }

            JsonValue payload = root.Get("payloadSources");
            if (payload != null && payload.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue sv in payload.ArrayValue)
                    if (sv.Kind == JsonValue.JsonKind.String && !string.IsNullOrEmpty(sv.StringValue))
                        p.PayloadSources.Add(sv.StringValue);
            // Issue #33：载荷 glob 过滤规则（兼容旧工程缺字段=空规则）
            JsonValue pInc = root.Get("payloadInclude");
            if (pInc != null && pInc.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue sv in pInc.ArrayValue)
                    if (sv.Kind == JsonValue.JsonKind.String && !string.IsNullOrEmpty(sv.StringValue))
                        p.PayloadInclude.Add(sv.StringValue);
            JsonValue pExc = root.Get("payloadExclude");
            if (pExc != null && pExc.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue sv in pExc.ArrayValue)
                    if (sv.Kind == JsonValue.JsonKind.String && !string.IsNullOrEmpty(sv.StringValue))
                        p.PayloadExclude.Add(sv.StringValue);
            // Issue #41/#38/#7/#8：卸载排除/系统要求/升级/保留数据
            JsonValue uExc = root.Get("uninstallExclude");
            if (uExc != null && uExc.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue sv in uExc.ArrayValue)
                    if (sv.Kind == JsonValue.JsonKind.String && !string.IsNullOrEmpty(sv.StringValue))
                        p.UninstallExclude.Add(sv.StringValue);
            p.MinOsVersion = root.GetString("minOsVersion", string.Empty);
            JsonValue archs = root.Get("architectures");
            if (archs != null && archs.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue sv in archs.ArrayValue)
                    if (sv.Kind == JsonValue.JsonKind.String && !string.IsNullOrEmpty(sv.StringValue))
                        p.Architectures.Add(sv.StringValue);
            p.UpgradeUninstallCommand = root.GetString("upgradeUninstallCommand", string.Empty);
            p.UninstallKeepDataText = root.GetString("uninstallKeepDataText", string.Empty);
            JsonValue preqs = root.Get("prerequisites");
            if (preqs != null && preqs.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue pj in preqs.ArrayValue)
                    p.Prerequisites.Add(new Prerequisite
                    {
                        Id = pj.GetString("id", string.Empty),
                        Name = pj.GetString("name", string.Empty),
                        When = pj.GetString("when", string.Empty),
                        PayloadPath = pj.GetString("payloadPath", string.Empty),
                        InstallCommand = pj.GetString("installCommand", string.Empty),
                        SuccessCodes = pj.GetString("successCodes", "0,3010"),
                        RequiresRestart = pj.GetBool("requiresRestart", false)
                    });

            // Issue #5/#32：完成后运行 + 分架构 payload
            p.RunAfterFinishPath = root.GetString("runAfterFinishPath", string.Empty);
            p.RunAfterFinishArgs = root.GetString("runAfterFinishArgs", string.Empty);
            p.RunAfterFinishWorkDir = root.GetString("runAfterFinishWorkDir", string.Empty);
            JsonValue byArch = root.Get("payloadByArch");
            if (byArch != null && byArch.Kind == JsonValue.JsonKind.Object)
                foreach (KeyValuePair<string, JsonValue> kv in byArch.ObjectValue)
                    p.PayloadByArch[kv.Key] = kv.Value.Kind == JsonValue.JsonKind.String ? kv.Value.StringValue : string.Empty;

            JsonValue scripts = root.Get("scripts");
            if (scripts != null && scripts.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue sj in scripts.ArrayValue)
                    p.Scripts.Add(new SetupCraft.Core.Install.ScriptEntry
                    {
                        Name = sj.GetString("name", string.Empty),
                        Source = sj.GetString("source", string.Empty),
                        TimeoutMs = (int)sj.GetNumber("timeoutMs", 0),
                        MaxMemoryMb = (int)sj.GetNumber("maxMemoryMb", 0)
                    });

            JsonValue resources = root.Get("resources");
            if (resources != null && resources.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue rj in resources.ArrayValue)
                {
                    string key = rj.GetString("key", string.Empty);
                    if (string.IsNullOrWhiteSpace(key)) continue;
                    p.Resources.Add(new ResourceEntry
                    {
                        Key = key,
                        Name = rj.GetString("name", key),
                        Mime = rj.GetString("mime", string.Empty),
                        DataBase64 = rj.GetString("dataBase64", string.Empty)
                    });
                }
            // Issue #46：按 schemaVersion 分级迁移；未来版本明确拒绝（抛异常），不静默按默认值打开。
            string[] ignored;
            ProjectMigrator.Migrate(p, out ignored);
            return p;
        }

        private static JsonValue PageToJson(PageModel page)
        {
            JsonValue j = JsonValue.OfObject();
            j.Set("id", JsonValue.OfString(page.Id));
            j.Set("title", JsonValue.OfString(page.Title));
            j.Set("designWidth", JsonValue.OfNumber(page.DesignWidth));
            j.Set("designHeight", JsonValue.OfNumber(page.DesignHeight));
            JsonValue els = JsonValue.OfArray();
            foreach (PageElement e in page.Elements)
            {
                JsonValue x = JsonValue.OfObject();
                x.Set("id", JsonValue.OfString(e.Id));
                x.Set("type", JsonValue.OfString(e.Type));
                x.Set("x", JsonValue.OfNumber(e.X));
                x.Set("y", JsonValue.OfNumber(e.Y));
                x.Set("width", JsonValue.OfNumber(e.Width));
                x.Set("height", JsonValue.OfNumber(e.Height));
                x.Set("text", JsonValue.OfString(e.Text));
                x.Set("binding", JsonValue.OfString(e.Binding));
                x.Set("writeVar", JsonValue.OfString(e.WriteVar));
                x.Set("variant", JsonValue.OfString(e.Variant));
                x.Set("toolTip", JsonValue.OfString(e.ToolTip));
                x.Set("enabled", JsonValue.OfBool(e.IsEnabled));
                x.Set("visible", JsonValue.OfBool(e.IsVisible));
                x.Set("cornerRadius", JsonValue.OfString(e.CornerRadius ?? string.Empty));
                x.Set("fontSize", JsonValue.OfString(e.FontSize ?? string.Empty));
                x.Set("fontWeight", JsonValue.OfString(e.FontWeight ?? string.Empty));
                x.Set("background", JsonValue.OfString(e.Background ?? string.Empty));
                x.Set("foreground", JsonValue.OfString(e.Foreground ?? string.Empty));
                x.Set("borderBrush", JsonValue.OfString(e.BorderBrush ?? string.Empty));
                x.Set("borderThickness", JsonValue.OfString(e.BorderThickness ?? string.Empty));
                x.Set("padding", JsonValue.OfString(e.Padding ?? string.Empty));
                if (e.Props != null && e.Props.Count > 0)
                {
                    JsonValue props = JsonValue.OfObject();
                    foreach (KeyValuePair<string, string> kv in e.Props)
                        props.Set(kv.Key, JsonValue.OfString(kv.Value ?? string.Empty));
                    x.Set("props", props);
                }
                // U1/U6：组件事件绑定（生命周期动作）随工程往返。
                JsonValue events = EventsToJson(e.Events);
                if (events != null) x.Set("events", events);
                els.Add(x);
            }
            j.Set("elements", els);
            // U9：页面级事件（pageEntered/pageLeft）随工程往返，复用 Core 单一真源。
            JsonValue pageEvents = EventsToJson(page.Events);
            if (pageEvents != null) j.Set("events", pageEvents);
            JsonValue hooks = JsonValue.OfArray();
            foreach (PageHook h in page.Hooks ?? new List<PageHook>())
            {
                JsonValue x = JsonValue.OfObject();
                x.Set("id", JsonValue.OfString(h.Id ?? string.Empty));
                x.Set("point", JsonValue.OfString(h.Point ?? string.Empty));
                x.Set("command", JsonValue.OfString(h.Command ?? string.Empty));
                x.Set("kind", JsonValue.OfString(h.Kind ?? "cmd"));
                x.Set("scriptRef", JsonValue.OfString(h.ScriptRef ?? string.Empty));
                x.Set("when", JsonValue.OfString(h.When ?? string.Empty));
                x.Set("continueOnError", JsonValue.OfBool(h.ContinueOnError));
                hooks.Add(x);
            }
            j.Set("hooks", hooks);
            return j;
        }

        // U6：组件事件绑定 JSON 往返复用 Core 单一真源（PageModelSerializer）。
        private static JsonValue EventsToJson(List<SetupCraft.Core.Events.EventBinding> bindings)
        {
            return SetupCraft.Core.Serialization.PageModelSerializer.EventsToJson(bindings);
        }

        private static void EventsFromJson(JsonValue j, List<SetupCraft.Core.Events.EventBinding> target)
        {
            SetupCraft.Core.Serialization.PageModelSerializer.EventsFromJson(j, target);
        }

        private static PageModel JsonToPage(JsonValue j)
        {
            PageModel page = new PageModel();
            page.Id = j.GetString("id", string.Empty);
            page.Title = j.GetString("title", string.Empty);
            page.DesignWidth = j.GetNumber("designWidth", 640);
            page.DesignHeight = j.GetNumber("designHeight", 440);
            JsonValue els = j.Get("elements");
            if (els != null && els.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue x in els.ArrayValue)
                {
                    string type = x.GetString("type", string.Empty);
                    if (!ElementTypes.IsAllowed(type)) continue;
                    PageElement e = new PageElement();
                    e.Id = x.GetString("id", string.Empty);
                    e.Type = type;
                    e.X = x.GetNumber("x", 0);
                    e.Y = x.GetNumber("y", 0);
                    e.Width = x.GetNumber("width", 120);
                    e.Height = x.GetNumber("height", 32);
                    e.Text = x.GetString("text", string.Empty);
                    e.Binding = x.GetString("binding", string.Empty);
                    e.WriteVar = x.GetString("writeVar", string.Empty);
                    e.Variant = x.GetString("variant", string.Empty);
                    e.ToolTip = x.GetString("toolTip", string.Empty);
                    e.IsEnabled = x.GetBool("enabled", true);
                    e.IsVisible = x.GetBool("visible", true);
                    e.CornerRadius = x.GetString("cornerRadius", string.Empty);
                    e.FontSize = x.GetString("fontSize", string.Empty);
                    e.FontWeight = x.GetString("fontWeight", string.Empty);
                    e.Background = x.GetString("background", string.Empty);
                    e.Foreground = x.GetString("foreground", string.Empty);
                    e.BorderBrush = x.GetString("borderBrush", string.Empty);
                    e.BorderThickness = x.GetString("borderThickness", string.Empty);
                    e.Padding = x.GetString("padding", string.Empty);
                    JsonValue props = x.Get("props");
                    if (props != null && props.Kind == JsonValue.JsonKind.Object)
                        foreach (KeyValuePair<string, JsonValue> kv in props.ObjectValue)
                            if (kv.Value != null && kv.Value.Kind == JsonValue.JsonKind.String)
                                e.SetProp(kv.Key, kv.Value.StringValue);
                    EventsFromJson(x.Get("events"), e.Events);
                    page.Elements.Add(e);
                }
            EventsFromJson(j.Get("events"), page.Events);
            JsonValue hooks = j.Get("hooks");
            if (hooks != null && hooks.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue x in hooks.ArrayValue)
                {
                    PageHook h = new PageHook();
                    h.Id = x.GetString("id", string.Empty);
                    h.Point = x.GetString("point", string.Empty);
                    h.Command = x.GetString("command", string.Empty);
                    h.Kind = x.GetString("kind", "cmd");
                    h.ScriptRef = x.GetString("scriptRef", string.Empty);
                    h.When = x.GetString("when", string.Empty);
                    h.ContinueOnError = x.GetBool("continueOnError", false);
                    page.Hooks.Add(h);
                }
            return page;
        }
    }
}
