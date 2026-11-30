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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using com.IvanMurzak.ReflectorNet;
using com.IvanMurzak.ReflectorNet.Json;
using com.IvanMurzak.ReflectorNet.Utils;
using global::Rql.Execution;
using JsonSerializer = System.Text.Json.JsonSerializer;
using TypeInfo = global::Rql.Execution.TypeInfo;

namespace com.IvanMurzak.McpPlugin.Rql
{
    /// <summary>
    /// Values of an engine's own types (<see cref="RqlHost.IsEngineType"/>) in System.Text.Json, through RQL: for what converts
    /// with a Reflector's JsonSerializerOptions instead of a tool binding (prompt and resource arguments, a tool without a
    /// binding, a class of structured content). Reading takes every form RQL takes; writing gives the value as a query result
    /// shows it, or an object of its members (<see cref="RqlHost.JsonMembers"/>); an engine object is its <c>$ref</c> and name,
    /// never its graph. Add it before the Reflector's first use: <c>reflector.JsonSerializer.AddConverter(…)</c>. Another
    /// converter of the options that claims a type wins wherever it stands, and so does <c>[JsonConverter]</c> on the type.
    /// Lists and classes that hold such values are converted as usual and reach this per value. Every converter is one over
    /// object (as ReflectorNet's own): no generic instantiation per type for IL2CPP.
    /// </summary>
    public sealed class RqlJsonConverter : JsonConverterFactory
    {
        private readonly RqlHost _host;
        private readonly ConcurrentDictionary<TypeInfo, IReadOnlyList<KeyValuePair<string, MemberAccessor>>?> _members =
            new ConcurrentDictionary<TypeInfo, IReadOnlyList<KeyValuePair<string, MemberAccessor>>?>();

        private readonly Func<TypeInfo, IReadOnlyList<KeyValuePair<string, MemberAccessor>>?> _membersOf;

        public RqlJsonConverter(RqlHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _membersOf = host.JsonMembers;
        }

        // Nullable<T> too: the built-in converter for it would be a generic instantiation per type.
        public override bool CanConvert(Type typeToConvert)
        {
            var type = Nullable.GetUnderlyingType(typeToConvert) ?? typeToConvert;
            return _host.IsEngineType(type) && !type.IsDefined(typeof(JsonConverterAttribute), inherit: false); // the type says how
        }

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            // A converter an extension or a game added wins. Never another of this class: the two would ask each other forever.
            foreach (var other in options.Converters)
                if (!(other is RqlJsonConverter) && other.CanConvert(typeToConvert))
                    if ((other is JsonConverterFactory factory ? factory.CreateConverter(typeToConvert, options) : other) is JsonConverter converter)
                        return converter;
            var type = Nullable.GetUnderlyingType(typeToConvert) ?? typeToConvert;
            return _host.JsonSchemaDescription(type) is string description
                ? new DescribedValue(this, typeToConvert, description)
                : new Value(this, typeToConvert);
        }

        private string ToKey(object value)
        {
            JsonNode? json = null;
            if (_host.IsPlainValue(value.GetType())) json = RqlHost.PresentJson(_host.EngineForPlainValues, value);
            else _host.RunOnMainThread(() => json = RqlHost.PresentJson(_host.Engine, value));
            return json?.ToString() ?? "";
        }

        // Its own method: the closure is not allocated per plain value.
        private void WriteOnMainThread(Utf8JsonWriter writer, object value, JsonSerializerOptions options) =>
            _host.RunOnMainThread(() => Write(writer, _host.Engine, value, options));

        private void Write(Utf8JsonWriter writer, RqlEngine engine, object value, JsonSerializerOptions options)
        {
            var members = _host.IsEngineObject(value.GetType()) ? null : _members.GetOrAdd(engine.Types.Info(value.GetType()), _membersOf);
            if (members == null)
            {
                var json = RqlHost.PresentJson(engine, value);
                if (json == null) writer.WriteNullValue(); // a freed object
                else json.WriteTo(writer, options);
                return;
            }
            writer.WriteStartObject();
            for (var i = 0; i < members.Count; i++)
            {
                var kv = members[i];
                object? member;
                try { member = kv.Value.Getter(value); }
                catch (Exception e) when (!(e is OutOfMemoryException)) { continue; }
                writer.WritePropertyName(kv.Key);
                // NaN and the infinities as text (ReflectorNet's converters for numbers refuse them).
                if (member is float f && (float.IsNaN(f) || float.IsInfinity(f))) writer.WriteStringValue(f.ToString(CultureInfo.InvariantCulture));
                else if (member is double d && (double.IsNaN(d) || double.IsInfinity(d))) writer.WriteStringValue(d.ToString(CultureInfo.InvariantCulture));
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

            public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
                Host.FromJson(JsonElement.ParseValue(ref reader), Target);

            public override void Write(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
            {
                if (value == null) writer.WriteNullValue();
                else if (Host.IsPlainValue(value.GetType())) _rql.Write(writer, Host.EngineForPlainValues, value, options);
                else _rql.WriteOnMainThread(writer, value, options);
            }

            // Not left to the base class: for an object converter it asks for the converter of the value's type, this one, forever.
            public override object? ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
                Host.FromJson(JsonSerializer.SerializeToElement(Key(Target, reader.GetString()!)), Target);

            public override void WriteAsPropertyName(Utf8JsonWriter writer, object? value, JsonSerializerOptions options) =>
                writer.WritePropertyName(_rql.ToKey(Key(value!.GetType(), value)));

            private T Key<T>(Type type, T key) =>
                Host.IsJsonKey(Nullable.GetUnderlyingType(type) ?? type) ? key : throw new NotSupportedException($"A {type.Name} cannot be the key of a JSON object");
        }

        /// <summary>With the type's description in ReflectorNet's schemas: any JSON (RQL takes text, lists and object literals), not its .NET members.</summary>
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
