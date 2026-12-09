using System;
using System.Collections.Generic;

namespace SetupCraft.Core.Serialization
{
    /// <summary>
    /// 极简 JSON DOM —— 零第三方依赖（net40 无 System.Text.Json）。
    /// 用有序字典保存对象成员，保证序列化时键排序 => 确定性输出（W11 ③）。
    /// 只实现 SetupCraft 页面/清单所需子集：object / array / string / number / bool / null。
    /// </summary>
    public sealed class JsonValue
    {
        public enum JsonKind { Null, Bool, Number, String, Array, Object }

        public JsonKind Kind { get; private set; }
        public bool BoolValue { get; private set; }
        public double NumberValue { get; private set; }
        public string StringValue { get; private set; }
        public List<JsonValue> ArrayValue { get; private set; }
        public SortedDictionary<string, JsonValue> ObjectValue { get; private set; }

        private JsonValue(JsonKind kind)
        {
            Kind = kind;
            if (kind == JsonKind.Array) ArrayValue = new List<JsonValue>();
            if (kind == JsonKind.Object)
                ObjectValue = new SortedDictionary<string, JsonValue>(StringComparer.Ordinal);
        }

        public static JsonValue Null() { return new JsonValue(JsonKind.Null); }
        public static JsonValue OfBool(bool v) { var j = new JsonValue(JsonKind.Bool); j.BoolValue = v; return j; }
        public static JsonValue OfNumber(double v) { var j = new JsonValue(JsonKind.Number); j.NumberValue = v; return j; }
        public static JsonValue OfString(string v) { var j = new JsonValue(JsonKind.String); j.StringValue = v ?? string.Empty; return j; }
        public static JsonValue OfArray() { return new JsonValue(JsonKind.Array); }
        public static JsonValue OfObject() { return new JsonValue(JsonKind.Object); }

        public JsonValue Get(string key)
        {
            JsonValue v;
            if (Kind == JsonKind.Object && ObjectValue.TryGetValue(key, out v)) return v;
            return null;
        }

        public string GetString(string key, string def)
        {
            JsonValue v = Get(key);
            return v != null && v.Kind == JsonKind.String ? v.StringValue : def;
        }

        public double GetNumber(string key, double def)
        {
            JsonValue v = Get(key);
            return v != null && v.Kind == JsonKind.Number ? v.NumberValue : def;
        }

        public bool GetBool(string key, bool def)
        {
            JsonValue v = Get(key);
            return v != null && v.Kind == JsonKind.Bool ? v.BoolValue : def;
        }

        public void Set(string key, JsonValue v) { ObjectValue[key] = v; }
        public void Add(JsonValue v) { ArrayValue.Add(v); }
    }
}
