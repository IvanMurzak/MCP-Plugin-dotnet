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
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet.Utils;
using global::Rql;
using global::Rql.Execution;

namespace com.IvanMurzak.McpPlugin.Rql
{
    /// <summary>
    /// RQL as the data layer of every tool (<see cref="IToolBinding"/>): one type model, one set of adapters and one literal
    /// syntax for rql-query / rql-mutate and for every other tool:
    /// <list type="bullet">
    /// <item>schema: simple parameters (text, number, bool, enum, lists of those) are plain JSON schema; every other parameter
    /// is an RQL value given as text, its type described once per tool from RQL's type model and adapters;</item>
    /// <item>arguments: evaluated by RQL (literals, <c>ref("Node3D#12")</c>, the engine's find function) and coerced with
    /// the same rules as <c>set</c>;</item>
    /// <item>results: returned values are shown as RQL query results; JSON results as compact text.</item>
    /// </list>
    /// What differs between engines is <see cref="RqlHost"/>'s. Thread-safe; override <see cref="Result"/> for a tool result
    /// of the engine with a text of its own.
    /// </summary>
    public class RqlToolBinding : IToolBinding
    {
        // Weak: the binding may outlive the assembly of a tool.
        private volatile ConditionalWeakTable<MethodInfo, ToolSignature> _signatures = new ConditionalWeakTable<MethodInfo, ToolSignature>();

        private volatile CompactText _compact = new CompactText(ToolTextEscaping.Minimal);

        /// <param name="host">The engine's rules.</param>
        public RqlToolBinding(RqlHost host) { Host = host ?? throw new ArgumentNullException(nameof(host)); }

        /// <summary>The engine's rules, e.g. for the <see cref="RqlJsonConverter"/> of the same plugin.</summary>
        public RqlHost Host { get; }

        /// <summary>How quoted text in results is escaped (Minimal keeps non-ASCII and most characters as they are).</summary>
        public ToolTextEscaping Escaping
        {
            get => _compact.Escaping;
            set => _compact = new CompactText(value);
        }

        /// <summary>Install this binding on <paramref name="tools"/>, with <paramref name="escaping"/> for quoted result text. On the main thread.</summary>
        public void Install(IToolManager? tools, ToolTextEscaping escaping)
        {
            Escaping = escaping;
            if (tools == null) return;
            Prebuild(tools);
            if (ReferenceEquals(tools.ToolBinding, this)) tools.ToolBinding = null; // installed again: the tools read their signatures anew
            tools.ToolBinding = this;
        }

        /// <summary>
        /// Build every tool's signature now, on the calling (main) thread, before the binding is installed: a tools/list on a
        /// background thread then reads them from the cache and does not wait for the main thread, which may be waiting for it.
        /// </summary>
        private void Prebuild(IToolManager tools)
        {
            foreach (var tool in tools.GetAllTools())
                if (tool is RunTool run && run.Method != null)
                {
                    // The class member is the reflected description, the one McpPlugin passes. A failure here is left to
                    // McpPlugin's guarded Describe (it logs and keeps the reflected signature for that tool).
                    try { Describe(run.Name, run.Method, run.Description); }
                    catch (Exception) { }
                }
        }

        /// <summary>Forget cached signatures (after modules / adapters change); tools that were already listed show the new ones after the next <see cref="Install"/>.</summary>
        public void Reset() => _signatures = new ConditionalWeakTable<MethodInfo, ToolSignature>();

        // ------------------------------------------------------------ schema

        public ToolSignature? Describe(string toolName, MethodInfo method, string? description) =>
            _signatures.TryGetValue(method, out var known) ? known : DescribeOnMainThread(method, description);

        private ToolSignature DescribeOnMainThread(MethodInfo method, string? description)
        {
            var signatures = _signatures; // one built before a Reset is not kept after it
            ToolSignature? built = null;
            // Waits through a modal window: a failed describe is cached for good (the tool would keep the reflected signature).
            Host.RunThroughModalWindows(() => built = Build(method, description));
            return signatures.GetValue(method, _ => built!);
        }

        private ToolSignature Build(MethodInfo method, string? description)
        {
            var engine = Host.EngineNow;
            var writer = new TypeWriter(Host, engine);
            var properties = new JsonObject();
            var described = new List<(JsonObject schema, string text)>();
            var required = new JsonArray();
            foreach (var p in AgentParameters(method))
            {
                var text = (p.GetCustomAttribute<RqlArgumentAttribute>()?.Description ?? p.GetCustomAttribute<DescriptionAttribute>()?.Description)?.Trim();
                var schema = Scalars.Schema(p.ParameterType, engine);
                if (schema == null)
                {
                    schema = new JsonObject { ["type"] = "string" };
                    text = (text == null ? "" : text + " ") + "RQL: " + writer.Ref(p.ParameterType);
                }
                if (!string.IsNullOrEmpty(text)) described.Add((schema, text!));
                properties[p.Name!] = schema;
                // Required = no default, not [Optional] and not nullable (int? or an NRT-annotated string? / NodeRef?), the same
                // rule as the reflected schema's; an omitted nullable argument reaches the method as null.
                if (!p.HasDefaultValue && !p.IsOptional && !MethodUtils.IsParameterNullable(p)) required.Add(p.Name);
            }
            var block = writer.Block();
            foreach (var (schema, text) in described) schema["description"] = writer.Resolve(text);
            var input = new JsonObject { ["type"] = "object", ["properties"] = properties };
            if (required.Count > 0) input["required"] = required;
            var full = block.Length == 0 ? description : string.IsNullOrWhiteSpace(description) ? block : description!.TrimEnd() + "\n\n" + block;
            return new ToolSignature(full, input, outputSchema: null);
        }

