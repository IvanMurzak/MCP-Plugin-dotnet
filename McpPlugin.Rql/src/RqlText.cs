/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2026 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

#nullable enable
using System;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace com.IvanMurzak.McpPlugin.Rql
{
    /// <summary>
    /// JSON as RQL text. RQL reads JSON, except that its strings keep the escapes <c>\b</c>, <c>\f</c> and <c>\/</c> as they are (for
    /// regular expressions), so these are written another way.
    /// </summary>
    internal static class RqlText
    {
        /// <summary>A text as an RQL string.</summary>
        public static string Quote(string text)
        {
            var sb = new StringBuilder(text.Length + 2).Append('"');
            foreach (var c in text)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < ' ') Escape(sb, c);
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        /// <summary>The RQL text of JSON (its raw text).</summary>
        public static string Of(string json)
        {
            if (json.IndexOf('\\') < 0) return json;
            var sb = new StringBuilder(json.Length + 16);
            for (var i = 0; i < json.Length; i++) // a backslash is only ever inside a string
            {
                if (json[i] != '\\' || i + 1 == json.Length) { sb.Append(json[i]); continue; }
                switch (json[++i])
                {
                    case '/': sb.Append('/'); break;
                    case 'b': Escape(sb, '\b'); break;
                    case 'f': Escape(sb, '\f'); break;
                    default: sb.Append('\\').Append(json[i]); break;
                }
            }
            return sb.ToString();
        }

        /// <summary>The text of a JSON string, other JSON as it is written.</summary>
        public static string TextOrRaw(JsonElement json) => json.ValueKind == JsonValueKind.String ? Text(json) : json.GetRawText();

        /// <summary>The text of a JSON string, also of one with half a surrogate pair, which System.Text.Json refuses to read.</summary>
        public static string Text(JsonElement json)
        {
            try { return json.GetString()!; }
            catch (InvalidOperationException) { return Unescape(json.GetRawText()); }
        }

        private static string Unescape(string json)
        {
            var sb = new StringBuilder(json.Length);
            for (var i = 1; i < json.Length - 1; i++)
            {
                if (json[i] != '\\') { sb.Append(json[i]); continue; }
                switch (json[++i])
                {
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        sb.Append((char)ushort.Parse(json.Substring(i + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: sb.Append(json[i]); break;
                }
            }
            return sb.ToString();
        }

        private static void Escape(StringBuilder sb, char c) => sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
    }
}
