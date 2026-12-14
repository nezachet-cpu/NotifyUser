using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace NotifyUser
{
    internal enum JsonKind
    {
        Null,
        Boolean,
        Number,
        String,
        Array,
        Object
    }

    /// <summary>JSON value. Numbers keep their source text to allow strict integer checks.</summary>
    internal sealed class JsonValue
    {
        private readonly JsonKind kind;
        private readonly object value;
        private readonly int line;
        private readonly int column;

        private JsonValue(JsonKind kind, object value, int line, int column)
        {
            this.kind = kind;
            this.value = value;
            this.line = line;
            this.column = column;
        }

        internal JsonKind Kind { get { return kind; } }
        internal int Line { get { return line; } }
        internal int Column { get { return column; } }

        internal bool IsNull { get { return kind == JsonKind.Null; } }

        internal string Position
        {
            get { return "строка " + line.ToString(CultureInfo.InvariantCulture) + ", столбец " + column.ToString(CultureInfo.InvariantCulture); }
        }

        internal bool AsBoolean { get { return (bool)value; } }
        internal string AsString { get { return (string)value; } }
        internal string NumberText { get { return (string)value; } }
        internal List<JsonValue> AsArray { get { return (List<JsonValue>)value; } }
        internal JsonObject AsObject { get { return (JsonObject)value; } }

        internal static JsonValue Null(int line, int column) { return new JsonValue(JsonKind.Null, null, line, column); }
        internal static JsonValue Boolean(bool v, int line, int column) { return new JsonValue(JsonKind.Boolean, v, line, column); }
        internal static JsonValue Number(string text, int line, int column) { return new JsonValue(JsonKind.Number, text, line, column); }
        internal static JsonValue String(string v, int line, int column) { return new JsonValue(JsonKind.String, v, line, column); }
        internal static JsonValue Array(List<JsonValue> v, int line, int column) { return new JsonValue(JsonKind.Array, v, line, column); }
        internal static JsonValue Object(JsonObject v, int line, int column) { return new JsonValue(JsonKind.Object, v, line, column); }

        /// <summary>Strict integer: only "-?digits", no fraction or exponent.</summary>
        internal bool TryGetInt32(out int result)
        {
            result = 0;
            if (kind != JsonKind.Number)
            {
                return false;
            }

            string text = (string)value;
            if (text.IndexOf('.') >= 0 || text.IndexOf('e') >= 0 || text.IndexOf('E') >= 0)
            {
                return false;
            }

            return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result);
        }
    }

    /// <summary>JSON object that keeps property order. Names are compared case-insensitively.</summary>
    internal sealed class JsonObject
    {
        private readonly List<KeyValuePair<string, JsonValue>> items = new List<KeyValuePair<string, JsonValue>>();
        private readonly Dictionary<string, JsonValue> index = new Dictionary<string, JsonValue>(StringComparer.OrdinalIgnoreCase);

        internal IList<KeyValuePair<string, JsonValue>> Items { get { return items; } }

        internal bool ContainsKey(string name)
        {
            return index.ContainsKey(name);
        }

        internal void Add(string name, JsonValue value)
        {
            index.Add(name, value);
            items.Add(new KeyValuePair<string, JsonValue>(name, value));
        }

        internal bool TryGet(string name, out JsonValue value)
        {
            return index.TryGetValue(name, out value);
        }
    }

    internal sealed class JsonException : Exception
    {
        internal JsonException(string message) : base(message)
        {
        }
    }

    /// <summary>
    /// Small JSON parser: comments (// and /* */), trailing commas, optional BOM,
    /// duplicate names rejected (case-insensitive), nesting depth limited so
    /// hostile input cannot exhaust the stack.
    /// </summary>
    internal sealed class Json
    {
        internal const int MaxDepth = 64;

        private readonly string text;
        private int pos;
        private int line = 1;
        private int lineStart;

        private Json(string text)
        {
            this.text = text;
        }

        internal static JsonValue Parse(string source)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }

            Json parser = new Json(source);
            if (parser.text.Length > 0 && parser.text[0] == (char)0xFEFF)
            {
                parser.pos = 1;
                parser.lineStart = 1;
            }

            parser.SkipTrivia();
            if (parser.pos >= parser.text.Length)
            {
                throw parser.Error("пустой документ");
            }

            JsonValue root = parser.ParseValue(0);
            parser.SkipTrivia();
            if (parser.pos < parser.text.Length)
            {
                throw parser.Error("лишние символы после конца документа");
            }

            return root;
        }

        private int Column
        {
            get { return pos - lineStart + 1; }
        }

        private JsonException Error(string message)
        {
            return new JsonException("Ошибка JSON (строка " + line.ToString(CultureInfo.InvariantCulture) +
                ", столбец " + Column.ToString(CultureInfo.InvariantCulture) + "): " + message + ".");
        }

        private JsonValue ParseValue(int depth)
        {
            if (depth > MaxDepth)
            {
                throw Error("превышена максимальная глубина вложенности (" + MaxDepth.ToString(CultureInfo.InvariantCulture) + ")");
            }

            if (pos >= text.Length)
            {
                throw Error("неожиданный конец документа");
            }

            int startLine = line;
            int startColumn = Column;
            char c = text[pos];
            switch (c)
            {
                case '{':
                    return ParseObject(depth, startLine, startColumn);
                case '[':
                    return ParseArray(depth, startLine, startColumn);
                case '"':
                    return JsonValue.String(ParseString(), startLine, startColumn);
                case 't':
                    ExpectWord("true");
                    return JsonValue.Boolean(true, startLine, startColumn);
                case 'f':
                    ExpectWord("false");
                    return JsonValue.Boolean(false, startLine, startColumn);
                case 'n':
                    ExpectWord("null");
                    return JsonValue.Null(startLine, startColumn);
                default:
                    if (c == '-' || (c >= '0' && c <= '9'))
                    {
                        return JsonValue.Number(ParseNumber(), startLine, startColumn);
                    }

                    throw Error("неожиданный символ '" + Printable(c) + "'");
            }
        }

        private JsonValue ParseObject(int depth, int startLine, int startColumn)
        {
            JsonObject result = new JsonObject();
            pos++; // '{'
            SkipTrivia();

            while (true)
            {
                if (pos >= text.Length)
                {
                    throw Error("объект не закрыт");
                }

                if (text[pos] == '}')
                {
                    pos++;
                    return JsonValue.Object(result, startLine, startColumn);
                }

                if (text[pos] != '"')
                {
                    throw Error("ожидалось имя свойства в двойных кавычках");
                }

                string name = ParseString();
                if (result.ContainsKey(name))
                {
                    throw Error("повторяющееся свойство \"" + name + "\"");
                }

                SkipTrivia();
                if (pos >= text.Length || text[pos] != ':')
                {
                    throw Error("ожидался символ ':'");
                }

                pos++;
                SkipTrivia();
                JsonValue value = ParseValue(depth + 1);
                result.Add(name, value);
                SkipTrivia();

                if (pos >= text.Length)
                {
                    throw Error("объект не закрыт");
                }

                if (text[pos] == ',')
                {
                    pos++;
                    SkipTrivia(); // trailing comma is allowed: the loop accepts '}' next
                    continue;
                }

                if (text[pos] != '}')
                {
                    throw Error("ожидался символ ',' или '}'");
                }
            }
        }

        private JsonValue ParseArray(int depth, int startLine, int startColumn)
        {
            List<JsonValue> result = new List<JsonValue>();
            pos++; // '['
            SkipTrivia();

            while (true)
            {
                if (pos >= text.Length)
                {
                    throw Error("массив не закрыт");
                }

                if (text[pos] == ']')
                {
                    pos++;
                    return JsonValue.Array(result, startLine, startColumn);
                }

                result.Add(ParseValue(depth + 1));
                SkipTrivia();

                if (pos >= text.Length)
                {
                    throw Error("массив не закрыт");
                }

                if (text[pos] == ',')
                {
                    pos++;
                    SkipTrivia();
                    continue;
                }

                if (text[pos] != ']')
                {
                    throw Error("ожидался символ ',' или ']'");
                }
            }
        }

        private string ParseString()
        {
            pos++; // opening quote
            StringBuilder sb = new StringBuilder();
            while (true)
            {
                if (pos >= text.Length)
                {
                    throw Error("строка не закрыта");
                }

                char c = text[pos];
                if (c == '"')
                {
                    pos++;
                    return sb.ToString();
                }

                if (c < 0x20)
                {
                    throw Error("управляющий символ внутри строки (используйте \\n, \\t и т. п.)");
                }

                if (c != '\\')
                {
                    sb.Append(c);
                    pos++;
                    continue;
                }

                pos++;
                if (pos >= text.Length)
                {
                    throw Error("строка не закрыта");
                }

                char e = text[pos];
                pos++;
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
                        sb.Append(ParseHex4());
                        break;
                    default:
                        pos--;
                        throw Error("недопустимая escape-последовательность '\\" + Printable(e) + "'");
                }
            }
        }

        private char ParseHex4()
        {
            if (pos + 4 > text.Length)
            {
                throw Error("неполная последовательность \\u");
            }

            int code = 0;
            for (int i = 0; i < 4; i++)
            {
                char h = text[pos + i];
                int digit;
                if (h >= '0' && h <= '9') digit = h - '0';
                else if (h >= 'a' && h <= 'f') digit = h - 'a' + 10;
                else if (h >= 'A' && h <= 'F') digit = h - 'A' + 10;
                else throw Error("недопустимая последовательность \\u");
                code = (code << 4) | digit;
            }

            pos += 4;
            return (char)code;
        }

        private string ParseNumber()
        {
            int start = pos;
            if (text[pos] == '-')
            {
                pos++;
            }

            if (pos >= text.Length || !IsDigit(text[pos]))
            {
                throw Error("некорректное число");
            }

            if (text[pos] == '0')
            {
                pos++;
                if (pos < text.Length && IsDigit(text[pos]))
                {
                    throw Error("ведущие нули в числе недопустимы");
                }
            }
            else
            {
                while (pos < text.Length && IsDigit(text[pos])) pos++;
            }

            if (pos < text.Length && text[pos] == '.')
            {
                pos++;
                if (pos >= text.Length || !IsDigit(text[pos]))
                {
                    throw Error("некорректная дробная часть числа");
                }

                while (pos < text.Length && IsDigit(text[pos])) pos++;
            }

            if (pos < text.Length && (text[pos] == 'e' || text[pos] == 'E'))
            {
                pos++;
                if (pos < text.Length && (text[pos] == '+' || text[pos] == '-')) pos++;
                if (pos >= text.Length || !IsDigit(text[pos]))
                {
                    throw Error("некорректная экспонента числа");
                }

                while (pos < text.Length && IsDigit(text[pos])) pos++;
            }

            if (pos < text.Length && (char.IsLetterOrDigit(text[pos]) || text[pos] == '_'))
            {
                throw Error("некорректное число");
            }

            return text.Substring(start, pos - start);
        }

        private void ExpectWord(string word)
        {
            if (string.CompareOrdinal(text, pos, word, 0, word.Length) != 0)
            {
                throw Error("неизвестное значение");
            }

            int end = pos + word.Length;
            if (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
            {
                throw Error("неизвестное значение");
            }

            pos = end;
        }

        private void SkipTrivia()
        {
            while (pos < text.Length)
            {
                char c = text[pos];
                if (c == '\n')
                {
                    pos++;
                    line++;
                    lineStart = pos;
                }
                else if (c == ' ' || c == '\t' || c == '\r')
                {
                    pos++;
                }
                else if (c == '/' && pos + 1 < text.Length && text[pos + 1] == '/')
                {
                    pos += 2;
                    while (pos < text.Length && text[pos] != '\n') pos++;
                }
                else if (c == '/' && pos + 1 < text.Length && text[pos + 1] == '*')
                {
                    pos += 2;
                    bool closed = false;
                    while (pos < text.Length)
                    {
                        if (text[pos] == '*' && pos + 1 < text.Length && text[pos + 1] == '/')
                        {
                            pos += 2;
                            closed = true;
                            break;
                        }

                        if (text[pos] == '\n')
                        {
                            line++;
                            lineStart = pos + 1;
                        }

                        pos++;
                    }

                    if (!closed)
                    {
                        throw Error("комментарий /* не закрыт");
                    }
                }
                else
                {
                    return;
                }
            }
        }

        private static bool IsDigit(char c)
        {
            return c >= '0' && c <= '9';
        }

        private static string Printable(char c)
        {
            if (c < 0x20 || c == 0x7F)
            {
                return "\\u" + ((int)c).ToString("X4", CultureInfo.InvariantCulture);
            }

            return c.ToString();
        }

        /// <summary>Quotes a string as a JSON string literal.</summary>
        internal static string Quote(string value)
        {
            if (value == null)
            {
                return "null";
            }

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
                        if (c < 0x20 || c == (char)0x2028 || c == (char)0x2029)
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
            return sb.ToString();
        }
    }
}
