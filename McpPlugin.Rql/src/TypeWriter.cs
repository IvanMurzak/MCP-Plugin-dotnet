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
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using com.IvanMurzak.ReflectorNet.Utils;
using global::Rql.Execution;
using TypeInfo = global::Rql.Execution.TypeInfo;

namespace com.IvanMurzak.McpPlugin.Rql
{
    /// <summary>Types of one tool as RQL text: inline refs plus a block that describes each named type once.</summary>
    internal sealed class TypeWriter
    {
        private static readonly Regex Placeholders = new Regex("\u0001([0-9]+)\u0002", RegexOptions.CultureInvariant);

        private readonly RqlHost _host;
        private readonly RqlEngine _engine;
        private readonly List<Type> _named = new List<Type>();
        private readonly Dictionary<Type, int> _visited = new Dictionary<Type, int>(); // the depth of the last finished visit
        private readonly List<string> _names = new List<string>(); // of the types named before the block is written

        public TypeWriter(RqlHost host, RqlEngine engine)
        {
            _host = host;
            _engine = engine;
        }

        public string Ref(Type t, int depth = 0)
        {
            t = Nullable.GetUnderlyingType(t) ?? t;
            if (depth > 8) return "any";
            switch (Scalars.Of(t))
            {
                case Scalar.Text: return "string";
                case Scalar.Bool: return "bool";
                case Scalar.Enum: return string.Join("|", Scalars.Names(t, _engine));
                case Scalar.Int: return "int";
                case Scalar.Float: return "float";
            }
            if (t == typeof(object)) return "any";
            if (Scalars.IsWide(t)) return Scalars.IsWideInteger(t) ? "int" : "float";
            var info = _engine.Types.Info(t);
            if (info.Description == null && info.JsonConverterName == null)
            {
                if (info.MemoryElementType is Type item) return "[" + Ref(item, depth + 1) + "]";
                if (info.IsJsonValue && info.Kind != TypeKind.List && info.Kind != TypeKind.Map) return "any";
                if (info.Kind == TypeKind.List && info.ElementType != null) return "[" + Ref(info.ElementType, depth + 1) + "]";
                if (info.Kind == TypeKind.Map && info.ElementType != null) return "{" + Ref(info.KeyType ?? typeof(string), depth + 1) + ": " + Ref(info.ElementType, depth + 1) + "}";
            }
            var index = _named.IndexOf(t);
            if (index < 0)
            {
                index = _named.Count;
                _named.Add(t);
            }
            // Name the key types too; not again what a visit at most this deep has named.
            if (info.Description == null && info.JsonConverterName == null && !_host.IsEngineObject(t) && !(_visited.TryGetValue(t, out var visited) && visited <= depth))
            {
                foreach (var type in Shapes(t, info).SelectMany(keys => keys).Where(k => !k.any).Select(k => k.type).Distinct()) Ref(type, depth + 1);
                _visited[t] = depth;
            }
            // Names are final only when every type is known (clashes rename all types involved): a placeholder.
            return "\u0001" + index + "\u0002";
        }

        /// <summary>
        /// The sets of keys an object literal of the type may name together: the writable members, or one per constructor RQL
        /// binds (<see cref="RqlEngine.LiteralShapes"/>). A type RQL builds no literal of has its writable members.
        /// </summary>
        private IEnumerable<IEnumerable<(string name, Type type, bool any, string description)>> Shapes(Type t, TypeInfo info)
        {
            var shapes = _engine.LiteralShapes(t);
            if (shapes.Count == 0) return new[] { info.Members.Where(m => m.CanWrite && !m.ExplicitOnly).Select(m => Key(m.Name, m.Type, m, null, null)) };
            return shapes.Select(keys => keys.Where(k => k.Parameter != null || k.Member?.ExplicitOnly != true).Select(k => Key(k.Name, k.Type, k.Member, k.Parameter, k.JsonConverterName)));
        }

        // What an agent cannot know from the type: that the member is never shown, that a converter of its own reads it (an enum's
        // takes its names anyway).
        private static (string name, Type type, bool any, string description) Key(string name, Type type, MemberAccessor? member, ParameterInfo? parameter, string? converter)
        {
            var any = converter != null && !(Nullable.GetUnderlyingType(type) ?? type).IsEnum;
            var notes = new[] { any ? $"JSON that its converter {converter} reads" : null, member?.CanRead == false ? "write-only" : null, Description(member, parameter)?.Trim() };
            return (name, type, any, string.Join("; ", notes.Where(n => !string.IsNullOrWhiteSpace(n))));
        }

        private static string? Description(MemberAccessor? member, ParameterInfo? parameter) => member?.Description
            ?? (member?.Member is { } info ? LoadedAttributes.Get<DescriptionAttribute>(info)?.Description : null)
            ?? (parameter != null ? LoadedAttributes.Get<DescriptionAttribute>(parameter)?.Description : null);

