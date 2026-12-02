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
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Hub.Client;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Common.Utils;
using com.IvanMurzak.ReflectorNet;
using com.IvanMurzak.ReflectorNet.Utils;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.McpPlugin
{
    /// <summary>
    /// Manages system tools — internal tools available via HTTP API but NOT exposed to MCP clients.
    /// System tools are discovered via <see cref="AiToolAttribute"/> with
    /// <see cref="AiToolAttribute.ToolType"/> set to <see cref="McpToolType.System"/>.
    /// </summary>
    public class McpSystemToolManager : ISystemToolManager
    {
        readonly ILogger _logger;
        readonly SystemToolRunnerCollection _tools;

        public McpSystemToolManager(ILogger<McpSystemToolManager> logger, SystemToolRunnerCollection tools)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _logger.LogTrace("Ctor");
            _tools = tools ?? throw new ArgumentNullException(nameof(tools));

            if (_logger.IsEnabled(LogLevel.Trace))
            {
                _logger.LogTrace("Registered system tools [{0}]:", tools.Count);
                foreach (var kvp in tools)
                    _logger.LogTrace("System tool: {0}", kvp.Key);
            }
        }

        public int TotalToolsCount => _tools.Count;

        public IEnumerable<IRunTool> GetAllTools() => _tools.Values.ToList();

        public bool HasTool(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            return _tools.ContainsKey(name);
        }

        public async Task<ResponseData<ResponseCallTool>> RunSystemTool(RequestCallTool request, CancellationToken cancellationToken = default)
        {
            if (request == null)
                return ResponseData<ResponseCallTool>.Error(string.Empty, "Request is null.", ResponseErrorKind.BadRequest);

            var name = request.Name;
            if (string.IsNullOrWhiteSpace(name))
                return ResponseData<ResponseCallTool>.Error(request.RequestID, "System tool name is empty.", ResponseErrorKind.BadRequest);

            if (!_tools.TryGetValue(name, out var tool))
            {
                _logger.LogWarning("System tool '{name}' not found. Available: [{available}]",
                    name, string.Join(", ", _tools.Keys.OrderBy(k => k)));
                return ResponseData<ResponseCallTool>.Error(request.RequestID, $"System tool '{name}' not found.", ResponseErrorKind.NotFound);
            }

            try
            {
                _logger.LogDebug("Executing system tool '{name}'.", name);
                // ConfigureAwait(true): keeps the previous behaviour for a host that calls this directly from its (engine) main thread,
                // where the result processing after host code may need that thread. Hub calls arrive without a context.
                var result = await tool.Run(request.RequestID, request.Arguments, cancellationToken).ConfigureAwait(true);
                if (result == null)
                    return ResponseData<ResponseCallTool>.Error(request.RequestID, $"System tool '{name}' returned null result.", ResponseErrorKind.Internal);

                return result.Pack(request.RequestID);
            }
            catch (Exception ex) when (ToolCallCancellation.IsCallCancelled(ex))
            {
                return ToolCallCancellation.Cancelled(_logger, name).Pack(request.RequestID);
            }
            catch (Exception ex)
            {
                var errorKind = ClassifyException(ex);
                _logger.Log(errorKind.FailureLogLevel(), ex, "System tool '{name}' failed.", name);
                return ResponseData<ResponseCallTool>.Error(request.RequestID, $"System tool '{name}' failed: {ex.Message}",
                    errorKind, ToolUnavailableException.StatusCodeOf(ex));
            }
        }

        static ResponseErrorKind ClassifyException(Exception ex)
        {
            if (ex is ToolUnavailableException)
                return ResponseErrorKind.Unavailable;
            if (ex is ArgumentException || ex is FormatException || ex is JsonException)
                return ResponseErrorKind.BadRequest;
            if (ex is FileNotFoundException || ex is DirectoryNotFoundException || ex is KeyNotFoundException)
                return ResponseErrorKind.NotFound;
            if (ex is InvalidOperationException)
                return ResponseErrorKind.Conflict;
            if (ex is TimeoutException)
                return ResponseErrorKind.Timeout;

            return ResponseErrorKind.Internal;
        }

        public Task<ResponseData<ResponseListTool[]>> RunListSystemTool(RequestListTool request, CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogDebug("Listing system tools.");
                var result = _tools
                    .Select(kvp =>
                    {
                        // SkillDescription / SkillBody are deliberately NOT copied here,
                        // unlike McpToolManager.RunListTool: system tools are projected only
                        // by the hand-built REST handler in SystemToolEndpoints, which emits a
                        // fixed key set and never reaches ExtensionsTool.ToTool(). Copy them
                        // if a system tool ever has to appear in an MCP tools/list response.
                        var response = new ResponseListTool()
                        {
                            Name = kvp.Value.Name,
                            Visible = kvp.Value.Visible,
                            Title = kvp.Value.Title,
                            Description = kvp.Value.Description,
                            InputSchema = kvp.Value.InputSchema.ToJsonElement() ?? Common.Consts.MCP.EmptyInputSchema,
                            ReadOnlyHint = kvp.Value.ReadOnlyHint,
                            DestructiveHint = kvp.Value.DestructiveHint,
                            IdempotentHint = kvp.Value.IdempotentHint,
                            OpenWorldHint = kvp.Value.OpenWorldHint
                        };
                        if (kvp.Value.OutputSchema == null)
                            return response;

                        if (kvp.Value.OutputSchema is not JsonNode jn)
                            return response;

                        if (jn.GetValueKind() != JsonValueKind.Object)
                            return response;

                        if (jn[JsonSchema.Type]?.GetValue<string>() != JsonSchema.Object)
                            return response;

                        response.OutputSchema = jn.ToJsonElement();
                        return response;
                    })
                    .ToArray();
                _logger.LogDebug("{0} System tools listed.", result.Length);

                return result
                    .Log(_logger)
                    .Pack(request.RequestID)
                    .TaskFromResult();
            }
            catch (Exception ex)
            {
                return ResponseData<ResponseListTool[]>.Error(request.RequestID, $"Failed to list system tools. Exception: {ex}")
                    .Log(_logger, "RunListSystemTool", ex)
                    .TaskFromResult();
            }
        }
    }
}
