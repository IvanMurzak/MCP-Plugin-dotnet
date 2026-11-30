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
using System.Text.Json;
using com.IvanMurzak.ReflectorNet.Model;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.ReflectorNet
{
    public static class ExtensionsJsonElement
    {
        public static T? Deserialize<T>(this JsonElement? jsonElement, Reflector reflector)
        {
            return reflector.JsonSerializer.Deserialize<T>(
                reflector: reflector,
                jsonElement: jsonElement);
        }
        public static object? Deserialize(this JsonElement? jsonElement, Type type, Reflector reflector)
        {
            return reflector.JsonSerializer.Deserialize(
                reflector: reflector,
                jsonElement: jsonElement,
                type: type);
        }
    }
}
