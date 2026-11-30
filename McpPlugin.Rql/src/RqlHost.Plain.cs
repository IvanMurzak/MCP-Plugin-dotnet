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
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using global::Rql;
using global::Rql.Execution;

namespace com.IvanMurzak.McpPlugin.Rql
{
    // What needs no main thread: a tool that takes and gives such values works while the main thread hangs, and waits for no frame.
    public abstract partial class RqlHost
    {
        /// <summary>
        /// Runs <paramref name="action"/> with the engine: on the calling thread when <paramref name="plain"/>, unless it fails there
        /// (something may only be read on the main thread, such as an enum's names the first time), else on the main thread.
        /// </summary>
        internal void Run(bool plain, Action<RqlEngine> action)
        {
            if (plain)
            {
                try
                {
                    action(EngineForPlainValuesNow);
                    return;
                }
                catch (Exception e) when (!(e is OutOfMemoryException)) { }
            }
            RunOnMainThread(() => action(EngineNow));
        }

        /// <summary>Whether null for <paramref name="type"/> is refused on the calling thread.</summary>
        internal bool IsPlainType(Type type) => ValueType(type) is var value && (IsPlainValue(value) || IsPlainScalar(value));

        /// <summary>Whether <paramref name="json"/> given for <paramref name="type"/> is converted on the calling thread.</summary>
        internal bool IsPlainArgument(Type type, JsonElement json)
        {
            var value = ValueType(type);
            if (IsPlainValue(value)) return IsPlainJson(json) || (json.ValueKind == JsonValueKind.String && IsPlainText(RqlText.Text(json)));
            return IsPlainScalar(value) && (json.ValueKind != JsonValueKind.String || IsPlainText(RqlText.Text(json)));
        }

        // The type itself, that of a Nullable's value or of a list's elements.
        private static Type ValueType(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type.IsArray) type = type.GetElementType()!;
            else if (type.IsGenericType && type.GetGenericArguments() is { Length: 1 } items && typeof(IEnumerable).IsAssignableFrom(type) && type.Namespace == "System.Collections.Generic") type = items[0];
            return Nullable.GetUnderlyingType(type) ?? type;
        }

        // Numbers, bools, texts, enums, dates, ids … Not one of the author's own code (a JSON converter), which may read the scene.
        private static bool IsPlainScalar(Type type) =>
            (TypeModel.IsScalarType(type) || Scalars.IsText(type)) && !type.IsDefined(typeof(System.Text.Json.Serialization.JsonConverterAttribute), inherit: true);

        /// <summary>Whether a text is no expression that reads anything: a literal, a word, or no expression at all.</summary>
        private static bool IsPlainText(string text)
        {
            Expr e;
            try { e = RqlParser.ParseValue(text); }
            catch (RqlException) { return true; } // the text itself
            return IsPlain(e);
        }

        private static bool IsPlain(Expr e)
        {
            switch (e)
            {
                case LitExpr _: return true;
                case PathExpr p: return p.On == null && p.Segments.Count <= 1; // a word
                case ListExpr l: return l.Items.All(IsPlain);
                case ObjectExpr o: return o.Entries.All(kv => IsPlain(kv.Value));
                case OpExpr o: return o.Args.All(IsPlain); // "Root/Lamp", "2020-01-02"
                default: return false; // a call: ref("…"), the find function
            }
        }

        // ------------------------------------------------------------ results

        private const int MaxPlainValues = 2_000;

        /// <summary>
        /// Whether a returned value is plain data, which no code of the engine or the game is run to show: scalars, the base library's
        /// collections of them, and objects that only hold such values (fields and auto-properties, no identity, no adapter).
        /// </summary>
        internal bool IsPlainResult(object? value)
        {
            var left = MaxPlainValues;
            RqlEngine? engine = null; // read only when a type has to be asked about
            try { return IsPlainResult(ref engine, value, 0, ref left); }
            catch (Exception e) when (!(e is OutOfMemoryException)) { return false; }
        }

        private bool IsPlainResult(ref RqlEngine? engine, object? value, int depth, ref int left)
        {
            if (value == null) return true;
            if (--left < 0 || depth > 32) return false;
            var type = value.GetType();
            if (IsPlainScalar(type) || IsPlainValue(type) || Scalars.IsText(type)) return true;
            switch (value)
            {
                case JsonElement _: return true;
                case Array array when array.Rank == 1: return Elements(ref engine, array, depth, ref left);
                case IDictionary map when type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>):
                    foreach (DictionaryEntry entry in map)
                        if (!IsPlainScalar(entry.Key.GetType()) || !IsPlainResult(ref engine, entry.Value, depth + 1, ref left)) return false;
                    return true;
                case IEnumerable list when type.IsGenericType && type.GetGenericTypeDefinition() is var g && (g == typeof(List<>) || g == typeof(HashSet<>)):
                    return Elements(ref engine, list, depth, ref left);
                case IEnumerable _: return false; // may run anything
            }
            if (IsEngineObject(type) || !HoldsOnlyData(type)) return false;
            var info = (engine ??= EngineForPlainValuesNow).Types.Info(type);
            if (!(info.IsObject || info.IsStruct) || info.IdMember != null || info.Adapters.Count > 0 || info.JsonConverterName != null) return false;
            foreach (var member in info.ImplicitMembers)
                if (member.JsonConverterName != null || !IsPlainResult(ref engine, member.Getter(value), depth + 1, ref left)) return false;
            return true;
        }

        private bool Elements(ref RqlEngine? engine, IEnumerable list, int depth, ref int left)
        {
            foreach (var item in list)
                if (!IsPlainResult(ref engine, item, depth + 1, ref left)) return false;
            return true;
        }

        private static readonly ConcurrentDictionary<Type, bool> DataTypes = new ConcurrentDictionary<Type, bool>();

        /// <summary>Whether reading any member of a type runs no code of its author: fields, auto-properties, the base library's records and pairs.</summary>
        private static bool HoldsOnlyData(Type type) => DataTypes.GetOrAdd(type, t =>
        {
            if (t.Assembly == typeof(object).Assembly)
                return t.IsGenericType && (t.FullName!.StartsWith("System.ValueTuple`", StringComparison.Ordinal) || t.FullName.StartsWith("System.Tuple`", StringComparison.Ordinal) || t.GetGenericTypeDefinition() == typeof(KeyValuePair<,>));
            var compiled = t.IsDefined(typeof(CompilerGeneratedAttribute), false); // an anonymous type
            return t.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .All(p => p.GetMethod == null || p.GetIndexParameters().Length > 0 || compiled || p.GetMethod.IsDefined(typeof(CompilerGeneratedAttribute), false) || p.Name == "EqualityContract");
        });
    }
}
