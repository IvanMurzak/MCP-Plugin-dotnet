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
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace com.IvanMurzak.McpPlugin.Common
{
    /// <summary>
    /// The nesting a SignalR message between the server and a plugin can hold. A message nested deeper fails the reader
    /// as a whole, not the one call: the connection drops and the plugin reconnects.
    /// </summary>
    internal static class JsonDepth
    {
        /// <summary>
        /// The levels of objects and arrays either end reads in one SignalR message: System.Text.Json's default
        /// <see cref="JsonReaderOptions.MaxDepth"/>, which SignalR's JSON protocol has no option to change. Released
        /// servers and plugins have it too, so it is a limit of the wire, not a setting.
        /// </summary>
        internal const int ReaderLevels = 64;

        /// <summary>The levels <see cref="Utf8JsonWriter"/> writes (its own limit): read JSON this program wrote back with it.</summary>
        internal const int WriterLevels = 1000;

        /// <summary>Whether <paramref name="value"/> holds more than <paramref name="levels"/> levels of objects and arrays,
        /// counted as <see cref="Utf8JsonReader"/> counts them: <c>{}</c> and <c>[]</c> are one level, a scalar none.</summary>
        internal static bool IsDeeperThan(JsonElement value, int levels) => value.ValueKind switch
        {
            JsonValueKind.Object => levels == 0 || value.EnumerateObject().Any(property => IsDeeperThan(property.Value, levels - 1)),
            JsonValueKind.Array => levels == 0 || value.EnumerateArray().Any(item => IsDeeperThan(item, levels - 1)),
            _ => false
        };

        /// <inheritdoc cref="IsDeeperThan(JsonElement, int)"/>
        internal static bool IsDeeperThan(JsonNode? value, int levels) => value switch
        {
            JsonObject obj => levels == 0 || obj.Any(property => IsDeeperThan(property.Value, levels - 1)),
            JsonArray array => levels == 0 || array.Any(item => IsDeeperThan(item, levels - 1)),
            // A value that wraps a .NET object (JsonValue.Create(obj)) is written as that object's JSON.
            JsonValue wrapped => IsWrittenDeeperThan(wrapped, levels),
            _ => false
        };

        static bool IsWrittenDeeperThan(JsonValue wrapped, int levels)
        {
            try
            {
                // GetValueKind serializes a wrapped object too, so it throws for one too deep as well.
                return wrapped.GetValueKind() is JsonValueKind.Object or JsonValueKind.Array
                    && IsDeeperThan(JsonSerializer.SerializeToElement(wrapped), levels);
            }
            catch (JsonException)
            {
                return true; // deeper than a reader reads back: deeper than any message holds
            }
            catch (NotSupportedException)
            {
                return false; // not serializable at all: sending it reports that error, not a depth one
            }
        }
    }
}
