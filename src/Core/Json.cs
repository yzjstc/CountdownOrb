using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FloatingBall.Core
{
    /// <summary>
    /// 有序 JSON 对象：按写入顺序保存键值，输出的数据文件字段顺序稳定、便于人工查看。
    /// 值只会是 string / double / bool / null / JsonObject / List&lt;object&gt;。
    /// </summary>
    public sealed class JsonObject
    {
        private readonly List<KeyValuePair<string, object>> _items =
            new List<KeyValuePair<string, object>>();

        public IList<KeyValuePair<string, object>> Items
        {
            get { return _items; }
        }

        public void Set(string key, object value)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].Key == key)
                {
                    _items[i] = new KeyValuePair<string, object>(key, value);
                    return;
                }
            }
            _items.Add(new KeyValuePair<string, object>(key, value));
        }

        public bool Contains(string key)
        {
            object value;
            return TryGet(key, out value);
        }

        public bool TryGet(string key, out object value)
        {
            foreach (KeyValuePair<string, object> item in _items)
            {
                if (item.Key == key)
                {
                    value = item.Value;
                    return true;
                }
            }
            value = null;
            return false;
        }

        public string GetString(string key, string fallback)
        {
            object value;
            if (TryGet(key, out value) && value is string)
            {
                return (string)value;
            }
            return fallback;
        }

        public double GetNumber(string key, double fallback)
        {
            object value;
            if (TryGet(key, out value) && value is double)
            {
                return (double)value;
            }
            return fallback;
        }

        public bool GetBool(string key, bool fallback)
        {
            object value;
            if (TryGet(key, out value) && value is bool)
            {
                return (bool)value;
            }
            return fallback;
        }

        public JsonObject GetObject(string key)
        {
            object value;
            return TryGet(key, out value) ? value as JsonObject : null;
        }

        public List<object> GetArray(string key)
        {
            object value;
            return TryGet(key, out value) ? value as List<object> : null;
        }
    }

    /// <summary>
    /// 最小 JSON 读写，只依赖 mscorlib，不引入额外程序集。
    /// 读取遇到非法内容抛 FormatException，由调用方决定回退策略。
    /// </summary>
    public static class Json
    {
        public static object Parse(string text)
        {
            Reader reader = new Reader(text ?? "");
            reader.SkipWhitespace();
            object value = reader.ReadValue();
            reader.SkipWhitespace();
            if (!reader.AtEnd)
            {
                throw new FormatException("JSON 末尾有多余内容。");
            }
            return value;
        }

        public static string Serialize(object value)
        {
            StringBuilder sb = new StringBuilder();
            Write(sb, value, 0);
            sb.Append("\r\n");
            return sb.ToString();
        }

        private static void Write(StringBuilder sb, object value, int indent)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }
            string text = value as string;
            if (text != null)
            {
                WriteString(sb, text);
                return;
            }
            if (value is bool)
            {
                sb.Append((bool)value ? "true" : "false");
                return;
            }
            if (value is double || value is int || value is long || value is float)
            {
                double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                sb.Append(number.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            JsonObject obj = value as JsonObject;
            if (obj != null)
            {
                if (obj.Items.Count == 0)
                {
                    sb.Append("{}");
                    return;
                }
                sb.Append("{\r\n");
                for (int i = 0; i < obj.Items.Count; i++)
                {
                    Indent(sb, indent + 1);
                    WriteString(sb, obj.Items[i].Key);
                    sb.Append(": ");
                    Write(sb, obj.Items[i].Value, indent + 1);
                    sb.Append(i == obj.Items.Count - 1 ? "\r\n" : ",\r\n");
                }
                Indent(sb, indent);
                sb.Append("}");
                return;
            }
            System.Collections.IList list = value as System.Collections.IList;
            if (list != null)
            {
                if (list.Count == 0)
                {
                    sb.Append("[]");
                    return;
                }
                sb.Append("[\r\n");
                for (int i = 0; i < list.Count; i++)
                {
                    Indent(sb, indent + 1);
                    Write(sb, list[i], indent + 1);
                    sb.Append(i == list.Count - 1 ? "\r\n" : ",\r\n");
                }
                Indent(sb, indent);
                sb.Append("]");
                return;
            }
            WriteString(sb, Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        private static void Indent(StringBuilder sb, int level)
        {
            sb.Append(' ', level * 2);
        }

        private static void WriteString(StringBuilder sb, string value)
        {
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
                        if (c < ' ')
                        {
                            sb.Append("\\u");
                            sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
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

        private sealed class Reader
        {
            private readonly string _text;
            private int _pos;

            public Reader(string text)
            {
                _text = text;
                _pos = 0;
                if (_text.Length > 0 && _text[0] == '﻿')
                {
                    _pos = 1;
                }
            }

            public bool AtEnd
            {
                get { return _pos >= _text.Length; }
            }

            public void SkipWhitespace()
            {
                while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos]))
                {
                    _pos++;
                }
            }

            public object ReadValue()
            {
                SkipWhitespace();
                if (AtEnd)
                {
                    throw Error("意外的结尾");
                }
                char c = _text[_pos];
                switch (c)
                {
                    case '{': return ReadObject();
                    case '[': return ReadArray();
                    case '"': return ReadString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9'))
                        {
                            return ReadNumber();
                        }
                        throw Error("无法识别的字符 '" + c + "'");
                }
            }

            private JsonObject ReadObject()
            {
                JsonObject obj = new JsonObject();
                _pos++;
                SkipWhitespace();
                if (Peek() == '}')
                {
                    _pos++;
                    return obj;
                }
                while (true)
                {
                    SkipWhitespace();
                    if (Peek() != '"')
                    {
                        throw Error("对象的键必须是字符串");
                    }
                    string key = ReadString();
                    SkipWhitespace();
                    if (Peek() != ':')
                    {
                        throw Error("缺少冒号");
                    }
                    _pos++;
                    object value = ReadValue();
                    obj.Set(key, value);
                    SkipWhitespace();
                    char c = Peek();
                    _pos++;
                    if (c == ',')
                    {
                        continue;
                    }
                    if (c == '}')
                    {
                        return obj;
                    }
                    throw Error("对象中缺少逗号或右花括号");
                }
            }

            private List<object> ReadArray()
            {
                List<object> list = new List<object>();
                _pos++;
                SkipWhitespace();
                if (Peek() == ']')
                {
                    _pos++;
                    return list;
                }
                while (true)
                {
                    list.Add(ReadValue());
                    SkipWhitespace();
                    char c = Peek();
                    _pos++;
                    if (c == ',')
                    {
                        continue;
                    }
                    if (c == ']')
                    {
                        return list;
                    }
                    throw Error("数组中缺少逗号或右方括号");
                }
            }

            private string ReadString()
            {
                StringBuilder sb = new StringBuilder();
                _pos++;
                while (true)
                {
                    if (AtEnd)
                    {
                        throw Error("字符串没有结束引号");
                    }
                    char c = _text[_pos++];
                    if (c == '"')
                    {
                        return sb.ToString();
                    }
                    if (c != '\\')
                    {
                        sb.Append(c);
                        continue;
                    }
                    if (AtEnd)
                    {
                        throw Error("转义字符不完整");
                    }
                    char e = _text[_pos++];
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
                            if (_pos + 4 > _text.Length)
                            {
                                throw Error("\\u 转义不完整");
                            }
                            int code;
                            if (!int.TryParse(_text.Substring(_pos, 4), NumberStyles.HexNumber,
                                    CultureInfo.InvariantCulture, out code))
                            {
                                throw Error("\\u 转义不是十六进制");
                            }
                            sb.Append((char)code);
                            _pos += 4;
                            break;
                        default:
                            throw Error("未知转义 \\" + e);
                    }
                }
            }

            private double ReadNumber()
            {
                int start = _pos;
                if (Peek() == '-')
                {
                    _pos++;
                }
                while (!AtEnd)
                {
                    char c = _text[_pos];
                    if ((c >= '0' && c <= '9') || c == '.' || c == 'e' || c == 'E' ||
                        c == '+' || c == '-')
                    {
                        _pos++;
                        continue;
                    }
                    break;
                }
                double value;
                if (!double.TryParse(_text.Substring(start, _pos - start), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out value))
                {
                    throw Error("数字格式错误");
                }
                return value;
            }

            private void Expect(string word)
            {
                if (_pos + word.Length > _text.Length ||
                    string.CompareOrdinal(_text, _pos, word, 0, word.Length) != 0)
                {
                    throw Error("应为 " + word);
                }
                _pos += word.Length;
            }

            private char Peek()
            {
                return AtEnd ? '\0' : _text[_pos];
            }

            private FormatException Error(string message)
            {
                return new FormatException("JSON 解析失败（位置 " +
                    _pos.ToString(CultureInfo.InvariantCulture) + "）：" + message);
            }
        }
    }
}
