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
using System.Text.Json.Nodes;
using com.IvanMurzak.ReflectorNet.Utils;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.ReflectorNet
{
    public static class ExtensionsJson
    {
        public static JsonElement? ToJsonElement(this JsonNode? node)
        {
            if (node == null)
                return null;

            // Convert JsonNode to JsonElement
            var jsonString = node.ToJsonString();

            // Parse the JSON string into a JsonElement, as deep as it was written, not the reader's default of 64: a too-deep
            // tool schema is left out of tools/list (SendDepthGuard), not the whole list.
            using var document = JsonDocument.Parse(jsonString, new JsonDocumentOptions { MaxDepth = com.IvanMurzak.McpPlugin.Common.JsonDepth.WriterLevels });
            return document.RootElement.Clone();
        }

        public static JsonElement ToJsonElement(
            this object data,
            Reflector? reflector,
            JsonSerializerOptions? options = null,
            int depth = 0,
            ILogger? logger = null)
        {
            if (logger?.IsEnabled(LogLevel.Trace) == true)
                logger.LogTrace("{padding}Converting object of type '{type}' to JsonElement.",
                    StringUtils.GetPadding(depth), data?.GetType().GetTypeId().ValueOrNull());

            return System.Text.Json.JsonSerializer.SerializeToElement(data, options ?? reflector?.JsonSerializerOptions);
        }

        public static string? ToJson(
            this object? value,
            Reflector? reflector,
            JsonSerializerOptions? options = null,
            int depth = 0,
            ILogger? logger = null)
        {
            return ToJson(
                value: value,
                defaultValue: null, // Use null as default value
                reflector: reflector,
                options: options,
                depth: depth,
                logger: logger);
        }

        public static string? ToJson(
            this object? value,
            string? defaultValue,
            Reflector? reflector,
            JsonSerializerOptions? options = null,
            int depth = 0,
            ILogger? logger = null)
        {
            if (value == null)
                return defaultValue;

            if (value is Utils.JsonSerializer)
                throw new ArgumentException("Cannot serialize JsonSerializer instance.", nameof(value));

            if (logger?.IsEnabled(LogLevel.Trace) == true)
                logger.LogTrace("{padding}Serializing object of type '{type}' to JSON string.",
                    StringUtils.GetPadding(depth), value.GetType().GetTypeId().ValueOrNull());

            return System.Text.Json.JsonSerializer.Serialize(
                value: value,
                options: options ?? reflector?.JsonSerializerOptions);
        }
    }
}
