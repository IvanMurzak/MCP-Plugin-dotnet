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
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using global::Rql;
using global::Rql.Execution;
using global::Rql.Parsing;
using TypeInfo = global::Rql.Execution.TypeInfo;

namespace com.IvanMurzak.McpPlugin.Rql
{
    // The conversions of a host, shared by the tool binding and the JSON converter.
    public abstract partial class RqlHost
    {
        private const string MissingValue = "the value is missing"; // RqlEngine.TryEvaluateValue: an expression of nothing

        private readonly ConditionalWeakTable<TypeInfo, Members> _members = new ConditionalWeakTable<TypeInfo, Members>();
        private ConditionalWeakTable<TypeInfo, Members>.CreateValueCallback? _membersOf;
        private Regex? _referenceCall;

        // ref("…") or the find function at the start of a text, whatever follows.
        private Regex ReferenceCall => _referenceCall ??= new Regex(
            @"^\s*(ref" + (FindFunction == null ? "" : "|" + Regex.Escape(FindFunction)) + @")\s*\(\s*[""']", RegexOptions.CultureInvariant);

        // {key: … or a list of such, whatever follows: text in braces ("{0123…}", "[Managers]/Player") may be a name.
        private static readonly Regex ObjectLiteral = new Regex(@"^\s*(\[\s*)*\{\s*(""(\\.|[^""\\])*""|'(\\.|[^'\\])*'|\$?[A-Za-z_][\w\-]*)\s*:", RegexOptions.CultureInvariant);

        private Func<JsonSerializerOptions?>? _jsonOptions;
        private Action<Type, string>? _typeWarning;

        /// <summary><see cref="Engine"/> with this host's <see cref="JsonOptions"/> and <see cref="Logger"/>, where it has none of its own.</summary>
        internal RqlEngine EngineNow => _lastEngine = Set(Engine);

        internal RqlEngine EngineForPlainValuesNow => Set(EngineForPlainValues);

        private RqlEngine Set(RqlEngine engine)
        {
            // The engine's own answers stay; those of another host (an engine outlives a rebuilt plugin) do not.
            if (engine.JsonOptions?.Target is var options && options != this && (options is RqlHost || engine.JsonOptions == null)) engine.JsonOptions = _jsonOptions ??= GiveJsonOptions;
            if (Logger != null && engine.TypeWarning?.Target is var warning && warning != this && (warning is RqlHost || engine.TypeWarning == null)) engine.TypeWarning = _typeWarning ??= Warn;
            return engine;
        }

        private JsonSerializerOptions? GiveJsonOptions() => JsonOptions;

        private void Warn(Type type, string text) => Logger?.LogWarning("{text}", text);

        /// <summary>The value of <paramref name="type"/> that the agent's JSON stands for, or the reason it is none.</summary>
        internal bool TryEvaluate(RqlEngine engine, JsonElement value, Type type, out object? result, out string? error)
        {
            // A JSON string carries RQL text ("3", "Front", "{a: 1}", "ref(\"Node3D#12\")"); other JSON is RQL already.
            if (value.ValueKind == JsonValueKind.String) return TryEvaluateText(engine, RqlText.Text(value), type, out result, out error);
            var text = RqlText.Of(value.GetRawText());
            var target = Nullable.GetUnderlyingType(type) ?? type;
            // Digits no double holds keep their value as text.
            if (value.ValueKind == JsonValueKind.Number && Scalars.IsWide(target) && ConvertValue(engine, text, type, out result, out error)) return true;
            // A converter gets the JSON as it is, with every digit. An object as a result shows it ({"$ref": "Node3D#12", "name": …}) is that object (RQL).
            if (!IsRefObject(value, type) && ReadsJson(engine, target)) return ConvertValue(engine, value, type, out result, out error);
            return Evaluate(engine, text, type, out result, out error);
        }

        // What the host's code throws is thrown: it is no refusal, so no other reading of the value is tried, and on the main thread it may not throw.
        internal static bool Evaluate(RqlEngine engine, string text, Type type, out object? result, out string? error)
        {
            var ok = engine.TryEvaluateValue(text, type, out result, out error, out var thrown);
            if (thrown != null) ExceptionDispatchInfo.Capture(thrown).Throw();
            return ok;
        }