        public string Block()
        {
            if (_named.Count == 0) return "";
            var fullNames = _named.Select(TypeNames.FullName).ToList();
            var assigned = TypeNames.Assign(fullNames);
            _names.AddRange(fullNames.Select(n => assigned[n]));
            var sb = new StringBuilder(_host.Preamble).Append('\n');
            for (var i = 0; i < _names.Count; i++)
            {
                var t = _named[i];
                var info = _engine.Types.Info(t);
                sb.Append(_names[i]);
                var text = string.Join("; ", new[] { info.Description, _host.HowToGive(t, info) }.Where(x => !string.IsNullOrEmpty(x)));
                var own = text.Length > 0 ? null : info.JsonConverterName != null ? $"JSON that its converter {info.JsonConverterName} reads (text, a number, a list or an object: not known here)"
                    : info.TextExample != null ? $"text, e.g. \"{info.TextExample}\"" : null;
                if (text.Length > 0) sb.Append(" — ").Append(text);
                else
                {
                    if (own != null) sb.Append(" — ").Append(own);
                    else // the keys of its literals
                        sb.Append(' ').Append(string.Join(" or ", Shapes(t, info).Select(keys => "{" + string.Join(", ", keys.Select(k =>
                        k.name + " " + (k.any ? "any" : Ref(k.type, 1)) + (k.description.Length == 0 ? "" : " (" + k.description + ")"))) + "}").Distinct()));
                    var typeDescription = LoadedAttributes.Get<DescriptionAttribute>(t)?.Description;
                    if (!string.IsNullOrWhiteSpace(typeDescription)) sb.Append(own != null ? "; " : " — ").Append(typeDescription!.Trim());
                }
                sb.Append('\n');
            }
            return Resolve(sb.ToString().TrimEnd());
        }

        /// <summary>Text with final type names in place of the placeholders (names are final after <see cref="Block"/>).</summary>
        public string Resolve(string text) => Placeholders.Replace(text, m =>
        {
            var i = int.Parse(m.Groups[1].Value);
            // A type first met while writing the block (beyond the discovery depth): its plain short name.
            return i < _names.Count ? _names[i] : TypeModel.FriendlyName(_named[i]);
        });
    }

    internal enum Scalar { None, Text, Bool, Enum, Int, Float }

    internal static class Scalars
    {
        /// <summary>The scalar kind of <paramref name="t"/> (already unwrapped from Nullable), shared by the schema and the type text.</summary>
        public static Scalar Of(Type t)
        {
            if (t == typeof(string) || t == typeof(char) || IsText(t)) return Scalar.Text;
            if (t == typeof(bool)) return Scalar.Bool;
            if (t.IsEnum) return Scalar.Enum;
            switch (Type.GetTypeCode(t))
            {
                case TypeCode.Byte: case TypeCode.SByte: case TypeCode.Int16: case TypeCode.UInt16:
                case TypeCode.Int32: case TypeCode.UInt32: case TypeCode.Int64: case TypeCode.UInt64:
                    return Scalar.Int;
                case TypeCode.Single: case TypeCode.Double: case TypeCode.Decimal:
                    return Scalar.Float;
                default:
                    return Scalar.None;
            }
        }

        /// <summary>A buffer of characters, given and shown as its text.</summary>
        public static bool IsText(Type t) => t == typeof(StringBuilder) || t == typeof(Memory<char>) || t == typeof(ReadOnlyMemory<char>);

        /// <summary>Numbers without a type code of their own.</summary>
        public static bool IsWide(Type t) => IsWideInteger(t) || t.FullName == "System.Half";

        // Int128 and UInt128 by name: netstandard2.1 has neither.
        public static bool IsWideInteger(Type t) => t == typeof(System.Numerics.BigInteger) || t.FullName == "System.Int128" || t.FullName == "System.UInt128";

        /// <summary>What an enum is given as: what its converter writes, else the names of its entries.</summary>
        public static IEnumerable<string> Names(Type t, RqlEngine engine) => engine.Types.Info(t).EnumTexts ?? (IEnumerable<string>)EnumUtils.Names(t);

        /// <summary>Plain JSON schema for text, numbers, bools, enums and lists of those; null for anything else.</summary>
        public static JsonObject? Schema(Type t, RqlEngine engine)
        {
            t = Nullable.GetUnderlyingType(t) ?? t;
            switch (Of(t))
            {
                case Scalar.Text: return new JsonObject { ["type"] = "string" };
                case Scalar.Bool: return new JsonObject { ["type"] = "boolean" };
                case Scalar.Enum: return new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(Names(t, engine).Select(n => (JsonNode)JsonValue.Create(n)!).ToArray()) };
                case Scalar.Int: return new JsonObject { ["type"] = "integer" };
                case Scalar.Float: return new JsonObject { ["type"] = "number" };
            }
            var element = t.IsArray ? t.GetElementType() : t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>) ? t.GetGenericArguments()[0] : null;
            return element != null && Schema(element, engine) is JsonObject item ? new JsonObject { ["type"] = "array", ["items"] = item } : null;
        }
    }
}
