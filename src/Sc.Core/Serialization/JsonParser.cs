using System;
using System.Globalization;
using System.Text;

namespace SetupCraft.Core.Serialization
{
    /// <summary>JSON 文本 -> JsonValue。严格子集解析器，畸形输入抛 JsonFormatException。</summary>
    public sealed class JsonFormatException : Exception
    {
        public JsonFormatException(string message) : base(message) { }
    }

    public sealed class JsonParser
    {
        private readonly string _s;
        private int _i;

        private JsonParser(string s) { _s = s; _i = 0; }

        public static JsonValue Parse(string text)
        {
            if (text == null) throw new JsonFormatException("JSON text is null.");
            JsonParser p = new JsonParser(text);
            p.SkipWs();
            JsonValue v = p.ParseValue();
            p.SkipWs();
            if (p._i != p._s.Length) throw new JsonFormatException("Trailing characters at " + p._i);
            return v;
        }

        private void SkipWs()
        {
            while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
        }

        private JsonValue ParseValue()
        {
            if (_i >= _s.Length) throw new JsonFormatException("Unexpected end.");
            char c = _s[_i];
            if (c == '{') return ParseObject();
            if (c == '[') return ParseArray();
            if (c == '"') return JsonValue.OfString(ParseString());
            if (c == 't') { Expect("true"); return JsonValue.OfBool(true); }
            if (c == 'f') { Expect("false"); return JsonValue.OfBool(false); }
            if (c == 'n') { Expect("null"); return JsonValue.Null(); }
            if (c == '-' || (c >= '0' && c <= '9')) return JsonValue.OfNumber(ParseNumber());
            throw new JsonFormatException("Unexpected char '" + c + "' at " + _i);
        }

        private void Expect(string word)
        {
            if (_i + word.Length > _s.Length || _s.Substring(_i, word.Length) != word)
                throw new JsonFormatException("Expected '" + word + "' at " + _i);
            _i += word.Length;
        }

        private JsonValue ParseObject()
        {
            JsonValue obj = JsonValue.OfObject();
            _i++; // {
            SkipWs();
            if (_i < _s.Length && _s[_i] == '}') { _i++; return obj; }
            while (true)
            {
                SkipWs();
                if (_i >= _s.Length || _s[_i] != '"') throw new JsonFormatException("Expected key at " + _i);
                string key = ParseString();
                SkipWs();
                if (_i >= _s.Length || _s[_i] != ':') throw new JsonFormatException("Expected ':' at " + _i);
                _i++;
                SkipWs();
                obj.Set(key, ParseValue());
                SkipWs();
                if (_i >= _s.Length) throw new JsonFormatException("Unclosed object.");
                if (_s[_i] == ',') { _i++; continue; }
                if (_s[_i] == '}') { _i++; break; }
                throw new JsonFormatException("Expected ',' or '}' at " + _i);
            }
            return obj;
        }

        private JsonValue ParseArray()
        {
            JsonValue arr = JsonValue.OfArray();
            _i++; // [
            SkipWs();
            if (_i < _s.Length && _s[_i] == ']') { _i++; return arr; }
            while (true)
            {
                SkipWs();
                arr.Add(ParseValue());
                SkipWs();
                if (_i >= _s.Length) throw new JsonFormatException("Unclosed array.");
                if (_s[_i] == ',') { _i++; continue; }
                if (_s[_i] == ']') { _i++; break; }
                throw new JsonFormatException("Expected ',' or ']' at " + _i);
            }
            return arr;
        }

        private string ParseString()
        {
            StringBuilder sb = new StringBuilder();
            _i++; // opening quote
            while (_i < _s.Length)
            {
                char c = _s[_i++];
                if (c == '"') return sb.ToString();
                if (c == '\\')
                {
                    if (_i >= _s.Length) throw new JsonFormatException("Dangling escape.");
                    char e = _s[_i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (_i + 4 > _s.Length) throw new JsonFormatException("Bad \\u escape.");
                            int code = int.Parse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                            sb.Append((char)code);
                            _i += 4;
                            break;
                        default: throw new JsonFormatException("Bad escape '\\" + e + "'.");
                    }
                }
                else sb.Append(c);
            }
            throw new JsonFormatException("Unclosed string.");
        }

        private double ParseNumber()
        {
            int start = _i;
            if (_s[_i] == '-') _i++;
            while (_i < _s.Length && ((_s[_i] >= '0' && _s[_i] <= '9') || _s[_i] == '.' || _s[_i] == 'e' || _s[_i] == 'E' || _s[_i] == '+' || _s[_i] == '-')) _i++;
            string num = _s.Substring(start, _i - start);
            double d;
            if (!double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                throw new JsonFormatException("Bad number '" + num + "'.");
            return d;
        }
    }
}