        internal static bool ConvertValue(RqlEngine engine, object? value, Type type, out object? result, out string? error)
        {
            var ok = engine.TryConvertValue(value, type, out result, out error, out var thrown);
            if (thrown != null) ExceptionDispatchInfo.Capture(thrown).Throw();
            return ok;
        }

        private static readonly Regex TooDeep = new Regex("deeper than [0-9]+ levels|nested too deep", RegexOptions.CultureInvariant);

        /// <summary>Brackets or calls on one another as deep as no expression may be: a hostile text, unlike a line of dashes or a path.</summary>
        private static bool IsNested(string text)
        {
            int open = 0, calls = 0;
            var quote = '\0';
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (quote != '\0')
                {
                    if (c == '\\') i++;
                    else if (c == quote) quote = '\0';
                    continue;
                }
                if (c == '"' || c == '\'') quote = c;
                else if (c == '(' || c == '[' || c == '{') open++;
                else if (c == ')' || c == ']' || c == '}')
                {
                    if (open > 0) open--;
                    if (i + 1 < text.Length && text[i + 1] == '.') calls++;
                }
                if (open >= RqlParser.MaxNesting || calls >= Expr.MaxDepth - 1) return true;
            }
            return false;
        }

        private bool IsRefObject(JsonElement json, Type type)
        {
            if (json.ValueKind != JsonValueKind.Object || !AcceptsRefObject(Nullable.GetUnderlyingType(type) ?? type)) return false;
            try { return json.TryGetProperty("$ref", out var reference) && reference.ValueKind == JsonValueKind.String; }
            catch (InvalidOperationException) { return false; } // another key with half a surrogate pair
        }

        private bool TryEvaluateText(RqlEngine engine, string text, Type type, out object? result, out string? error)
        {
            if (TakesText(engine, type, text))
            {
                // "2020-01-02" would be a subtraction: the text itself first, then what it says as an expression ("36.6" for a number).
                if (ConvertValue(engine, Scalars.IsWide(Nullable.GetUnderlyingType(type) ?? type) ? text.Trim() : text, type, out result, out error)) return true;
                if (Evaluate(engine, text, type, out result, out var why)) return true;
                // A call that failed says more than that its text is none.
                if (text.IndexOf('(') >= 0 && IsExpression(text) && why?.StartsWith(engine.Types.Info(Nullable.GetUnderlyingType(type) ?? type).JsonConverterName + " (", StringComparison.Ordinal) == false) error = why;
                return false;
            }
            var target = Nullable.GetUnderlyingType(type) ?? type;
            // A text on its own is shown as it is: where any value is taken, "12-3" is no subtraction.
            if (target == typeof(object) && Parsed(text) is OpExpr { Op: not "neg" }) return Evaluate(engine, RqlText.Quote(text), type, out result, out error);
            if (Evaluate(engine, text, type, out result, out error)) return true; // the declared type: "null" is a value of a Vector3?
            if (error?.EndsWith(RqlEngine.DestroyedValue, StringComparison.Ordinal) == true) return false;
            if (error != null && TooDeep.IsMatch(error) && IsNested(text)) return false; // no name either
            // A reference that did not resolve is an error, never a name or a path; so is what a result shows of another value.
            if (ReferenceCall.IsMatch(text) || IsReference(engine, text, target) || IsValue(engine, text, target, ref error)) return false;
            // Not an expression (e.g. "Root/Lamp" reads as a division): the text itself is the value.
            if (Evaluate(engine, RqlText.Quote(text), type, out result, out var textError)) return true;
            if (ExplainsPlainText && !IsLiteral(text) && (error == MissingValue || !IsExpression(text))) error = textError;
            return false;
        }

        // Types whose text means what their own code (a JSON converter) or their digits say; a literal or a reference in the text is still one.
        private bool TakesText(RqlEngine engine, Type type, string text)
        {
            var target = Nullable.GetUnderlyingType(type) ?? type;
            if (!Scalars.IsWide(target) && !ReadsJson(engine, target)) return false;
            var start = text.TrimStart();
            return start.Length > 0 && start[0] != '{' && start[0] != '[' && start[0] != '"' && start[0] != '\'' && start.TrimEnd() != "null" && !ReferenceCall.IsMatch(text);
        }

