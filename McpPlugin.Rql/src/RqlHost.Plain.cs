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
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using com.IvanMurzak.ReflectorNet.Utils;
using global::Rql;
using global::Rql.Execution;
using TypeInfo = global::Rql.Execution.TypeInfo;

namespace com.IvanMurzak.McpPlugin.Rql
{
    // What needs no main thread: a tool that takes and gives such values works while the main thread hangs, and waits for no frame.
    public abstract partial class RqlHost
    {
        private volatile RqlEngine? _lastEngine;
        private bool? _hasPlainEngine;

        // The engine is read off the main thread only when the host says how, or when it was read there before.
        private bool HasPlainEngine => _lastEngine != null
            || (_hasPlainEngine ??= GetType().GetProperty(nameof(EngineForPlainValues), BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetMethod?.DeclaringType != typeof(RqlHost)) == true;

        /// <summary>
        /// Runs <paramref name="action"/> with the engine: on the calling thread when <paramref name="plain"/>, unless it fails there (something
        /// may only be read on the main thread, such as an enum's names the first time), which it says by an exception or by answering false;
        /// else on the main thread.
        /// </summary>
        internal void Run(bool plain, Func<RqlEngine, bool> action)
        {
            if (plain)
            {
                try
                {
                    if (action(EngineForPlainValuesNow)) return;
                }
                catch (Exception e) when (!(e is OutOfMemoryException)) { }
            }
            RunOnMainThread(() => action(EngineNow));
        }

        // ------------------------------------------------------------ arguments

        /// <summary>Whether <paramref name="json"/> given for <paramref name="type"/> (default: null) is converted on the calling thread.</summary>
        internal bool IsPlainArgument(Type type, JsonElement json)
        {
            try
            {
                if (!HasPlainEngine || IsRefObject(json, type)) return false;
                var value = ValueType(type);
                if (!IsPlainValue(value) && !IsPlainScalar(EngineForPlainValuesNow, value, json)) return false;
                if (value != (Nullable.GetUnderlyingType(type) ?? type) && HasAdapters(EngineForPlainValuesNow, type)) return false; // the list's
                return json.ValueKind != JsonValueKind.String || IsPlainText(RqlText.Text(json)) || (IsPlainValue(value) && IsPlainJson(json));
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { return false; }
        }

        // The type itself, that of a Nullable's value or of a list's elements.
        private static Type ValueType(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type.IsArray) type = type.GetElementType()!;
            else if (type.IsGenericType && type.GetGenericArguments() is { Length: 1 } items && typeof(IEnumerable).IsAssignableFrom(type) && type.Namespace == "System.Collections.Generic") type = items[0];
            return Nullable.GetUnderlyingType(type) ?? type;
        }

        // Whose code runs for a value: an adapter that only configures members (of every type, in Unity) says nothing of it.
        private static bool HasAdapters(RqlEngine engine, Type type) => engine.Types.Info(type).ValueAdapters.Count > 0;

        /// <summary>Numbers, bools, texts, enums, dates, ids …, unless code of the author or the host converts them (it may read the scene).</summary>
        /// <param name="argument">What is given for it; null: it is shown, which asks for no names and no text forms (type display names are asked wherever a type is described).</param>
        private static bool IsPlainScalar(RqlEngine engine, Type type, JsonElement? argument = null)
        {
            if (!TypeModel.IsScalarType(type) && !Scalars.IsText(type)) return false;
            if (HasAdapters(engine, type)) return false;
            if (type.IsPrimitive || type == typeof(string) || type == typeof(decimal)) return true;
            if (HasConverter(type)) return false;
            // The host's names of entries (for a text, not for a number) and its text forms (of dates and ids) are asked on the main thread.
            return argument == null || (type.IsEnum ? engine.EnumAliases == null || argument.Value.ValueKind == JsonValueKind.Number : engine.Mutations.CoerceText == null);
        }

        // Of any copy of System.Text.Json or Newtonsoft.Json, on the type or one it is written as.
        private static bool HasConverter(Type type)
        {
            for (var t = type; t != null && t != typeof(object); t = t.BaseType)
                if (Marked(t)) return true;
            return type.GetInterfaces().Any(Marked);

            static bool Marked(Type t) => LoadedAttributes.Data(t).Any(a => IsConverter(a.type));
            static bool IsConverter(Type? a)
            {
                for (; a != null; a = a.BaseType) if (a.Name == "JsonConverterAttribute") return true;
                return false;
            }
        }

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

        /// <summary>
        /// Whether a returned value is plain data, which no code of the engine or the game is run to show: scalars, the base library's
        /// collections of them, and objects that only hold such values (fields and auto-properties, read by no adapter, no identity, no adapter of values, no converter).
        /// </summary>
        internal bool IsPlainResult(object? value)
        {
            try { return HasPlainEngine && new PlainWalk(this, EngineForPlainValuesNow).IsPlain(value, 0); }
            catch (Exception e) when (!(e is OutOfMemoryException)) { return false; }
        }

        private enum Shape { Other, Scalar, List, Map, Data }

        // Per type of an engine's model, so it goes with that.
        // The value is a number, not a Shape: a value of such a table keeps its type's assembly as long as the key lives.
        private readonly ConditionalWeakTable<TypeInfo, object> _shapes = new ConditionalWeakTable<TypeInfo, object>();

        private Shape ShapeOf(RqlEngine engine, Type type) => (Shape)(int)_shapes.GetValue(engine.Types.Info(type), info => (int)FindShape(engine, info));

        private Shape FindShape(RqlEngine engine, TypeInfo info)
        {
            var type = info.Type;
            if (IsPlainValue(type) || IsPlainScalar(engine, type) || info.IsJsonValue) return Shape.Scalar;
            if (IsEngineObject(type) || HasAdapters(engine, type) || HasConverter(type)) return Shape.Other;
            if (info.ImplicitMembers.Any(m => m.HasHostGetter) || info.DisplayMember?.HasHostGetter == true) return Shape.Other; // also of a collection that the host shows as an object
            if (type.IsArray) return type.GetArrayRank() == 1 ? Shape.List : Shape.Other;
            if (type.IsGenericType && type.GetGenericTypeDefinition() is var g && typeof(IEnumerable).IsAssignableFrom(type))
                return g == typeof(List<>) || g == typeof(HashSet<>) ? Shape.List : g == typeof(Dictionary<,>) ? Shape.Map : Shape.Other;
            // The host's liveness hook is asked about objects: on the main thread.
            return (info.IsObject || info.IsStruct) && info.IdMember == null && (info.IsStruct || engine.IsAlive == null) && HoldsOnlyData(type) ? Shape.Data : Shape.Other;
        }

        /// <summary>Whether reading any member of a type runs no code of its author: fields, auto-properties, the base library's tuples and pairs.</summary>
        private static bool HoldsOnlyData(Type type)
        {
            if (type.Assembly == typeof(object).Assembly)
                return type.IsGenericType && (type.FullName!.StartsWith("System.ValueTuple`", StringComparison.Ordinal) || type.FullName.StartsWith("System.Tuple`", StringComparison.Ordinal) || type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>));
            var anonymous = type.Name.StartsWith("<>f__AnonymousType", StringComparison.Ordinal) || type.Name.StartsWith("VB$AnonymousType", StringComparison.Ordinal);
            return anonymous || type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .All(p => p.GetMethod == null || p.GetIndexParameters().Length > 0 || LoadedAttributes.Has<CompilerGeneratedAttribute>(p.GetMethod, inherit: false));
        }

