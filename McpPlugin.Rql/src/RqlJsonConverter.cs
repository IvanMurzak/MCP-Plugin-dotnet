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
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using com.IvanMurzak.ReflectorNet;
using com.IvanMurzak.ReflectorNet.Json;
using com.IvanMurzak.ReflectorNet.Utils;
using global::Rql.Execution;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace com.IvanMurzak.McpPlugin.Rql
{
    /// <summary>
    /// Values of an engine's own types (<see cref="RqlHost.IsEngineType"/>) in System.Text.Json, through RQL: for what converts
    /// with a Reflector's JsonSerializerOptions instead of a tool binding (prompt arguments, resource arguments, a tool without a
    /// binding, a class of structured content). Reading takes every form RQL takes; writing gives the value as a query result
    /// shows it, or an object of its members (<see cref="RqlHost.JsonMembers"/>); an engine object is its <c>$ref</c> and name,
    /// never its graph. Add it before the Reflector's first use: <c>reflector.JsonSerializer.AddConverter(…)</c>. Another
    /// converter of the options that claims a type wins wherever it stands, and so does <c>[JsonConverter]</c> on the type.
    /// Lists and classes that hold such values are converted as usual and reach this per value. Every converter is one over
    /// object (as the Reflector's own), where it can be through <see cref="TypedJsonConverter"/>: no generic instantiation per
    /// type for IL2CPP.
    /// </summary>
    public sealed class RqlJsonConverter : JsonConverterFactory
    {
        private readonly RqlHost _host;

        /// <param name="host">The engine's rules, the same as its tool binding's.</param>
        public RqlJsonConverter(RqlHost host) { _host = host ?? throw new ArgumentNullException(nameof(host)); }

        // Nullable<T> too: the built-in converter for it would be a generic instantiation per type.
        public override bool CanConvert(Type typeToConvert)
        {
            var type = Nullable.GetUnderlyingType(typeToConvert) ?? typeToConvert;
            return _host.IsEngineType(type) && !LoadedAttributes.Has<JsonConverterAttribute>(type, inherit: false); // the type says how
        }

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            // A converter an extension or a game added wins. Never another of this class: the two would ask each other forever.
            foreach (var other in options.Converters)
                if (!(other is RqlJsonConverter) && other.CanConvert(typeToConvert))
                    if ((other is JsonConverterFactory factory ? factory.CreateConverter(typeToConvert, options) : other) is JsonConverter converter)
                        return converter;
            var type = Nullable.GetUnderlyingType(typeToConvert) ?? typeToConvert;
            if (type != typeToConvert) // the other converter's value, or null
                foreach (var other in options.Converters)
                    if (!(other is RqlJsonConverter) && other.CanConvert(type)) return TypedJsonConverter.Of(typeToConvert, new NullableValue(typeToConvert, type));
            return TypedJsonConverter.Of(typeToConvert, CreateObjectConverter(typeToConvert));
        }

        /// <summary>RQL's own converter of the type, whatever the options have, over object: for a converter that wraps it.</summary>
        public JsonConverter<object?> CreateObjectConverter(Type typeToConvert) =>
            _host.JsonSchemaDescription(Nullable.GetUnderlyingType(typeToConvert) ?? typeToConvert) is string description
                ? new DescribedValue(this, typeToConvert, description)
                : new Value(this, typeToConvert);

        private string ToKey(object value)
        {
            JsonNode? json = null;
            _host.Run(_host.IsPlainValue(value.GetType()), engine =>
            {
                json = RqlHost.PresentJson(engine, value);
                return true;
            });
            return json?.ToString() ?? "";
        }

        // Never with the caller's writer: System.Text.Json reuses it, and a host that gave up waiting leaves the action running.
        private void WriteOnMainThread(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            JsonNode? json = null;
            _host.RunOnMainThread(() =>
            {
                var engine = _host.EngineNow;
                if (!(_host.MembersOf(engine.Types.Info(value.GetType())) is { } members))
                {
                    json = RqlHost.PresentJson(engine, value);
                    return;
                }
                using var buffer = new MemoryStream();
                using (var own = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = options.Encoder })) WriteMembers(own, members, Values(members, value, out _), options);
                buffer.Position = 0;
                json = JsonNode.Parse(buffer, documentOptions: new JsonDocumentOptions { MaxDepth = com.IvanMurzak.McpPlugin.Common.JsonDepth.WriterLevels });
            });
            WriteNode(writer, json, options);
        }

        private static void WriteNode(Utf8JsonWriter writer, JsonNode? json, JsonSerializerOptions options)
        {
            if (json == null) writer.WriteNullValue(); // a freed object
            else json.WriteTo(writer, options);
        }

        /// <summary>False: something of the value may only be read on the main thread; nothing is written then.</summary>
        private bool TryWritePlain(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            IReadOnlyList<KeyValuePair<string, MemberAccessor>>? members;
            object?[]? values = null;
            JsonNode? json = null;
            try
            {
                var engine = _host.EngineForPlainValuesNow;
                members = _host.MembersOf(engine.Types.Info(value.GetType()));
                if (members == null) json = RqlHost.PresentJson(engine, value);
                else
                {
                    values = Values(members, value, out var all);
                    if (!all) return false;
                }
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { return false; }
            if (members == null) WriteNode(writer, json, options);
            else WriteMembers(writer, members, values!, options);
            return true;
        }

        private static readonly object Unread = new object();

        private static object?[] Values(IReadOnlyList<KeyValuePair<string, MemberAccessor>> members, object value, out bool all)
        {
            all = true;
            var values = new object?[members.Count];
            for (var i = 0; i < values.Length; i++)
            {
                try { values[i] = members[i].Value.Getter(value); }
                catch (Exception e) when (!(e is OutOfMemoryException))
                {
                    values[i] = Unread;
                    all = false;
                }
            }
            return values;
        }

        private static void WriteMembers(Utf8JsonWriter writer, IReadOnlyList<KeyValuePair<string, MemberAccessor>> members, object?[] values, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            for (var i = 0; i < members.Count; i++)
            {
                var kv = members[i];
                var member = values[i];
                if (ReferenceEquals(member, Unread)) continue;
                writer.WritePropertyName(kv.Key);
                // A member with a converter of its own is read by it, so written by it; NaN and the infinities as text, whatever the options say.
                if (member == null && kv.Value.Type.IsValueType && Nullable.GetUnderlyingType(kv.Value.Type) == null) writer.WriteNullValue(); // a dead handle reads as null
                else if (member is float f && (float.IsNaN(f) || float.IsInfinity(f))) writer.WriteStringValue(f.ToString(CultureInfo.InvariantCulture));
                else if (member is double d && (double.IsNaN(d) || double.IsInfinity(d))) writer.WriteStringValue(d.ToString(CultureInfo.InvariantCulture));
                else if (member != null && kv.Value.ToJson(member, options) is JsonElement own) own.WriteTo(writer);
                else JsonSerializer.Serialize(writer, member, kv.Value.Type, options);
            }
            writer.WriteEndObject();
        }

        private class Value : JsonConverter<object?>
        {
            private readonly RqlJsonConverter _rql;

            public Value(RqlJsonConverter rql, Type type)
            {
                _rql = rql;
                Target = type;
            }

            protected Type Target { get; }

            private RqlHost Host => _rql._host;

            public override bool HandleNull => true;

            public override bool CanConvert(Type typeToConvert) => typeToConvert == Target;

            public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                // Pooled for what is converted right here; the main thread gets JSON of its own.
                if (reader.TokenType == JsonTokenType.String || !Host.IsPlainValue(Nullable.GetUnderlyingType(Target) ?? Target))
                    return Host.FromJson(JsonElement.ParseValue(ref reader), Target);
                using var json = JsonDocument.ParseValue(ref reader);
                return Host.FromJson(json.RootElement, Target);
            }

            public override void Write(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
            {
                if (value == null) writer.WriteNullValue();
                else if (!Host.IsPlainValue(value.GetType()) || !_rql.TryWritePlain(writer, value, options)) _rql.WriteOnMainThread(writer, value, options);
            }

            // Not left to the base class: for an object converter it asks for the converter of the value's type, this one, forever.
            public override object? ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                RequireKey(Target);
                return Host.FromJson(JsonSerializer.SerializeToElement(reader.GetString()), Target);
            }

            public override void WriteAsPropertyName(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
            {
                RequireKey(value!.GetType());
                writer.WritePropertyName(_rql.ToKey(value));
            }

            private void RequireKey(Type type)
            {
                if (!Host.IsJsonKey(Nullable.GetUnderlyingType(type) ?? type)) throw new NotSupportedException($"A {type.Name} cannot be the key of a JSON object");
            }
        }

        /// <summary>A Nullable of a type another converter of the options claims.</summary>
        private sealed class NullableValue : JsonConverter<object?>
        {
            private readonly Type _nullable, _type;

            public NullableValue(Type nullable, Type type)
            {
                _nullable = nullable;
                _type = type;
            }

            public override bool HandleNull => true;

            public override bool CanConvert(Type typeToConvert) => typeToConvert == _nullable;

            public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
                reader.TokenType == JsonTokenType.Null ? null : JsonSerializer.Deserialize(ref reader, _type, options);

            public override void Write(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
            {
                if (value == null) writer.WriteNullValue();
                else JsonSerializer.Serialize(writer, value, _type, options);
            }
        }

        /// <summary>With the type's description in the reflected schemas: any JSON (RQL takes text, lists and object literals), not its .NET members.</summary>
        private sealed class DescribedValue : Value, IJsonSchemaConverter
        {
            private readonly string _description;

            public DescribedValue(RqlJsonConverter rql, Type type, string description) : base(rql, type) { _description = description; }

            public string Id => Target.GetSchemaTypeId();
            public JsonNode GetSchema() => new JsonObject { [JsonSchema.Description] = _description };
            public JsonNode GetSchemaRef() => new JsonObject { [JsonSchema.Ref] = JsonSchema.RefValue + Id };
            public IEnumerable<Type> GetDefinedTypes() => Array.Empty<Type>();
        }
    }
}
