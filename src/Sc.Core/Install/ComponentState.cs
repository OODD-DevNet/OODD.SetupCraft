using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SetupCraft.Core.Serialization;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// v2.0 组件级增量：已安装组件状态（独立持久化文件 setupcraft-components.json，不塞进卸载清单）。
    /// 记录"哪些组件已装 + 每个组件装了哪些文件（相对路径/SHA256/大小）"，供差异规划判断新增/删除/损坏修复。
    /// 纯数据 + 确定性 JSON 序列化（net40、零 UI 依赖），风格对齐 UninstallManifest。
    /// </summary>
    public sealed class ComponentState
    {
        public const string FileName = "setupcraft-components.json";
        public const int CurrentSchema = 1;

        public int SchemaVersion { get; set; }
        public string AppName { get; set; }
        public string AppVersion { get; set; }
        public string InstallDir { get; set; }
        /// <summary>已安装组件 Id 集合（含必选组件）。</summary>
        public List<string> InstalledFeatures { get; set; }
        /// <summary>key = Feature Id（空串=无组件/始终安装）；value = 该组件的文件清单。</summary>
        public Dictionary<string, List<ComponentFile>> FilesByFeature { get; set; }

        public ComponentState()
        {
            SchemaVersion = CurrentSchema;
            AppName = string.Empty;
            AppVersion = string.Empty;
            InstallDir = string.Empty;
            InstalledFeatures = new List<string>();
            FilesByFeature = new Dictionary<string, List<ComponentFile>>(StringComparer.OrdinalIgnoreCase);
        }

        public bool HasFeature(string id)
        {
            return InstalledFeatures.Contains(id);
        }

        public List<ComponentFile> FilesOf(string featureId)
        {
            List<ComponentFile> list;
            return FilesByFeature.TryGetValue(featureId ?? string.Empty, out list) ? list : null;
        }

        public void SetFiles(string featureId, List<ComponentFile> files)
        {
            FilesByFeature[featureId ?? string.Empty] = files ?? new List<ComponentFile>();
        }

        // ---------- 确定性序列化 ----------
        public string ToJson()
        {
            JsonValue root = JsonValue.OfObject();
            root.Set("schemaVersion", JsonValue.OfNumber(SchemaVersion));
            root.Set("appName", JsonValue.OfString(AppName));
            root.Set("appVersion", JsonValue.OfString(AppVersion));
            root.Set("installDir", JsonValue.OfString(InstallDir));

            JsonValue feats = JsonValue.OfArray();
            List<string> fl = new List<string>(InstalledFeatures);
            fl.Sort(StringComparer.Ordinal);
            foreach (string f in fl) feats.Add(JsonValue.OfString(f));
            root.Set("installedFeatures", feats);

            JsonValue byFeat = JsonValue.OfObject();
            List<string> keys = new List<string>(FilesByFeature.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string k in keys)
            {
                JsonValue arr = JsonValue.OfArray();
                foreach (ComponentFile cf in FilesByFeature[k])
                {
                    JsonValue j = JsonValue.OfObject();
                    j.Set("path", JsonValue.OfString(cf.Path));
                    j.Set("sha256", JsonValue.OfString(cf.Sha256));
                    j.Set("size", JsonValue.OfNumber(cf.Size));
                    arr.Add(j);
                }
                byFeat.Set(k, arr);
            }
            root.Set("filesByFeature", byFeat);
            return JsonWriter.ToJson(root);
        }

        /// <summary>从安装目录读取状态文件；不存在/损坏均返回空状态（触发全量重装）。</summary>
        public static ComponentState LoadFrom(string installDir)
        {
            if (string.IsNullOrEmpty(installDir)) return new ComponentState();
            string path = Path.Combine(installDir, FileName);
            if (!File.Exists(path)) return new ComponentState();
            try { return FromJson(File.ReadAllText(path, Encoding.UTF8)); }
            catch { return new ComponentState(); }
        }

        /// <summary>把状态写到安装目录（UTF-8 无 BOM，确定性）。</summary>
        public void SaveTo(string installDir)
        {
            if (string.IsNullOrEmpty(installDir)) return;
            if (!Directory.Exists(installDir)) Directory.CreateDirectory(installDir);
            File.WriteAllText(Path.Combine(installDir, FileName), ToJson(), new UTF8Encoding(false));
        }

        public static ComponentState FromJson(string json)
        {
            ComponentState s = new ComponentState();
            if (string.IsNullOrEmpty(json)) return s;
            JsonValue root;
            try { root = JsonParser.Parse(json); }
            catch { return s; } // 状态文件损坏 → 按未安装处理（触发全量重装），不让坏文件阻断安装
            if (root == null || root.Kind != JsonValue.JsonKind.Object) return s;
            s.SchemaVersion = (int)root.GetNumber("schemaVersion", CurrentSchema);
            s.AppName = root.GetString("appName", string.Empty);
            s.AppVersion = root.GetString("appVersion", string.Empty);
            s.InstallDir = root.GetString("installDir", string.Empty);

            JsonValue feats = root.Get("installedFeatures");
            if (feats != null && feats.Kind == JsonValue.JsonKind.Array)
                foreach (JsonValue j in feats.ArrayValue)
                    if (j.Kind == JsonValue.JsonKind.String && !string.IsNullOrEmpty(j.StringValue) && !s.InstalledFeatures.Contains(j.StringValue))
                        s.InstalledFeatures.Add(j.StringValue);

            JsonValue byFeat = root.Get("filesByFeature");
            if (byFeat != null && byFeat.Kind == JsonValue.JsonKind.Object)
                foreach (KeyValuePair<string, JsonValue> kv in byFeat.ObjectValue)
                {
                    List<ComponentFile> list = new List<ComponentFile>();
                    if (kv.Value.Kind == JsonValue.JsonKind.Array)
                        foreach (JsonValue j in kv.Value.ArrayValue)
                            list.Add(new ComponentFile
                            {
                                Path = j.GetString("path", string.Empty),
                                Sha256 = j.GetString("sha256", string.Empty),
                                Size = (long)j.GetNumber("size", 0)
                            });
                    s.FilesByFeature[kv.Key] = list;
                }
            return s;
        }
    }

    /// <summary>一个已安装文件的记录：相对安装目录路径 + SHA256 + 字节数。</summary>
    public sealed class ComponentFile
    {
        public string Path { get; set; }
        public string Sha256 { get; set; }
        public long Size { get; set; }

        public ComponentFile() { Path = string.Empty; Sha256 = string.Empty; }
    }
}