        // An enum's names are RQL's too, and an adapter of values takes RQL values.
        private static bool ReadsJson(RqlEngine engine, Type target) => !target.IsEnum && engine.Types.Info(target).JsonConverterName != null && !HasAdapters(engine, target);

        private static bool IsLiteral(string text)
        {
            var literal = text.TrimStart();
            return literal.Length > 0 && (literal[0] == '{' || literal[0] == '[');
        }

        private static bool IsExpression(string text) => Parsed(text) != null;

        private static Expr? Parsed(string text)
        {
            try { return RqlParser.ParseValue(text); }
            catch (Exception) { return null; }
        }

        // Where an object may be the value: a Uri or a class with its own text form may be "Page#1(x)".
        private bool IsReference(RqlEngine engine, string text, Type target) =>
            !TypeModel.IsScalarType(target) && (IsEngineObject(target) || !ReadsJson(engine, target)) && engine.IsReference(text, target);

        // The first line of a list of results, what was left out.
        private static readonly Regex Results = new Regex(@"^\s*([0-9]+ results?( \(of [0-9]+\))?( of \$type [^\n]+)?|[0-9]+ of ([0-9]+|an unknown total) \(truncated[^\n]*)\r?\n", RegexOptions.CultureInvariant);
        private static readonly Regex Marker = new Regex(@"^\s*…\s*$|…\+([0-9]+|\?)\s*$", RegexOptions.CultureInvariant);
        private static readonly Regex LastMarker = new Regex(@"(?:[\[{,:]\s*…|…\+([0-9]+|\?))[\]}\s]*$", RegexOptions.CultureInvariant);
        private static readonly Regex PartMarker = new Regex(@"[\[{,:]\s*…\s*[,\]}]", RegexOptions.CultureInvariant);
        private static readonly Regex QuotedRef = new Regex(@"\bref\s*\(\s*[""']", RegexOptions.CultureInvariant);
        private static readonly Regex Failed = new Regex(@"^\s*error\([a-z]+(-[a-z]+)+\)\s*$", RegexOptions.CultureInvariant);

        /// <summary>Whether a text that is no value of the type is what results show of another one, of several, of an error or of what was left out: no name, no path.</summary>
        private bool IsValue(RqlEngine engine, string text, Type target, ref string? error)
        {
            if (TypeModel.IsScalarType(target)) return false;
            var parsed = Parsed(text);
            if (target == typeof(object)) // any other text is one
            {
                if (parsed != null) return Refers(parsed, inValue: false, known: call => QuotedRef.IsMatch(text) || (call.Args.Count == 1 && call.Args[0] is LitExpr { Value: string id } && engine.IsReference(id, typeof(object))));
                if (!IsCut(text) && !(ObjectLiteral.IsMatch(text) && PartMarker.IsMatch(text))) return false;
                error = Shortened;
                return true;
            }
            switch (parsed)
            {
                case ObjectExpr _: return true;
                // "[Managers]", "[[Managers]]", "[Level-1]" and "[1]" may be names; "[]", "[a,b]", "[\"a\"]" and "[Node3D#1]" are lists.
                case ListExpr list: return list.Items.Count != 1 || !IsName(list.Items[0]);
                // As written: "Enemy#2", which is read as a reference too, may be a name (RqlEngine.IsReference).
                case CallExpr { On: null, Name: "ref", Args: { Count: 1 } args } when args[0] is LitExpr && !ReferenceText.TryParse(text, out _, out var _): return true;
                case LitExpr { Value: string _ }: return true;
            }
            if (ObjectLiteral.IsMatch(text) || Failed.IsMatch(text)) return true;
            if (!Results.IsMatch(text) && !Marker.IsMatch(text) && !IsCut(text)) return false;
            error = Shortened;
            return true;
        }

        private const string Shortened = "the text of a result that was shortened or has several values is no value: give one whole value";

        // What is alone in brackets: a word, a number, words that read as an operation.
        private bool IsName(Expr e) => e is PathExpr { On: null } || e is LitExpr { Value: not string } || (e is OpExpr && !Refers(e, inValue: true))
            || (e is ListExpr { Items: { Count: 1 } inner } && !(inner[0] is LitExpr) && IsName(inner[0]));

