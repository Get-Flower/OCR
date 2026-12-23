using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace OcrCad.Core.Json
{
    /// <summary>
    /// Small dependency-free JSON reader/writer. Core targets netstandard2.0 and must stay free of
    /// package dependencies so the host adapter ships only two DLLs (OcrCad.Host.*.dll + OcrCad.Core.dll).
    /// Supported value types: Dictionary&lt;string, object&gt;, List&lt;object&gt;, string, bool, numeric types, null.
    /// </summary>
    public static class MiniJson
    {
        public static string Serialize(object value)
        {
            var sb = new StringBuilder(256);
            WriteValue(sb, value);
            return sb.ToString();
        }

        public static void WriteValue(StringBuilder sb, object value)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }

            if (value is string s)
            {
                WriteString(sb, s);
                return;
            }

            if (value is bool b)
            {
                sb.Append(b ? "true" : "false");
                return;
            }

            if (value is double d)
            {
                if (double.IsNaN(d) || double.IsInfinity(d)) sb.Append("null");
                else sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }

            if (value is float f)
            {
                if (float.IsNaN(f) || float.IsInfinity(f)) sb.Append("null");
                else sb.Append(f.ToString("R", CultureInfo.InvariantCulture));
                return;
            }

            if (value is int || value is long || value is short || value is byte || value is uint || value is ulong || value is decimal)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }

            if (value is IDictionary<string, object> map)
            {
                sb.Append('{');
                bool first = true;
                foreach (KeyValuePair<string, object> kv in map)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, kv.Key);
                    sb.Append(':');
                    WriteValue(sb, kv.Value);
                }

                sb.Append('}');
                return;
            }

            if (value is IDictionary legacyMap)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry entry in legacyMap)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, Convert.ToString(entry.Key, CultureInfo.InvariantCulture));
                    sb.Append(':');
                    WriteValue(sb, entry.Value);
                }

                sb.Append('}');
                return;
            }

            if (value is IEnumerable list)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in list)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteValue(sb, item);
                }

                sb.Append(']');
                return;
            }

            WriteString(sb, Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        public static void WriteString(StringBuilder sb, string s)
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
                        if (c < 0x20)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }

                        break;
                }
            }

            sb.Append('"');
        }

        public static object Parse(string text)
        {
            if (text == null) throw new ArgumentNullException("text");
            int index = 0;
            object value = ParseValue(text, ref index);
            SkipWhitespace(text, ref index);
            if (index < text.Length)
            {
                throw new FormatException("Unexpected trailing characters at position " + index + ".");
            }

            return value;
        }

        private static void SkipWhitespace(string text, ref int index)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
        }

        private static object ParseValue(string text, ref int index)
        {
            SkipWhitespace(text, ref index);
            if (index >= text.Length) throw new FormatException("Unexpected end of JSON.");

            char c = text[index];
            switch (c)
            {
                case '{': return ParseObject(text, ref index);
                case '[': return ParseArray(text, ref index);
                case '"': return ParseString(text, ref index);
                case 't': Expect(text, ref index, "true"); return true;
                case 'f': Expect(text, ref index, "false"); return false;
                case 'n': Expect(text, ref index, "null"); return null;
                default: return ParseNumber(text, ref index);
            }
        }

        private static void Expect(string text, ref int index, string token)
        {
            if (index + token.Length > text.Length || string.CompareOrdinal(text, index, token, 0, token.Length) != 0)
            {
                throw new FormatException("Invalid JSON literal at position " + index + ".");
            }

            index += token.Length;
        }

        private static Dictionary<string, object> ParseObject(string text, ref int index)
        {
            var map = new Dictionary<string, object>(StringComparer.Ordinal);
            index++;
            SkipWhitespace(text, ref index);
            if (index < text.Length && text[index] == '}')
            {
                index++;
                return map;
            }

            while (true)
            {
                SkipWhitespace(text, ref index);
                if (index >= text.Length || text[index] != '"') throw new FormatException("Expected property name at position " + index + ".");
                string key = ParseString(text, ref index);
                SkipWhitespace(text, ref index);
                if (index >= text.Length || text[index] != ':') throw new FormatException("Expected ':' at position " + index + ".");
                index++;
                map[key] = ParseValue(text, ref index);
                SkipWhitespace(text, ref index);
                if (index >= text.Length) throw new FormatException("Unterminated object.");
                char c = text[index++];
                if (c == '}') return map;
                if (c != ',') throw new FormatException("Expected ',' or '}' at position " + (index - 1) + ".");
            }
        }

        private static List<object> ParseArray(string text, ref int index)
        {
            var list = new List<object>();
            index++;
            SkipWhitespace(text, ref index);
            if (index < text.Length && text[index] == ']')
            {
                index++;
                return list;
            }

            while (true)
            {
                list.Add(ParseValue(text, ref index));
                SkipWhitespace(text, ref index);
                if (index >= text.Length) throw new FormatException("Unterminated array.");
                char c = text[index++];
                if (c == ']') return list;
                if (c != ',') throw new FormatException("Expected ',' or ']' at position " + (index - 1) + ".");
            }
        }

        private static string ParseString(string text, ref int index)
        {
            index++;
            var sb = new StringBuilder();
            while (index < text.Length)
            {
                char c = text[index++];
                if (c == '"') return sb.ToString();
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }

                if (index >= text.Length) throw new FormatException("Unterminated escape sequence.");
                char e = text[index++];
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
                        if (index + 4 > text.Length) throw new FormatException("Invalid unicode escape.");
                        sb.Append((char)int.Parse(text.Substring(index, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        index += 4;
                        break;
                    default: throw new FormatException("Unknown escape '\\" + e + "'.");
                }
            }

            throw new FormatException("Unterminated string.");
        }

        private static object ParseNumber(string text, ref int index)
        {
            int start = index;
            while (index < text.Length)
            {
                char c = text[index];
                if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E') index++;
                else break;
            }

            if (start == index) throw new FormatException("Invalid value at position " + start + ".");
            double value = double.Parse(text.Substring(start, index - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            return value;
        }
    }

    /// <summary>Typed readers for the object graph produced by <see cref="MiniJson.Parse"/>.</summary>
    public static class JsonExtensions
    {
        public static Dictionary<string, object> AsMap(object value)
        {
            return value as Dictionary<string, object>;
        }

        public static string GetString(this Dictionary<string, object> map, string key, string fallback = null)
        {
            if (map == null) return fallback;
            object v;
            if (!map.TryGetValue(key, out v) || v == null) return fallback;
            return v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static double GetDouble(this Dictionary<string, object> map, string key, double fallback = 0)
        {
            if (map == null) return fallback;
            object v;
            if (!map.TryGetValue(key, out v) || v == null) return fallback;
            if (v is double d) return d;
            if (v is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)) return parsed;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        public static int GetInt(this Dictionary<string, object> map, string key, int fallback = 0)
        {
            if (map == null) return fallback;
            object v;
            if (!map.TryGetValue(key, out v) || v == null) return fallback;
            if (v is double d) return (int)d;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        public static bool GetBool(this Dictionary<string, object> map, string key, bool fallback = false)
        {
            if (map == null) return fallback;
            object v;
            if (!map.TryGetValue(key, out v) || v == null) return fallback;
            if (v is bool b) return b;
            return fallback;
        }

        public static List<object> GetArray(this Dictionary<string, object> map, string key)
        {
            if (map == null) return null;
            object v;
            if (!map.TryGetValue(key, out v)) return null;
            return v as List<object>;
        }

        public static Dictionary<string, object> GetMap(this Dictionary<string, object> map, string key)
        {
            if (map == null) return null;
            object v;
            if (!map.TryGetValue(key, out v)) return null;
            return v as Dictionary<string, object>;
        }
    }
}
