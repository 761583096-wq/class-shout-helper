using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace ClassShout
{
    // 极简 JSON 解析/序列化，面向班级喊话助手的接口协议。
    // 只用 .NET 2.0 就有的 API，避免在 Win7 上依赖额外运行库。
    public static class Json
    {
        public static Dictionary<string, object> ParseObject(string text)
        {
            object value = Parse(text);
            if (!(value is Dictionary<string, object>))
                throw new InvalidDataException("响应不是 JSON 对象");
            return (Dictionary<string, object>)value;
        }

        public static object Parse(string text)
        {
            if (text == null) throw new InvalidDataException("响应为空");
            int index = 0;
            object value = ParseValue(text, ref index);
            SkipWhitespace(text, ref index);
            if (index != text.Length) throw new InvalidDataException("JSON 末尾有多余内容");
            return value;
        }

        public static string Escape(string value)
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
                        if (c < 0x20)
                        {
                            sb.Append("\\u");
                            sb.Append(((int)c).ToString("x4"));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        public static string GetString(IDictionary<string, object> obj, string key)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value) || value == null) return null;
            return value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        public static int GetInt(IDictionary<string, object> obj, string key, int fallback)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value) || value == null) return fallback;
            if (value is int) return (int)value;
            if (value is long)
            {
                long l = (long)value;
                if (l > int.MaxValue) return int.MaxValue;
                if (l < int.MinValue) return int.MinValue;
                return (int)l;
            }
            int parsed;
            if (int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)) return parsed;
            return fallback;
        }

        public static long GetLong(IDictionary<string, object> obj, string key, long fallback)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value) || value == null) return fallback;
            if (value is long) return (long)value;
            if (value is int) return (long)(int)value;
            long parsed;
            if (long.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)) return parsed;
            return fallback;
        }

        public static List<object> GetArray(IDictionary<string, object> obj, string key)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value)) return new List<object>();
            return value as List<object> ?? new List<object>();
        }

        private static void SkipWhitespace(string text, ref int index)
        {
            while (index < text.Length && char.IsWhiteSpace(text, index)) index++;
        }

        private static object ParseValue(string text, ref int index)
        {
            SkipWhitespace(text, ref index);
            if (index >= text.Length) throw new InvalidDataException("JSON 不完整");
            char c = text[index];
            switch (c)
            {
                case '{': return ParseObjectInternal(text, ref index);
                case '[': return ParseArray(text, ref index);
                case '"': return ParseString(text, ref index);
                case 't':
                    Expect(text, ref index, "true");
                    return true;
                case 'f':
                    Expect(text, ref index, "false");
                    return false;
                case 'n':
                    Expect(text, ref index, "null");
                    return null;
                default:
                    return ParseNumber(text, ref index);
            }
        }

        private static void Expect(string text, ref int index, string expected)
        {
            if (index + expected.Length > text.Length ||
                string.CompareOrdinal(text, index, expected, 0, expected.Length) != 0)
                throw new InvalidDataException("JSON 格式错误");
            index += expected.Length;
        }

        private static Dictionary<string, object> ParseObjectInternal(string text, ref int index)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            index++; // {
            SkipWhitespace(text, ref index);
            if (index < text.Length && text[index] == '}')
            {
                index++;
                return result;
            }
            while (true)
            {
                SkipWhitespace(text, ref index);
                if (index >= text.Length || text[index] != '"')
                    throw new InvalidDataException("JSON 对象键缺少引号");
                string key = ParseString(text, ref index);
                SkipWhitespace(text, ref index);
                if (index >= text.Length || text[index] != ':')
                    throw new InvalidDataException("JSON 对象键后缺少冒号");
                index++;
                result[key] = ParseValue(text, ref index);
                SkipWhitespace(text, ref index);
                if (index >= text.Length) throw new InvalidDataException("JSON 对象未闭合");
                if (text[index] == ',') { index++; continue; }
                if (text[index] == '}') { index++; break; }
                throw new InvalidDataException("JSON 对象分隔符错误");
            }
            return result;
        }

        private static List<object> ParseArray(string text, ref int index)
        {
            var result = new List<object>();
            index++; // [
            SkipWhitespace(text, ref index);
            if (index < text.Length && text[index] == ']')
            {
                index++;
                return result;
            }
            while (true)
            {
                result.Add(ParseValue(text, ref index));
                SkipWhitespace(text, ref index);
                if (index >= text.Length) throw new InvalidDataException("JSON 数组未闭合");
                if (text[index] == ',') { index++; continue; }
                if (text[index] == ']') { index++; break; }
                throw new InvalidDataException("JSON 数组分隔符错误");
            }
            return result;
        }

        private static string ParseString(string text, ref int index)
        {
            var sb = new StringBuilder();
            index++; // "
            while (index < text.Length)
            {
                char c = text[index++];
                if (c == '"') return sb.ToString();
                if (c == '\\')
                {
                    if (index >= text.Length) break;
                    char esc = text[index++];
                    switch (esc)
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
                            if (index + 4 > text.Length) throw new InvalidDataException("JSON 转义不完整");
                            sb.Append((char)Convert.ToInt32(text.Substring(index, 4), 16));
                            index += 4;
                            break;
                        default:
                            throw new InvalidDataException("JSON 转义非法");
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            throw new InvalidDataException("JSON 字符串未闭合");
        }

        private static object ParseNumber(string text, ref int index)
        {
            int start = index;
            if (index < text.Length && text[index] == '-') index++;
            while (index < text.Length && char.IsDigit(text, index)) index++;
            bool isFraction = false;
            if (index < text.Length && text[index] == '.')
            {
                isFraction = true;
                index++;
                while (index < text.Length && char.IsDigit(text, index)) index++;
            }
            if (index < text.Length && (text[index] == 'e' || text[index] == 'E'))
            {
                isFraction = true;
                index++;
                if (index < text.Length && (text[index] == '+' || text[index] == '-')) index++;
                while (index < text.Length && char.IsDigit(text, index)) index++;
            }
            if (index == start) throw new InvalidDataException("JSON 值非法");
            string number = text.Substring(start, index - start);
            long integer;
            if (!isFraction && long.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out integer))
            {
                if (integer >= int.MinValue && integer <= int.MaxValue) return (int)integer;
                return integer;
            }
            double floating;
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out floating))
                throw new InvalidDataException("JSON 数字非法");
            return floating;
        }
    }
}
