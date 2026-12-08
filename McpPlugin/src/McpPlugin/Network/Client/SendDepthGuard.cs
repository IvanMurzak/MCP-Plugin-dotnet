/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

using System.Collections.Concurrent;
using System.Collections.Generic;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Model;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.McpPlugin
{
    /// <summary>
    /// Keeps what the plugin sends within the server's SignalR reader (<see cref="JsonDepth.ReaderLevels"/>). A message
    /// nested deeper fails that reader as a whole: the server drops the connection after the tool ran, the call ends in
    /// a reconnect, and a too-deep tool schema would do so on every tools/list. Only the JSON a tool supplies (its
    /// structured result, its schemas) can be that deep; the rest of a message is a few fixed levels.
    /// </summary>
    internal static class SendDepthGuard
    {
        /// <summary>
        /// The most levels around a tool's JSON in a message: in <c>NotifyToolRequestCompleted</c> the message, its
        /// <c>arguments</c> array, <see cref="RequestToolCompletedData"/> and <see cref="ResponseCallTool"/>; in a tools/list
        /// answer the message, <see cref="ResponseData{T}"/>, the array and <see cref="ResponseListTool"/>. A tool call's
        /// answer has one level less (the message, <see cref="ResponseData{T}"/>, <see cref="ResponseCallTool"/>); one
        /// limit for all keeps a result that fits now from failing when the tool answers later.
        /// </summary>
        const int EnvelopeLevels = 4;

        /// <summary>Levels kept free below the reader's limit, so that a level this count misses still fits.</summary>
        internal const int SafetyMarginLevels = 2;

        /// <summary>The deepest nesting of a structured tool result or a tool schema that the plugin sends.</summary>
        internal const int MaxLevels = JsonDepth.ReaderLevels - EnvelopeLevels - SafetyMarginLevels;

        /// <summary>The answer of a tool call, or an error in its place when its result is too deep to send.</summary>
        internal static ResponseData<ResponseCallTool> Result(ResponseData<ResponseCallTool> response, string? toolName, ILogger logger)
        {
            if (!JsonDepth.IsDeeperThan(response?.Value?.StructuredContent, MaxLevels))
                return response!;
            return ResponseData<ResponseCallTool>.Error(response!.RequestID, TooDeepMessage($"Tool '{toolName}'"), ResponseErrorKind.Internal)
                .Log(logger);
        }

        /// <summary>The deferred completion of a tool call, with an error in place of a result too deep to send.</summary>
        internal static RequestToolCompletedData Completion(RequestToolCompletedData request, ILogger logger)
        {
            if (!JsonDepth.IsDeeperThan(request?.Result?.StructuredContent, MaxLevels))
                return request!;
            var message = TooDeepMessage("The tool");
            logger.LogError("Deferred result of request '{RequestId}': {Message}", request!.RequestId, message);
            return new RequestToolCompletedData
            {
                RequestId = request.RequestId,
                Result = ResponseCallTool.Error(message, ResponseErrorKind.Internal).SetRequestID(request.RequestId)
            };
        }

        /// <summary>The tools already reported as left out: the server lists tools on every session and refresh.</summary>
        static readonly ConcurrentDictionary<string, byte> ReportedTools = new ConcurrentDictionary<string, byte>();

        /// <summary>
        /// The tools of a tools/list answer without those whose schema is too deep to send, each logged as an error once.
        /// Leaving such a tool out keeps every other tool usable; sending it would fail the whole answer, and the server
        /// asks again after each reconnect, so the plugin would never stay connected.
        /// </summary>
        internal static ResponseData<ResponseListTool[]> Tools(ResponseData<ResponseListTool[]> response, ILogger logger)
        {
            if (response?.Value is not { } tools)
                return response!;
            var listed = new List<ResponseListTool>(tools.Length);
            foreach (var tool in tools)
            {
                if (!TooDeep(tool))
                    listed.Add(tool);
                else if (ReportedTools.TryAdd(tool.Name, 0))
                    logger.LogError("Tool '{Tool}' is not listed: its input or output schema is nested deeper than {Max} levels of objects " +
                        "and arrays, the most the MCP server can read. Flatten the schema of its parameters or its result.", tool.Name, MaxLevels);
            }
            if (listed.Count < tools.Length)
                response.Value = listed.ToArray();
            return response;
        }

        static bool TooDeep(ResponseListTool tool)
            => JsonDepth.IsDeeperThan(tool.InputSchema, MaxLevels)
            || (tool.OutputSchema is { } output && JsonDepth.IsDeeperThan(output, MaxLevels));

        static string TooDeepMessage(string tool)
            => $"{tool} ran, but its result is nested deeper than {MaxLevels} levels of objects and arrays ({{\"result\": ...}} included), " +
               "the most the MCP server can read, so the result was not sent. Check the tool's effect before calling it again, and ask " +
               "for a shallower result.";
    }
}