        /// <summary>A list or object that ends in what was left out; "[UI] Loading…" is a name.</summary>
        private static bool IsCut(string text)
        {
            var start = text.TrimStart();
            if (start.Length == 0 || (start[0] != '[' && start[0] != '{') || !(LastMarker.Match(text) is { Success: true } marker)) return false;
            int open = 0;
            var quoted = false;
            for (int i = 0; i <= marker.Index; i++)
            {
                if (quoted && text[i] == '\\') i++;
                else if (text[i] == '"') quoted = !quoted;
                else if (!quoted && (text[i] == '[' || text[i] == '{')) open++;
                else if (!quoted && (text[i] == ']' || text[i] == '}')) open--;
            }
            return open > 0;
        }

        /// <summary>Whether an expression names objects, types or what failed. "Issue#12(fix)", which reads as a call to ref, may be a text.</summary>
        /// <param name="known">Whether a call to ref is a reference; null: each is.</param>
        private bool Refers(Expr? e, bool inValue, Func<CallExpr, bool>? known = null)
        {
            bool Any(IEnumerable<Expr> parts, bool inside) => parts.Any(p => Refers(p, inside, known));
            switch (e)
            {
                case CallExpr call:
                    return (call.On == null && call.Name == "ref" && (known == null || known(call))) || (call.On == null && call.Name == "error" && inValue)
                        || IsFind(call) || Refers(call.On, inValue, known) || Any(call.Args, inValue);
                case PathExpr path: return Refers(path.On, inValue, known);
                case OpExpr op: return Any(op.Args, inValue);
                case ListExpr list: return Any(list.Items, true);
                case ObjectExpr o: return o.Entries.Any(kv => kv.Key == "$ref" || kv.Key == "$type") || Any(o.Entries.Select(kv => kv.Value), true);
                default: return false;
            }
        }

        private bool IsFind(CallExpr call) => FindFunction != null
            && (call.On is PathExpr { On: null } path ? string.Join(".", path.Segments.Select(s => s.Name)) + "." + call.Name : call.On == null ? call.Name : "") == FindFunction;

        /// <summary>One type as the agent sees it in a tool's schema (for error messages).</summary>
        internal string TypeText(RqlEngine engine, Type type)
        {
            var writer = new TypeWriter(this, engine);
            var inline = writer.Ref(type);
            var block = writer.Block();
            var name = writer.Resolve(inline);
            return block.Split('\n').Skip(1).FirstOrDefault(l => l.StartsWith(name + " ", StringComparison.Ordinal)) ?? name;
        }

        // ------------------------------------------------------------ JSON

        /// <summary>The value of <paramref name="type"/> that <paramref name="json"/> stands for, converted as a tool argument is.</summary>
        internal object? FromJson(JsonElement json, Type type)
        {
            var target = Nullable.GetUnderlyingType(type) ?? type;
            if (json.ValueKind == JsonValueKind.Null)
            {
                if (!type.IsValueType || target != type) return null;
                if (IsPlainValue(target)) throw new JsonException($"null is not allowed for a {type.Name}");
                // Else its adapter is asked.
            }

            if (IsPlainValue(target) && IsPlainJson(json) && !IsRefObject(json, target))
            {
                // What may only be read on the main thread the first time (the names of an enum in an editor): again there.
                try { return TryFromJson(EngineForPlainValuesNow, json, type, target, out var result, out var refusal) ? result : throw new JsonException(refusal); }
                catch (Exception e) when (!(e is OutOfMemoryException || e is JsonException)) { }
            }
            return FromJsonOnMainThread(json.Clone(), type, target); // its own copy: the caller may dispose the document
        }

        // Its own method: the closure is not allocated per plain value.
        private object? FromJsonOnMainThread(JsonElement json, Type type, Type target)
        {
            object? result = null;
            string? refusal = null;
            RunOnMainThread(() =>
            {
                var engine = EngineNow;
                try { TryFromJson(engine, json, type, target, out result, out refusal); }
                catch (Exception e) when (!(e is OutOfMemoryException)) { refusal = RefusalOf(engine, e.GetBaseException().Message, target); }
            });
            return refusal == null ? result : throw new JsonException(refusal);
        }

