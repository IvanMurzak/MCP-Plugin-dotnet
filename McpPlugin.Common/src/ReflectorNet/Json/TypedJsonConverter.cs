/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace com.IvanMurzak.ReflectorNet.Json
{
    /// <summary>
    /// A converter over object as the one of a type. Since .NET 11 System.Text.Json asks no converter over object for the key of a
    /// JSON object. That is the runtime's choice, not the build's: Godot runs a net8.0 game on the newest runtime installed.
    /// </summary>
    public static class TypedJsonConverter
    {
        /// <summary>
        /// <paramref name="converter"/> as a JsonConverter of <paramref name="type"/>; itself where generic
        /// instantiations are not made at run time (netstandard2.1: Unity's IL2CPP; NativeAOT).
        /// </summary>
        public static JsonConverter Of(Type type, JsonConverter<object?> converter)
        {
#if NET8_0_OR_GREATER
            if (type != typeof(object) && RuntimeFeature.IsDynamicCodeSupported)
            {
                var typed = converter is IJsonSchemaConverter ? typeof(TypedWithSchema<,>) : typeof(Typed<,>);
                return (JsonConverter)Activator.CreateInstance(typed.MakeGenericType(type, converter.HandleNull ? typeof(HandlesNull) : typeof(LeavesNull)), converter)!;
            }
#endif
            return converter;
        }

#if NET8_0_OR_GREATER
        // HandleNull as types: the base constructor asks for it, before there is a converter to ask. False is said too: not the default of T.
        private sealed class HandlesNull { }
        private sealed class LeavesNull { }

        private class Typed<T, TNull> : JsonConverter<T>
        {
            private readonly JsonConverter<object?> _converter;

            public Typed(JsonConverter<object?> converter) { _converter = converter; }

            public override bool HandleNull => typeof(TNull) == typeof(HandlesNull);

            public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Unbox(_converter.Read(ref reader, typeToConvert, options));
            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => _converter.Write(writer, value, options);
            public override T ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Unbox(_converter.ReadAsPropertyName(ref reader, typeToConvert, options))!;
            public override void WriteAsPropertyName(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => _converter.WriteAsPropertyName(writer, value!, options);

            // The text is System.Text.Json's own for a converter over object.
            private static T? Unbox(object? value) => value == null && default(T) != null
                ? throw new InvalidOperationException($"Unable to assign 'null' to the property or field of type '{typeof(T)}'.")
                : (T?)value;
        }

        private sealed class TypedWithSchema<T, TNull> : Typed<T, TNull>, IJsonSchemaConverter
        {
            private readonly IJsonSchemaConverter _schema;

            public TypedWithSchema(JsonConverter<object?> converter) : base(converter) { _schema = (IJsonSchemaConverter)converter; }

            public string Id => _schema.Id;
            public JsonNode GetSchema() => _schema.GetSchema();
            public JsonNode GetSchemaRef() => _schema.GetSchemaRef();
            public IEnumerable<Type> GetDefinedTypes() => _schema.GetDefinedTypes();
        }
#endif
    }

    /// <summary>A converter of scalars, for each of its types a converter of that type.</summary>
    internal sealed class TypedScalarJsonConverter : JsonConverterFactory
    {
        public ScalarJsonConverter Scalar { get; }

        public TypedScalarJsonConverter(ScalarJsonConverter scalar) { Scalar = scalar; }

        public override bool CanConvert(Type typeToConvert) => Scalar.CanConvert(typeToConvert);
        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) => TypedJsonConverter.Of(typeToConvert, Scalar!);
    }
}
