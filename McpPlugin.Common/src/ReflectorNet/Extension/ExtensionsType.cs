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
using System.Text.Json.Nodes;
using com.IvanMurzak.ReflectorNet.Utils;

namespace com.IvanMurzak.ReflectorNet
{
    public static class ExtensionsType
    {
        public static JsonNode? GetSchema(this Type type, Reflector reflector) => reflector.GetSchema(type);
        public static JsonNode? GetSchemaRef(this Type type, Reflector reflector) => reflector.GetSchemaRef(type);
        public static string GetTypeShortName(this Type? type) => TypeUtils.GetTypeShortName(type);

        /// <summary>
        /// Returns the sanitized type name.
        /// 1. Unwraps nullable types.
        /// 2. Returns FullName.
        /// </summary>
        public static string Sanitize(this Type? type) => TypeUtils.Sanitize(type);
        public static string GetTypeId(this Type type) => TypeUtils.GetTypeId(type);
        public static string GetSchemaTypeId(this Type type) => TypeUtils.GetSchemaTypeId(type);
        public static bool IsMatch(this Type? type, string? typeName) => TypeUtils.IsNameMatch(type, typeName);
    }
}
