/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/
#nullable enable
using System.Collections.Generic;
using System.Text.Json;
using com.IvanMurzak.McpPlugin.Common.Model;

namespace com.IvanMurzak.McpPlugin.Server.Tools
{
    /// <summary>
    /// Finds arguments nested too deep for the plugin's SignalR reader. That reader fails on the whole message, not on
    /// the call: the plugin drops the connection and reconnects.
    /// </summary>
    internal static class JsonDepthValidation
    {
        /// <summary>
        /// The levels of objects and arrays a plugin reads in one SignalR message: System.Text.Json's default
        /// <see cref="JsonReaderOptions.MaxDepth"/>, which SignalR's JSON protocol has no option to change. Released
        /// plugins have it too, so it is a limit of the wire, not a setting.
        /// </summary>
        internal const int PluginReaderLevels = 64;

        /// <summary>
        /// The levels around one argument's value: the invocation message, its <c>arguments</c> array, the request
        /// (<see cref="RequestCallTool"/>, <see cref="RequestGetPrompt"/>) and the request's <c>Arguments</c> object.
        /// </summary>
        internal const int EnvelopeLevels = 4;

        /// <summary>The deepest nesting of one argument's value that reaches the plugin.</summary>
        internal const int MaxArgumentLevels = PluginReaderLevels - EnvelopeLevels;

        /// <summary>The error for the first argument of <paramref name="request"/> nested too deep, or null.</summary>
        internal static string? Check(object request) => request switch
        {
            RequestCallTool call => Check($"tool '{call.Name}'", call.Arguments),
            RequestGetPrompt prompt => Check($"prompt '{prompt.Name}'", prompt.Arguments),
            _ => null // carries no JSON of the caller
        };

        static string? Check(string target, IReadOnlyDictionary<string, JsonElement>? arguments)
        {
            if (arguments == null)
                return null;
            foreach (var argument in arguments)
            {
                if (IsDeeperThan(argument.Value, MaxArgumentLevels))
                    return $"{ToolCallErrors.InvalidParams} Invalid params for {target}: argument '{argument.Key}' is nested deeper than " +
                           $"{MaxArgumentLevels} levels of objects and arrays, the most the engine plugin can read. The request was not sent. " +
                           "Flatten the value or split it into several calls.";
            }
            return null;
        }

        static bool IsDeeperThan(JsonElement value, int levels)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    if (levels == 0)
                        return true;
                    foreach (var property in value.EnumerateObject())
                    {
                        if (IsDeeperThan(property.Value, levels - 1))
                            return true;
                    }
                    return false;
                case JsonValueKind.Array:
                    if (levels == 0)
                        return true;
                    foreach (var item in value.EnumerateArray())
                    {
                        if (IsDeeperThan(item, levels - 1))
                            return true;
                    }
                    return false;
                default:
                    return false;
            }
        }
    }
}
