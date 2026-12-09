using System;
using System.Collections.Generic;
using SetupCraft.Core.Serialization;

namespace SetupCraft.Core.Plan
{
    /// <summary>
    /// MANIFEST 区段的完整序列化（Core 层，net40，零 UI 依赖）。
    /// 出包时把项目元数据 + 可执行动作清单一起写进 MANIFEST.json；
    /// Launcher 读回后重建 ManifestInput → PlanCompiler → InstallPlan，真正执行安装。
    /// 这是"显示≠安装"桥接点的运行时另一半：Studio 写，Launcher 读，同一格式同一套 Core 类型。
    /// 确定性：变量/参数键排序，无时间戳。
    /// </summary>
    public sealed class ManifestDocument
    {
        public string AppName { get; set; }
        public string AppVersion { get; set; }
        public string Publisher { get; set; }
        /// <summary>仅元数据留档：Launcher 运行时不读（许可文案由页面变量 LicenseText 消费）。</summary>
        public string LicenseText { get; set; }
        public string InstallDirHint { get; set; }
        /// <summary>目录浏览是否自动追加 InstallDirHint 子目录名（默认 true，旧包零回归）。</summary>
        public bool AppendDirNameOnBrowse { get; set; }
        /// <summary>仅元数据留档：真正的快捷方式/卸载项在构建期已落成显式 action，运行时不读此副本。</summary>
        public bool CreateShortcut { get; set; }
        /// <summary>仅元数据留档：同 CreateShortcut，运行时不读。</summary>
        public bool CreateUninstaller { get; set; }
        public ManifestInput Manifest { get; set; }

        public ManifestDocument()
        {
            AppName = string.Empty;
            AppVersion = string.Empty;
            Publisher = string.Empty;
            LicenseText = string.Empty;
            InstallDirHint = string.Empty;
            AppendDirNameOnBrowse = true;
            Manifest = new ManifestInput();
        }
    }

    public static class ManifestSerializer
    {
        public static string Serialize(ManifestDocument doc)
        {
            if (doc == null) throw new ArgumentNullException("doc");
            JsonValue root = JsonValue.OfObject();

            JsonValue proj = JsonValue.OfObject();
            proj.Set("appName", JsonValue.OfString(doc.AppName));
            proj.Set("appVersion", JsonValue.OfString(doc.AppVersion));
            proj.Set("publisher", JsonValue.OfString(doc.Publisher));
            proj.Set("licenseText", JsonValue.OfString(doc.LicenseText));
            proj.Set("installDirHint", JsonValue.OfString(doc.InstallDirHint));
            proj.Set("appendDirNameOnBrowse", JsonValue.OfBool(doc.AppendDirNameOnBrowse));
            proj.Set("createShortcut", JsonValue.OfBool(doc.CreateShortcut));
            proj.Set("createUninstaller", JsonValue.OfBool(doc.CreateUninstaller));
            root.Set("project", proj);

            ManifestInput m = doc.Manifest ?? new ManifestInput();
            JsonValue mv = JsonValue.OfObject();
            List<string> vkeys = new List<string>(m.Variables.Keys);
            vkeys.Sort(StringComparer.Ordinal);
            foreach (string k in vkeys) mv.Set(k, JsonValue.OfString(m.Variables[k]));

            JsonValue acts = JsonValue.OfArray();
            foreach (ActionInput a in m.Actions)
            {
                JsonValue j = JsonValue.OfObject();
                j.Set("id", JsonValue.OfString(a.Id));
                j.Set("kind", JsonValue.OfString(a.Kind));
                j.Set("when", JsonValue.OfString(a.When));
                j.Set("requiresElevation", JsonValue.OfBool(a.RequiresElevation));
                j.Set("feature", JsonValue.OfString(a.Feature));
                j.Set("phase", JsonValue.OfString(a.Phase ?? "install"));
                JsonValue pars = JsonValue.OfObject();
                List<string> pkeys = new List<string>(a.Params.Keys);
                pkeys.Sort(StringComparer.Ordinal);
                foreach (string k in pkeys) pars.Set(k, JsonValue.OfString(a.Params[k]));
                j.Set("params", pars);
                acts.Add(j);
            }

            JsonValue comps = JsonValue.OfArray();
            foreach (string c in m.SelectedComponents) comps.Add(JsonValue.OfString(c));

            JsonValue hooks = JsonValue.OfArray();
            foreach (HookDef h in m.Hooks)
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

            JsonValue manifest = JsonValue.OfObject();
            manifest.Set("variables", mv);
            manifest.Set("actions", acts);
            manifest.Set("selectedComponents", comps);
            manifest.Set("applyFeatureFilter", JsonValue.OfBool(m.ApplyFeatureFilter));
            manifest.Set("hooks", hooks);
            root.Set("manifest", manifest);

            return JsonWriter.ToJson(root);
        }

