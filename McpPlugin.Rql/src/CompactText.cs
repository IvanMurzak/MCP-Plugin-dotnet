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
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using global::Rql.Execution;

namespace com.IvanMurzak.McpPlugin.Rql
{
    /// <summary>JSON result (a ResponseCallTool built by the tool itself) → compact text: <c>key: value</c> lines, RQL-style literals, tables for lists of flat objects.</summary>
    internal sealed class CompactText
    {
        private static readonly char[] Separators = { '|', ',', '\n', '\r', '{', '}', '[', ']', '"', ':' };
        private static readonly char[] RowBreakers = { '|', '\n', '\r' };

        public CompactText(ToolTextEscaping escaping) { Escaping = escaping; }

        public ToolTextEscaping Escaping { get; }

        /// <summary>
        /// The columns of <paramref name="items"/> when they are at least two objects whose values are all scalars (rows), in
        /// first-seen order, keeping the keys whose value passes <paramref name="keep"/>; null when they are not rows.
        /// </summary>
        public static List<string>? FlatColumns(IList<JsonNode?> items, Func<JsonNode?, bool> keep)
        {
            if (items.Count < 2 || !items.All(x => x is JsonObject xo && xo.All(kv => !(kv.Value is JsonObject) && !(kv.Value is JsonArray))))
                return null;
            var columns = new List<string>();
            foreach (var row in items.OfType<JsonObject>())
                foreach (var kv in row)
                    if (keep(kv.Value) && !columns.Contains(kv.Key)) columns.Add(kv.Key);
            return columns;
        }

        // A value that a tool put there itself (a DateTime, a Guid) is a text only once it is written.
        private static string Text(JsonValue v) => v.TryGetValue<string>(out var s) ? s : JsonNode.Parse(v.ToJsonString())!.GetValue<string>();

        /// <summary>One cell of an "a|b" row, quoted as RQL's: text bare unless it is empty, "null", in spaces or holds a row separator.</summary>
        public string RowCell(JsonNode? v) => v switch
        {
            null => "null",
            JsonValue jv when jv.GetValueKind() == JsonValueKind.String => Text(jv) is var s && (s.Length == 0 || s.IndexOfAny(RowBreakers) >= 0 || s == "null" || s.Trim() != s)
                ? ToolText.Quote(s, Escaping) : s,
            _ => v.ToJsonString(),
        };

        public string Render(JsonNode? node)
        {
            if (node is JsonObject o && o.Count > 0)
            {
                var sb = new StringBuilder();
                foreach (var kv in o)
                {
                    if (IsEmpty(kv.Value)) continue;
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(Key(kv.Key)).Append(':');
                    if (Table(kv.Value) is string table) sb.Append('\n').Append(table);
                    else sb.Append(' ').Append(Inline(kv.Value));
                }
                return sb.ToString();
            }
            return Table(node) ?? Inline(node);
        }

        /// <summary>A list of at least two objects whose values are all scalars, as <c>a | b</c> rows under a header.</summary>
        private string? Table(JsonNode? node)
        {
            if (!(node is JsonArray a) || !(FlatColumns(a, v => !IsEmpty(v)) is List<string> columns))
                return null;
            var sb = new StringBuilder(string.Join(" | ", columns.Select(c => Key(c))));
            foreach (var row in a.OfType<JsonObject>())
                sb.Append('\n').Append(string.Join(" | ", columns.Select(c => row.TryGetPropertyValue(c, out var v) && !IsEmpty(v) ? Inline(v) : "")));
            return sb.ToString();
        }

        private string Inline(JsonNode? node, bool nested = false)
        {
            switch (node)
            {
                case null: return "null";
                case JsonObject o:
                    return "{" + string.Join(", ", o.Where(kv => !IsEmpty(kv.Value)).Select(kv => Key(kv.Key, nested: true) + ": " + Inline(kv.Value, nested: true))) + "}";
                case JsonArray a:
                    return "[" + string.Join(", ", a.Select(i => Inline(i, nested: true))) + "]";
                case JsonValue v when v.GetValueKind() == JsonValueKind.String:
                    var s = Text(v);
                    if (nested) return AgentFormat.NestedText(s, t => RqlText.Of(ToolText.Quote(t, Escaping))); // as RQL shows a value

                    var quoted = ToolText.Quote(s, Escaping);
                    return NeedsQuotes(s, quoted) ? quoted : s;
                default:
                    return node.ToJsonString();
            }
        }

        // Bare text unless it could be misread (empty, separators, a number / keyword look-alike, surrounding spaces) or the
        // configured escaping has to escape something in it.
        private static bool NeedsQuotes(string s, string quoted) =>
            s.Length == 0 || s.Trim() != s || s.IndexOfAny(Separators) >= 0 ||
            s == "null" || s == "true" || s == "false" || double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ||
            quoted.Length != s.Length + 2;

        private string Key(string key, bool nested = false) =>
            nested ? AgentFormat.NestedKey(key, k => RqlText.Of(ToolText.Quote(k, Escaping)))
            : key.Length > 0 && (char.IsLetter(key[0]) || key[0] == '_' || key[0] == '$') && key.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '$')
                ? key : ToolText.Quote(key, Escaping);

        private static bool IsEmpty(JsonNode? v) => v == null || (v is JsonArray a && a.Count == 0) || (v is JsonObject o && o.Count == 0);
    }
}