        private static IEnumerable<ParameterInfo> AgentParameters(MethodInfo method) =>
            method.GetParameters().Where(p => p.GetCustomAttribute<RequestIDAttribute>() == null && !MethodUtils.IsCancellationToken(p));

        // ------------------------------------------------------------ arguments

        public bool TryConvert(MethodInfo method, ParameterInfo parameter, JsonElement value, out object? converted)
        {
            converted = null;
            var type = parameter.ParameterType;
            var target = Nullable.GetUnderlyingType(type) ?? type;
            if (value.ValueKind == JsonValueKind.Null || value.ValueKind == JsonValueKind.Undefined)
            {
                if (target == typeof(JsonElement)) return false; // null is a value of it
                // Refused here: the Reflector's conversion would refuse it too, with a message about its own types.
                if (type.IsValueType && target == type) converted = Null(parameter);
                return true;
            }
            if (target == typeof(JsonElement) || typeof(JsonNode).IsAssignableFrom(target)) return false; // the JSON itself
            if (target == typeof(string))
            {
                converted = RqlText.TextOrRaw(value);
                return true;
            }
            if (target == typeof(JsonDocument))
            {
                converted = JsonDocument.Parse(value.GetRawText());
                return true;
            }
            converted = Convert(parameter, value);
            return true;
        }

        private object? Convert(ParameterInfo parameter, JsonElement value)
        {
            var type = parameter.ParameterType;
            // A buffer of characters holds the text as it is.
            var buffer = Scalars.IsText(Nullable.GetUnderlyingType(type) ?? type);
            object? result = null;
            string? error = null, expected = null;
            Host.Run(Host.IsPlainArgument(type, buffer ? default : value), engine =>
            {
                var ok = buffer ? engine.TryConvertValue(RqlText.TextOrRaw(value), type, out result, out error) : Host.TryEvaluate(engine, value, type, out result, out error);
                expected = ok ? null : Host.TypeText(engine, type);
                return true;
            });
            if (expected == null) return result;
            var name = NameInRef(RqlText.TextOrRaw(value));
            throw Refused(parameter, name == null ? error : error + Host.RefByNameHint(name), expected);
        }

        // Null for a struct: a value only where its JSON converter or its adapter takes it.
        private object? Null(ParameterInfo parameter)
        {
            object? result = null;
            string? expected = null;
            Host.Run(Host.IsPlainArgument(parameter.ParameterType, default), engine =>
            {
                expected = engine.TryConvertValue(null, parameter.ParameterType, out result, out _) ? null : Host.TypeText(engine, parameter.ParameterType);
                return true;
            });
            return expected == null ? result : throw Refused(parameter, "null is not allowed", expected);
        }

        private ArgumentException Refused(ParameterInfo parameter, string? reason, string expected) =>
            new ArgumentException($"'{parameter.Name}': {Host.Refusal(reason, expected)}");

        // ref("Spawner") / ref('Spawner'): a name where ref() takes a $ref (Type#id / Type@handle). Group 2 is the name.
        private static readonly Regex RefByName = new Regex(@"\bref\(\s*([""'])([^""'#@]+)\1\s*\)");

        /// <summary>The name in the first <c>ref("Name")</c> of <paramref name="text"/> that holds no <c>#</c> / <c>@</c>; null when there is none.</summary>
        internal static string? NameInRef(string? text) =>
            text != null && RefByName.Match(text) is var m && m.Success ? m.Groups[2].Value : null;

        // ------------------------------------------------------------ results

        // A host may show a value that no method returned: it has no method.
        public virtual ResponseCallTool? Result(MethodInfo method, object? value)
        {
            switch (value)
            {
                case null:
                    return null;
                case ResponseCallTool response:
                    if (response.StructuredContent == null) return null;
                    var data = response.StructuredContent;
                    var node = data is JsonObject o && o.Count == 1 && o.ContainsKey(JsonSchema.Result) ? o[JsonSchema.Result] : data;
                    response.StructuredContent = null;
                    // The rendered data replaces only the JSON copy of that data; every other block the tool returned (an
                    // image, audio, a resource, a caption) still reaches the agent, as it does without the binding.
                    var content = new List<ContentBlock> { new ContentBlock { Type = Common.Consts.ContentType.Text, Text = _compact.Render(node) } };
                    if (response.Content != null)
                        content.AddRange(response.Content.Where(c => !Host.IsDataBlock(c, data)));
                    response.Content = content;
                    return response;
                case string s:
                    return ResponseCallTool.Success(s);
                case object buffer when Scalars.IsText(buffer.GetType()):
                    return ResponseCallTool.Success(buffer.ToString()!);
                default:
                    // A value RQL could not present is reported as an error, not as success with error text.
                    return TryPresent(value, Returned(method), out var text) ? ResponseCallTool.Success(text) : ResponseCallTool.Error(text);
            }
        }

