using System;
using System.Text;

namespace SetupCraft.Studio.Project
{
    /// <summary>
    /// 动作参数速查表导出（Issue #23）：CLI/MCP 无 GUI 时的权威参数参考。
    /// 输出所有动作类型的参数名/默认/说明，来自 ActionParamSchema 同一份真源（不重复维护）。
    /// net40 / C#5。
    /// </summary>
    public static class ActionParamsExporter
    {
        public static string Build()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("# SetupCraft 动作参数速查表").Append('\n');
            sb.Append("（由 ActionParamSchema 生成；每个参数如下表，字段名即 setupcraft.json 的 params 键）\n\n");
            foreach (string kind in ActionKinds.All())
            {
                sb.Append("## ").Append(kind).Append('\n');
                ActionParamField[] fields = ActionParamSchema.FieldsFor(kind);
                if (fields.Length == 0)
                    sb.Append("（无参数）\n");
                foreach (ActionParamField f in fields)
                {
                    sb.Append("- `").Append(f.Key).Append("`");
                    sb.Append(" — ").Append(f.Label);
                    sb.Append("；默认=").Append(string.IsNullOrEmpty(f.DefaultValue) ? "空" : f.DefaultValue);
                    if (f.Choices != null && f.Choices.Length > 0)
                        sb.Append("；取值=").Append(string.Join("/", f.Choices));
                    if (!string.IsNullOrEmpty(f.Hint)) sb.Append("；").Append(f.Hint);
                    sb.Append('\n');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
