using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WirelessBatteryTray
{
    /// <summary>
    /// The settings and cache files are tiny, so a small JSON reader/writer is enough. Avoiding
    /// System.Web.Extensions keeps the process lighter and works on every .NET Framework 4.x.
    /// </summary>
    internal static class Json
    {
        public static string Quote(string value)
        {
            if (value == null) return "null";
            StringBuilder sb = new StringBuilder(value.Length + 2);
            sb.Append('"');
            foreach (char c in value)
            {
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
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        public static object Parse(string text)
        {
            Parser parser = new Parser(text ?? "");
            object value = parser.ReadValue();
            parser.SkipWhitespace();
            if (!parser.AtEnd) throw new FormatException("JSON 末尾有多余内容。");
            return value;
        }

        public static string Str(Dictionary<string, object> obj, string key, string fallback)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value) || !(value is string)) return fallback;
            return (string)value;
        }

        public static bool Bool(Dictionary<string, object> obj, string key, bool fallback)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value) || !(value is bool)) return fallback;
            return (bool)value;
        }

        public static long Long(Dictionary<string, object> obj, string key, long fallback)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value)) return fallback;
            if (value is long) return (long)value;
            if (value is double)
            {
                double d = (double)value;
                if (d >= long.MinValue && d <= long.MaxValue) return (long)Math.Round(d);
            }
            return fallback;
        }

        public static int Int(Dictionary<string, object> obj, string key, int fallback)
        {
            long l = Long(obj, key, fallback);
            if (l < int.MinValue || l > int.MaxValue) return fallback;
            return (int)l;
        }

        public static bool Has(Dictionary<string, object> obj, string key)
        {
            return obj != null && obj.ContainsKey(key);
        }

        private sealed class Parser
        {
            private readonly string _s;
            private int _i;

            public Parser(string s) { _s = s; _i = 0; }
            public bool AtEnd { get { return _i >= _s.Length; } }

            public void SkipWhitespace()
            {
                while (_i < _s.Length)
                {
                    char c = _s[_i];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\uFEFF') _i++;
                    else break;
                }
            }

            public object ReadValue()
            {
                SkipWhitespace();
                if (_i >= _s.Length) throw new FormatException("JSON 意外结束。");
                char c = _s[_i];
                if (c == '{') return ReadObject();
                if (c == '[') return ReadArray();
                if (c == '"') return ReadString();
                if (c == 't' && Match("true")) return true;
                if (c == 'f' && Match("false")) return false;
                if (c == 'n' && Match("null")) return null;
                if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                throw new FormatException("JSON 在位置 " + _i + " 处无法识别。");
            }

            private bool Match(string literal)
            {
                if (string.CompareOrdinal(_s, _i, literal, 0, literal.Length) == 0)
                {
                    _i += literal.Length;
                    return true;
                }
                return false;
            }

            private Dictionary<string, object> ReadObject()
            {
                Dictionary<string, object> obj = new Dictionary<string, object>(StringComparer.Ordinal);
                _i++; // {
                SkipWhitespace();
                if (_i < _s.Length && _s[_i] == '}') { _i++; return obj; }
                while (true)
                {
                    SkipWhitespace();
                    if (_i >= _s.Length || _s[_i] != '"') throw new FormatException("JSON 对象的键不是字符串。");
                    string key = ReadString();
                    SkipWhitespace();
                    if (_i >= _s.Length || _s[_i] != ':') throw new FormatException("JSON 对象缺少冒号。");
                    _i++;
                    obj[key] = ReadValue();
                    SkipWhitespace();
                    if (_i >= _s.Length) throw new FormatException("JSON 对象未闭合。");
                    if (_s[_i] == ',') { _i++; continue; }
                    if (_s[_i] == '}') { _i++; return obj; }
                    throw new FormatException("JSON 对象成员之间缺少逗号。");
                }
            }

            private List<object> ReadArray()
            {
                List<object> list = new List<object>();
                _i++; // [
                SkipWhitespace();
                if (_i < _s.Length && _s[_i] == ']') { _i++; return list; }
                while (true)
                {
                    list.Add(ReadValue());
                    SkipWhitespace();
                    if (_i >= _s.Length) throw new FormatException("JSON 数组未闭合。");
                    if (_s[_i] == ',') { _i++; continue; }
                    if (_s[_i] == ']') { _i++; return list; }
                    throw new FormatException("JSON 数组成员之间缺少逗号。");
                }
            }

            private string ReadString()
            {
                _i++; // opening quote
                StringBuilder sb = new StringBuilder();
                while (_i < _s.Length)
                {
                    char c = _s[_i++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\')
                    {
                        sb.Append(c);
                        continue;
                    }
                    if (_i >= _s.Length) throw new FormatException("JSON 转义未完成。");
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
                            if (_i + 4 > _s.Length) throw new FormatException("JSON Unicode 转义不完整。");
                            int code;
                            if (!int.TryParse(_s.Substring(_i, 4), NumberStyles.HexNumber,
                                CultureInfo.InvariantCulture, out code))
                            {
                                throw new FormatException("JSON Unicode 转义无效。");
                            }
                            sb.Append((char)code);
                            _i += 4;
                            break;
                        default:
                            throw new FormatException("JSON 转义字符无效。");
                    }
                }
                throw new FormatException("JSON 字符串未闭合。");
            }

            private object ReadNumber()
            {
                int start = _i;
                if (_s[_i] == '-') _i++;
                while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
                bool isFloat = false;
                if (_i < _s.Length && _s[_i] == '.')
                {
                    isFloat = true;
                    _i++;
                    while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
                }
                if (_i < _s.Length && (_s[_i] == 'e' || _s[_i] == 'E'))
                {
                    isFloat = true;
                    _i++;
                    if (_i < _s.Length && (_s[_i] == '+' || _s[_i] == '-')) _i++;
                    while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
                }
                string token = _s.Substring(start, _i - start);
                if (!isFloat)
                {
                    long l;
                    if (long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) return l;
                }
                double d;
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                    throw new FormatException("JSON 数字无效。");
                return d;
            }
        }
    }
}
