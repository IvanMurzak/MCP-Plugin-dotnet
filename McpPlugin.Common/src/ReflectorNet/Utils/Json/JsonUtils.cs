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

namespace com.IvanMurzak.ReflectorNet.Utils
{
    public static class JsonUtils
    {
        public static bool TryUnstringifyJson(JsonElement jsonElement, out JsonElement? result)
        {
            if (jsonElement.ValueKind == JsonValueKind.String)
            {
                var str = jsonElement.GetString() ?? string.Empty;
                try
                {
                    result = System.Text.Json.JsonSerializer.Deserialize<JsonElement>(str);
                    return true;
                }
                catch (JsonException)
                {
                    // Ignore, value is not a stringified JSON
                }
            }
            result = null;
            return false;
        }
    }
}
