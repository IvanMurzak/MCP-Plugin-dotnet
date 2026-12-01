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
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace com.IvanMurzak.ReflectorNet.Json
{
    /// <summary>
    /// A converter of scalar values, which can be the keys of a JSON object too: the text of the value's JSON. Without this System.Text.Json
    /// asks its own object converter, which asks for the converter of the key's type, this one, until the stack ends.
    /// </summary>
    public abstract class ScalarJsonConverter : JsonConverter<object>
    {
        public override void WriteAsPropertyName(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            using var buffer = new MemoryStream();
            using (var own = new Utf8JsonWriter(buffer))
                Write(own, value, options);
            using var json = JsonDocument.Parse(buffer.ToArray());
            var key = json.RootElement;
            writer.WritePropertyName(key.ValueKind == JsonValueKind.String ? key.GetString()! : key.GetRawText());
        }

        public override object ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var own = new Utf8JsonReader(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(reader.GetString()));
            own.Read();
            return Read(ref own, typeToConvert, options)
                ?? throw new JsonException($"Unable to convert an empty key to {typeToConvert.Name}.");
        }
    }
}