        private sealed class PlainWalk
        {
            private readonly RqlHost _host;
            private readonly RqlEngine _engine;
            private int _left = 2_000;

            public PlainWalk(RqlHost host, RqlEngine engine)
            {
                _host = host;
                _engine = engine;
            }

            public bool IsPlain(object? value, int depth)
            {
                if (value == null) return true;
                var type = value.GetType();
                var shape = _host.ShapeOf(_engine, type);
                if (shape == Shape.Scalar) return true;
                if (shape == Shape.Other || depth > 32 || --_left < 0) return false;
                switch (shape)
                {
                    case Shape.List:
                        // Decided by the type of the elements where that is all they can be.
                        var element = type.IsArray ? type.GetElementType()! : type.GetGenericArguments()[0];
                        if ((element.IsSealed || element.IsValueType) && _host.ShapeOf(_engine, Nullable.GetUnderlyingType(element) ?? element) == Shape.Scalar) return true;
                        foreach (var item in (IEnumerable)value)
                            if (--_left < 0 || !IsPlain(item, depth + 1)) return false;
                        return true;
                    case Shape.Map:
                        foreach (DictionaryEntry entry in (IDictionary)value)
                            if (--_left < 0 || _host.ShapeOf(_engine, entry.Key.GetType()) != Shape.Scalar || !IsPlain(entry.Value, depth + 1)) return false;
                        return true;
                    default:
                        foreach (var member in _engine.Types.Info(type).ImplicitMembers)
                            if (member.JsonConverterName != null || !IsPlain(member.StoredGetter(value), depth + 1)) return false;
                        return true;
                }
            }
        }
    }
}
