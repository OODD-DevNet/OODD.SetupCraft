using System;
using System.Collections.Generic;
using SetupCraft.Core.Plan;
using SetupCraft.Core.Serialization;

namespace SetupCraft.Core.Install
{
    /// <summary>
    /// 能力队列消费：把按钮点击写入 IScPageContext 的 pending 能力（__capability:&lt;kind&gt; = JSON 参数）
    /// 转成可并入 ManifestInput 的 ActionInput。零 UI 依赖、纯函数，供 SetupRuntime 安装期调用。
    ///
    /// 安全纪律：只接受 CapabilityCatalog 白名单内的 kind（17 项），未知 kind 丢弃并记录；
    /// 参数 JSON 只取字符串键值，不解析表达式、不执行代码（Lua 已搁置）。
    /// </summary>
    public sealed class CapabilityQueueResult
    {
        public List<ActionInput> Actions = new List<ActionInput>();
        public List<string> Warnings = new List<string>();
    }

    public static class CapabilityQueue
    {
        /// <summary>从"变量名→值"快照中抽取 pending 能力动作（键形如 __capability:run）。</summary>
        public static CapabilityQueueResult Consume(IDictionary<string, string> variables)
        {
            CapabilityQueueResult result = new CapabilityQueueResult();
            if (variables == null) return result;
            // 按名排序保证确定性（PlanHash 稳定）
            List<string> keys = new List<string>(variables.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            int seq = 0;
            foreach (string key in keys)
            {
                if (key == null || !key.StartsWith(CapabilityCatalog.PendingVarPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                string kind = key.Substring(CapabilityCatalog.PendingVarPrefix.Length).Trim();
                if (CapabilityCatalog.Find(kind) == null)
                {
                    result.Warnings.Add("忽略未知能力：" + kind);
                    continue;
                }
                ActionInput action = new ActionInput();
                action.Id = "cap-" + (++seq).ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + kind;
                action.Kind = kind;
                CapabilityInfo info = CapabilityCatalog.Find(kind);
                action.RequiresElevation = string.Equals(info.Risk, "high", StringComparison.OrdinalIgnoreCase);
                MergeParams(action.Params, variables[key]);
                result.Actions.Add(action);
            }
            return result;
        }

        private static void MergeParams(Dictionary<string, string> target, string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return;
            try
            {
                JsonValue v = JsonParser.Parse(json);
                if (v.Kind != JsonValue.JsonKind.Object) return;
                foreach (KeyValuePair<string, JsonValue> kv in v.ObjectValue)
                {
                    if (kv.Value == null || kv.Value.Kind == JsonValue.JsonKind.Object ||
                        kv.Value.Kind == JsonValue.JsonKind.Array) continue;
                    target[kv.Key] = kv.Value.Kind == JsonValue.JsonKind.String
                        ? kv.Value.StringValue
                        : JsonWriter.ToJson(kv.Value);
                }
            }
            catch (Exception)
            {
                // 参数不是合法 JSON 时按原样作为第一个参数（兼容纯文本写法），不抛异常中断安装。
                target["value"] = json;
            }
        }
    }
}