        private bool TryFromJson(RqlEngine engine, JsonElement json, Type type, Type target, out object? result, out string? refusal)
        {
            string? error;
            var ok = TryEvaluate(engine, json, type, out result, out error) || TryNumberAsText(engine, json, type, target, out result)
                || (TryFiniteForm(engine, json, target, out var finite) && Evaluate(engine, finite, type, out result, out error));
            refusal = ok ? null : RefusalOf(engine, error, target);
            return ok;
        }

        // A prompt's text is made JSON first: a number or bool may be the text of a name.
        private bool TryNumberAsText(RqlEngine engine, JsonElement json, Type type, Type target, out object? result)
        {
            result = null;
            return (json.ValueKind == JsonValueKind.Number || json.ValueKind == JsonValueKind.True || json.ValueKind == JsonValueKind.False)
                && AcceptsNumberAsText(target) && TryEvaluateText(engine, json.GetRawText(), type, out result, out _);
        }

        /// <summary><see cref="JsonMembers"/>, kept as long as the engine's type model is.</summary>
        internal IReadOnlyList<KeyValuePair<string, MemberAccessor>>? MembersOf(TypeInfo info) => _members.GetValue(info, _membersOf ??= NewMembers).Value;

        private Members NewMembers(TypeInfo info) => new Members(IsEngineObject(info.Type) ? null : JsonMembers(info));

        private sealed class Members
        {
            public Members(IReadOnlyList<KeyValuePair<string, MemberAccessor>>? value) { Value = value; }
            public readonly IReadOnlyList<KeyValuePair<string, MemberAccessor>>? Value;
        }

        private string RefusalOf(RqlEngine engine, string? reason, Type target) =>
            Refusal(reason, ExpectedJson(engine.Types.Info(target)) ?? TypeText(engine, target));

        // NaN and the infinities as JsonMembers are written ("NaN"), as RQL numbers (it has no literal for them); false = none.
        // Tried after the text as it is: a text member may be "NaN" as well.
        private bool TryFiniteForm(RqlEngine engine, JsonElement json, Type target, out string text)
        {
            text = "";
            if ((json.ValueKind != JsonValueKind.Object && json.ValueKind != JsonValueKind.Array) || !IsPlainValue(target)
                || MembersOf(engine.Types.Info(target)) == null || !HasNonFinite(json)) return false;
            text = RqlText.Of(json.GetRawText()).Replace("\"NaN\"", "(1e300 * 1e300 - 1e300 * 1e300)").Replace("\"-Infinity\"", "(-1e300 * 1e300)").Replace("\"Infinity\"", "(1e300 * 1e300)");
            return true;
        }

        private static bool HasNonFinite(JsonElement json)
        {
            if (json.ValueKind == JsonValueKind.String) return json.ValueEquals("NaN") || json.ValueEquals("Infinity") || json.ValueEquals("-Infinity");
            if (json.ValueKind == JsonValueKind.Array)
                foreach (var item in json.EnumerateArray()) if (HasNonFinite(item)) return true;
            if (json.ValueKind == JsonValueKind.Object)
                foreach (var property in json.EnumerateObject()) if (HasNonFinite(property.Value)) return true;
            return false;
        }

        /// <summary>The JSON of <paramref name="value"/> as a query result shows it: "(1, 2, 3)", {"$ref": "Node3D#12", "name": …}, a list.</summary>
        internal static JsonNode? PresentJson(RqlEngine engine, object value)
        {
            var presented = engine.Present(value, expand: 0); // an object is its reference (whole values write its members)
            if (!presented.Ok) throw new JsonException(AgentFormat.Render(presented, OutputFormat.Table));
            if (presented.HasValue) return presented.Value;
            if (engine.Types.Info(value.GetType()).Kind != TypeKind.List) return presented.Items?.FirstOrDefault();
            var list = new JsonArray(presented.Items!.ToArray());
            if (presented.Total > list.Count) list.Add("…+" + (presented.Total - list.Count)); // as RQL marks a shortened nested list
            return list;
        }
    }
}
