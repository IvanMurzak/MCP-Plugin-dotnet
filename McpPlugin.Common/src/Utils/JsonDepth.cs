/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/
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

        /// <summary>Whether <paramref name="value"/> holds more than <paramref name="levels"/> levels of objects and arrays,
        /// counted as <see cref="Utf8JsonReader"/> counts them: <c>{}</c> and <c>[]</c> are one level, a scalar none.</summary>
        internal static bool IsDeeperThan(JsonElement value, int levels)
        {
            if (value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
                return false;
            if (levels == 0)
                return true;
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                {
                    if (IsDeeperThan(item, levels - 1))
                        return true;
                }
                return false;
            }
            foreach (var property in value.EnumerateObject())
            {
                if (IsDeeperThan(property.Value, levels - 1))
                    return true;
            }
            return false;
        }

        /// <inheritdoc cref="IsDeeperThan(JsonElement, int)"/>
        internal static bool IsDeeperThan(JsonNode? value, int levels)
        {
            switch (value)
            {
                case JsonObject obj:
                    if (levels == 0)
                        return true;
                    foreach (var property in obj)
                    {
                        if (IsDeeperThan(property.Value, levels - 1))
                            return true;
                    }
                    return false;
                case JsonArray array:
                    if (levels == 0)
                        return true;
                    foreach (var item in array)
                    {
                        if (IsDeeperThan(item, levels - 1))
                            return true;
                    }
                    return false;
                case JsonValue wrapped when wrapped.GetValueKind() is JsonValueKind.Object or JsonValueKind.Array:
                    // A value that wraps a .NET object (JsonValue.Create(obj)): it is written as that object's JSON.
                    return IsDeeperThan(JsonSerializer.SerializeToElement(wrapped), levels);
                default:
                    return false;
            }
        }
    }
}