        /// <summary>向后兼容：旧 MANIFEST 只有 project 元数据，manifest 缺失时给空清单。</summary>
        public static ManifestDocument Deserialize(string json)
        {
            ManifestDocument doc = new ManifestDocument();
            if (string.IsNullOrEmpty(json)) return doc;
            JsonValue root = JsonParser.Parse(json);
            if (root == null || root.Kind != JsonValue.JsonKind.Object) return doc;

            JsonValue proj = root.Get("project");
            if (proj != null && proj.Kind == JsonValue.JsonKind.Object)
            {
                doc.AppName = proj.GetString("appName", string.Empty);
                doc.AppVersion = proj.GetString("appVersion", string.Empty);
                doc.Publisher = proj.GetString("publisher", string.Empty);
                doc.LicenseText = proj.GetString("licenseText", string.Empty);
                doc.InstallDirHint = proj.GetString("installDirHint", string.Empty);
                doc.AppendDirNameOnBrowse = proj.GetBool("appendDirNameOnBrowse", true); // 旧包缺省 true：零回归
                doc.CreateShortcut = proj.GetBool("createShortcut", false);
                doc.CreateUninstaller = proj.GetBool("createUninstaller", false);
            }

            JsonValue manifest = root.Get("manifest");
            if (manifest != null && manifest.Kind == JsonValue.JsonKind.Object)
            {
                ManifestInput m = new ManifestInput();
                JsonValue mv = manifest.Get("variables");
                if (mv != null && mv.Kind == JsonValue.JsonKind.Object)
                    foreach (KeyValuePair<string, JsonValue> kv in mv.ObjectValue)
                        m.Variables[kv.Key] = kv.Value.Kind == JsonValue.JsonKind.String ? kv.Value.StringValue : string.Empty;

                JsonValue acts = manifest.Get("actions");
                if (acts != null && acts.Kind == JsonValue.JsonKind.Array)
                    foreach (JsonValue j in acts.ArrayValue)
                    {
                        ActionInput a = new ActionInput();
                        a.Id = j.GetString("id", string.Empty);
                        a.Kind = j.GetString("kind", string.Empty);
                        a.When = j.GetString("when", string.Empty);
                        a.RequiresElevation = j.GetBool("requiresElevation", false);
                        a.Feature = j.GetString("feature", string.Empty);
                        a.Phase = j.GetString("phase", "install");
                        JsonValue pars = j.Get("params");
                        if (pars != null && pars.Kind == JsonValue.JsonKind.Object)
                            foreach (KeyValuePair<string, JsonValue> kv in pars.ObjectValue)
                                a.Params[kv.Key] = kv.Value.Kind == JsonValue.JsonKind.String ? kv.Value.StringValue : string.Empty;
                        m.Actions.Add(a);
                    }

                JsonValue comps = manifest.Get("selectedComponents");
                if (comps != null && comps.Kind == JsonValue.JsonKind.Array)
                    foreach (JsonValue c in comps.ArrayValue)
                        if (c.Kind == JsonValue.JsonKind.String) m.SelectedComponents.Add(c.StringValue);

                m.ApplyFeatureFilter = manifest.GetBool("applyFeatureFilter", false);

                JsonValue hooks = manifest.Get("hooks");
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
                        m.Hooks.Add(h);
                    }

                doc.Manifest = m;
            }
            return doc;
        }
    }
}
