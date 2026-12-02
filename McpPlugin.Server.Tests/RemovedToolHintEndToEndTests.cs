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
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Server.Tests.Infrastructure;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Server.Tests
{
    /// <summary>
    /// DEV-370 end to end: a real <see cref="McpToolManager"/> with a removed-tool hint behind a real SignalR plugin.
    /// MCP and the direct HTTP endpoint both show the hint (HTTP 404); an unknown tool without one keeps the generic answer.
    /// </summary>
    [Collection("McpPlugin.Server")]
    public sealed class RemovedToolHintEndToEndTests
    {
        const string Hint = "Tool 'gameobject-find' was removed; use 'rql-query' instead.";

        [Theory]
        [InlineData("gameobject-find", Hint)]
        [InlineData("missing", "Tool with Name 'missing' not found.")]
        public async Task UnknownTool_AnswersItsHintOrTheGenericMessage_OnMcpAndHttp(string tool, string expected)
        {
            await using var host = await NoneAuthMcpHost.StartAsync();
            using var client = new ToolCallClient(host);
            var manager = new McpToolManager(NullLogger<McpToolManager>.Instance, new Reflector(), new ToolRunnerCollection(new Reflector(), NullLogger.Instance));
            manager.RemovedTools.Add("gameobject-find", "'rql-query'");
            await using var editor = client.Plugin("editor", "Unity 6", onCall: (_, request) => manager.RunCallTool(request));
            await editor.StartAsync();

            var (status, body) = await client.RestAsync(tool, "{}");
            status.ShouldBe(404);
            body!["error"]!.GetValue<string>().ShouldBe(expected);

            var (isError, text) = await client.CallAsync(tool, new { });
            isError.ShouldBeTrue();
            text.ShouldBe(expected);
        }
    }
}
