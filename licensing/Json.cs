using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LicenseKit
{
    /// <summary>
    /// A minimal reader and writer for flat JSON objects.
    /// <para>
    /// Deliberately not a dependency. The client needs to read two tiny flat
    /// objects — the trial record and the .lic envelope — and pulling
    /// Newtonsoft.Json into nine .NET Framework applications to do that would
    /// be a far larger imposition than eighty lines of parsing.
    /// </para>
    /// </summary>
    internal static class Json
    {
        internal static string Write(IDictionary<string, string> values)
        {
            var sb = new StringBuilder("{");
            bool first = true;
            foreach (var kv in values)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append('"').Append(Escape(kv.Key)).Append("\":");
                if (kv.Value == null) sb.Append("null");
                else sb.Append('"').Append(Escape(kv.Value)).Append('"');
            }
            return sb.Append('}').ToString();
        }

        /// <summary>Returns null when the text is not a flat JSON object.</summary>
        internal static Dictionary<string, string> Read(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var result = new Dictionary<string, string>();
            int i = 0;
            SkipWhitespace(text, ref i);
            if (i >= text.Length || text[i] != '{') return null;
            i++;
            SkipWhitespace(text, ref i);
            if (i < text.Length && text[i] == '}') return result;

            while (i < text.Length)
            {
                SkipWhitespace(text, ref i);
                string key = ReadString(text, ref i);
                if (key == null) return null;
                SkipWhitespace(text, ref i);
                if (i >= text.Length || text[i] != ':') return null;
                i++;
                SkipWhitespace(text, ref i);
                if (i >= text.Length) return null;

                if (text[i] == '"')
                {
                    string value = ReadString(text, ref i);
                    if (value == null) return null;
                    result[key] = value;
                }
                else
                {
                    int start = i;
                    while (i < text.Length && text[i] != ',' && text[i] != '}') i++;
                    string literal = text.Substring(start, i - start).Trim();
                    result[key] = literal == "null" ? null : literal;
                }

                SkipWhitespace(text, ref i);
                if (i >= text.Length) return null;
                if (text[i] == ',') { i++; continue; }
                if (text[i] == '}') return result;
                return null;
            }
            return null;
        }

        private static void SkipWhitespace(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static string ReadString(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') return null;
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) return null;
                char esc = s[i++];
                switch (esc)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case '/': sb.Append('/'); break;
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case 'u':
                        if (i + 4 > s.Length) return null;
                        sb.Append((char)int.Parse(s.Substring(i, 4),
                            NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: return null;
                }
            }
            return null;
        }

        private static string Escape(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
