using System;
using System.Globalization;
using System.Text;

namespace SetupCraft.Core.Serialization
{
    /// <summary>JsonValue -> 确定性 JSON 文本：键已排序（SortedDictionary），数字用 invariant culture。</summary>
    public static class JsonWriter
    {
        public static string ToJson(JsonValue v)
        {
            StringBuilder sb = new StringBuilder();
            Write(v, sb);
            return sb.ToString();
        }

        private static void Write(JsonValue v, StringBuilder sb)
        {
            switch (v.Kind)
            {
                case JsonValue.JsonKind.Null:
                    sb.Append("null");
                    break;
                case JsonValue.JsonKind.Bool:
                    sb.Append(v.BoolValue ? "true" : "false");
                    break;
                case JsonValue.JsonKind.Number:
                    // 整数不带 ".0"，保证 "[R66]" 类的确定性输出
                    double d = v.NumberValue;
                    sb.Append(d.ToString("0.############", CultureInfo.InvariantCulture));
                    break;
                case JsonValue.JsonKind.String:
                    WriteString(v.StringValue, sb);
                    break;
                case JsonValue.JsonKind.Array:
                    sb.Append('[');
                    for (int i = 0; i < v.ArrayValue.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        Write(v.ArrayValue[i], sb);
                    }
                    sb.Append(']');
                    break;
                case JsonValue.JsonKind.Object:
                    sb.Append('{');
                    bool first = true;
                    foreach (System.Collections.Generic.KeyValuePair<string, JsonValue> kv in v.ObjectValue)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        WriteString(kv.Key, sb);
                        sb.Append(':');
                        Write(kv.Value, sb);
                    }
                    sb.Append('}');
                    break;
            }
        }

        private static void WriteString(string s, StringBuilder sb)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