        // What a method gives the agent: the value a task has, not the task.
        private static Type? Returned(MethodInfo? method)
        {
            for (var type = method?.ReturnType; type != null; type = type.BaseType)
                if (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Task<>) || type.GetGenericTypeDefinition() == typeof(ValueTask<>))) return type.GetGenericArguments()[0];
            return method?.ReturnType;
        }

        /// <summary>
        /// A returned value as the agent text of its result (a string as it is), e.g. to bound it before returning it; false
        /// when RQL cannot present the value (the text is then the error).
        /// </summary>
        public bool TryPresent(object? value, out string text) => TryPresent(value, null, out text);

        /// <summary>
        /// As <see cref="TryPresent(object, out string)"/> for a value of a method that returns <paramref name="declared"/>: one of another
        /// type names its type where that is data, so that it can be given back.
        /// </summary>
        public bool TryPresent(object? value, Type? declared, out string text)
        {
            if (value == null) { text = "null"; return true; }
            if (value is string s) { text = s; return true; }
            if (Scalars.IsText(value.GetType())) { text = value.ToString()!; return true; } // whole, as a string
            var ok = false;
            var shown = "";
            Host.Run(Host.IsPlainResult(value), engine =>
            {
                var presented = engine.Present(value, declared);
                // The value itself could not be shown: one part of a value that could not is an error cell of it.
                ok = presented.Ok && !(presented.Items is { Count: 1 } only && !IsList(engine.Types.Info(value.GetType())) && only[0] is JsonObject { Count: 1 } cell && cell.ContainsKey("$error") && presented.CellErrors.Count > 0);
                // One object (not a list) reads as the object itself, without a "1 result" header.
                shown = presented.Ok && !IsList(engine.Types.Info(value.GetType())) && presented.Items is { Count: 1 } one
                    ? AgentFormat.Cell(one[0]) + Shortened(presented)
                    : Show(presented);
                foreach (var note in presented.CellErrors) shown += "\nnote: error cell " + note;
                return ok && presented.CellErrors.Count == 0 && presented.Diagnostics.All(d => d.Code != "getter-threw"); // else once more on the main thread
            });
            text = shown;
            return ok;
        }

        // Also a memory and a JSON array, which are shown by their elements.
        private static bool IsList(global::Rql.Execution.TypeInfo info) => info.Kind == TypeKind.List || (info.IsJsonValue && info.Kind != TypeKind.Map) || info.MemoryElementType != null;

        /// <summary>
        /// A presented value as text: a list of flat objects as rows ("2 results / name|count / a|1 …", like rql-query
        /// output, keys once instead of on every line); anything else in RQL's agent format.
        /// </summary>
        public string Show(QueryResult r)
        {
            // One column would read like a list of plain values: keep the "{k:v}" item lines then.
            if (!r.Ok || !(r.Items is { } items) || !(CompactText.FlatColumns(items, v => v != null) is { Count: > 1 } columns))
                return AgentFormat.Render(r, OutputFormat.Table);
            var compact = _compact;
            var sb = new StringBuilder();
            sb.Append(items.Count).Append(" results");
            if (r.Total is long total && total > items.Count) sb.Append(" (of ").Append(total).Append(')');
            // The type all of them have (the method says another one), once.
            if (columns.Count > 2 && items[0]!["$type"]?.ToString() is string type && items.All(i => i!["$type"]?.ToString() == type))
            {
                sb.Append(" of $type ").Append(AgentFormat.NestedText(type));
                columns.Remove("$type");
            }
            sb.Append('\n').Append(string.Join("|", columns));
            foreach (var row in items.Cast<JsonObject>())
                sb.Append('\n').Append(string.Join("|", columns.Select(c => row.TryGetPropertyValue(c, out var v) ? compact.RowCell(v) : "")));
            return sb.Append(Shortened(r)).ToString();
        }

        // Values that were shortened: where, and how to read the rest. (Items left out are counted in the first line.)
        private static string Shortened(QueryResult r) => string.Concat(r.Diagnostics.Where(d => d.Code == "output-truncated" && d.Message.StartsWith("a value is limited", StringComparison.Ordinal))
            .Select(d => "\nwarning " + d.Code + ": " + d.Message + (d.Hint == null ? "" : " — hint: " + d.Hint)));
    }
}
