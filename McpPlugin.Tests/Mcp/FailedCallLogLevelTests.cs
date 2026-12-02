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
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Tests.Infrastructure;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Tests.Mcp
{
    /// <summary>
    /// DEV-368: a failed tool or prompt call is logged by its <see cref="ResponseErrorKind"/>: an error only when the
    /// fault is ours (<see cref="ResponseErrorKind.Internal"/>, or an unclassified <see cref="ResponseErrorKind.None"/>),
    /// a warning when the request caused it (a refused call, an unknown tool, a tool rejecting its input).
    /// </summary>
    [Collection("McpPlugin")]
    public class FailedCallLogLevelTests
    {
        static readonly IReadOnlyDictionary<string, JsonElement> EmptyArgs = new Dictionary<string, JsonElement>();

        public static class Tools
        {
            public static string Rejects() => throw new InvalidOperationException("the agent asked for something impossible");
            public static string Faults() => throw new NullReferenceException("a bug in the plugin");
            public static int Typed(int count) => count;
            // A delegate: System.Text.Json cannot serialize it, so the call fails after the tool succeeded.
            public static Action Unserializable() => () => { };
        }

        static RunTool Tool(string method, ILogger logger)
            => RunTool.CreateFromStaticMethod(new Reflector(), logger, method, typeof(Tools).GetMethod(method)!, title: method);

        static McpToolManager Manager(CapturingLogger logger, params string[] methods)
        {
            var tools = new ToolRunnerCollection(new Reflector(), NullLogger.Instance);
            foreach (var method in methods)
                tools[method] = Tool(method, logger);
            return new McpToolManager(new TypedLogger<McpToolManager>(logger), new Reflector(), tools);
        }

        static void ShouldLogOnlyWarnings(CapturingLogger logger)
        {
            logger.Warnings.ShouldNotBeEmpty();
            logger.AtOrAbove(LogLevel.Error).ShouldBeEmpty();
        }

        [Fact]
        public async Task RunTool_ToolRejectsTheRequest_LogsWarning()
        {
            var logger = new CapturingLogger();

            var response = await Tool(nameof(Tools.Rejects), logger).Run("request-1", EmptyArgs);

            response.ErrorKind.ShouldBe(ResponseErrorKind.BadRequest);
            ShouldLogOnlyWarnings(logger);
            logger.Warnings.ShouldContain(m => m.StartsWith("Tool execution failed for 'Rejects'"));
        }

        [Fact]
        public async Task RunTool_FrameworkFault_LogsError()
        {
            var logger = new CapturingLogger();

            var response = await Tool(nameof(Tools.Faults), logger).Run("request-1", EmptyArgs);

            response.ErrorKind.ShouldBe(ResponseErrorKind.Internal);
            logger.AtOrAbove(LogLevel.Error).ShouldContain(m => m.StartsWith("Tool execution failed for 'Faults'"));
        }

        // The gap DEV-368 closes: the tool succeeded, its result could not be serialized. Ours: an error.
        [Fact]
        public async Task RunTool_UnserializableResult_LogsError()
        {
            var logger = new CapturingLogger();

            var response = await Tool(nameof(Tools.Unserializable), logger).Run("request-1", EmptyArgs);

            response.ErrorKind.ShouldBe(ResponseErrorKind.Internal);
            logger.AtOrAbove(LogLevel.Error).ShouldContain(m => m.StartsWith("Tool execution failed for 'Unserializable'"));
        }

        [Fact]
        public async Task RunTool_ArgumentsThatDoNotBind_LogWarning()
        {
            var logger = new CapturingLogger();
            var args = new Dictionary<string, JsonElement> { ["count"] = JsonSerializer.SerializeToElement("not a number") };

            var response = await Tool(nameof(Tools.Typed), logger).Run("request-1", args);

            response.ErrorKind.ShouldBe(ResponseErrorKind.BadRequest);
            ShouldLogOnlyWarnings(logger);
            logger.Warnings.ShouldContain(m => m.StartsWith("Parameter validation failed for tool 'Typed'"));
        }

        [Fact]
        public async Task RunTool_EmptyRequestId_LogsWarning()
        {
            var logger = new CapturingLogger();

            var response = await Tool(nameof(Tools.Typed), logger).Run(" ", EmptyArgs);

            response.ErrorKind.ShouldBe(ResponseErrorKind.BadRequest);
            ShouldLogOnlyWarnings(logger);
        }

        [Fact]
        public async Task ToolManager_UnknownTool_LogsWarning()
        {
            var logger = new CapturingLogger();

            var response = await Manager(logger).RunCallTool(new RequestCallTool("request-1", "missing", EmptyArgs));

            response.ErrorKind.ShouldBe(ResponseErrorKind.NotFound);
            ShouldLogOnlyWarnings(logger);
            logger.Warnings.ShouldContain(m => m.Contains("Tool with Name 'missing' not found."));
        }

        [Fact]
        public async Task ToolManager_RefusedCall_LogsItsResponseAsWarning()
        {
            var logger = new CapturingLogger();

            await Manager(logger, nameof(Tools.Rejects)).RunCallTool(new RequestCallTool("request-1", nameof(Tools.Rejects), EmptyArgs));

            ShouldLogOnlyWarnings(logger);
            logger.Warnings.ShouldContain(m => m.StartsWith("Error Response to AI:"));
        }

        [Fact]
        public async Task ToolManager_InternalFault_LogsItsResponseAsError()
        {
            var logger = new CapturingLogger();

            await Manager(logger, nameof(Tools.Unserializable)).RunCallTool(new RequestCallTool("request-1", nameof(Tools.Unserializable), EmptyArgs));

            logger.AtOrAbove(LogLevel.Error).ShouldContain(m => m.StartsWith("Error Response to AI:"));
            logger.Warnings.ShouldNotContain(m => m.StartsWith("Error Response to AI:"));
        }

        [Theory]
        [InlineData(ResponseErrorKind.Internal, LogLevel.Error)]
        [InlineData(ResponseErrorKind.None, LogLevel.Error)]
        [InlineData(ResponseErrorKind.BadRequest, LogLevel.Warning)]
        [InlineData(ResponseErrorKind.NotFound, LogLevel.Warning)]
        [InlineData(ResponseErrorKind.Conflict, LogLevel.Warning)]
        [InlineData(ResponseErrorKind.Timeout, LogLevel.Warning)]
        [InlineData(ResponseErrorKind.Unavailable, LogLevel.Warning)]
        public void ResponseLogs_ChooseTheLevelByErrorKind(ResponseErrorKind kind, LogLevel expected)
        {
            var callTool = new CapturingLogger();
            ResponseCallTool.Error("failed", kind).Log(callTool);
            var prompt = new CapturingLogger();
            ResponseGetPrompt.Error("failed", kind).Log(prompt);
            var data = new CapturingLogger();
            ResponseData<string>.Error("request-1", "failed", kind).Log(data);

            foreach (var logger in new[] { callTool, prompt, data })
            {
                logger.AtOrAbove(LogLevel.Warning).Count.ShouldBe(1);
                logger.AtOrAbove(LogLevel.Error).Count.ShouldBe(expected == LogLevel.Error ? 1 : 0);
                logger.Warnings.Count.ShouldBe(expected == LogLevel.Warning ? 1 : 0);
            }
        }

        [Theory]
        [InlineData(typeof(ArgumentException), LogLevel.Warning)]
        [InlineData(typeof(ApplicationException), LogLevel.Error)]
        public async Task SystemToolManager_LogsAThrowingToolByItsKind(Type exceptionType, LogLevel expected)
        {
            var logger = new CapturingLogger();
            var tools = new SystemToolRunnerCollection(new Reflector(), NullLogger.Instance);
            var exception = (Exception)Activator.CreateInstance(exceptionType, "thrown")!;
            tools["throws"] = new ThrowingTool(exception);
            var manager = new McpSystemToolManager(new TypedLogger<McpSystemToolManager>(logger), tools);

            await manager.RunSystemTool(new RequestCallTool("request-1", "throws", EmptyArgs));

            logger.AtOrAbove(LogLevel.Error).Count.ShouldBe(expected == LogLevel.Error ? 1 : 0);
            logger.Warnings.Count.ShouldBe(expected == LogLevel.Warning ? 1 : 0);
        }

        sealed class ThrowingTool : IRunTool
        {
            readonly Exception _exception;
            public ThrowingTool(Exception exception) => _exception = exception;
            public string Name => "throws";
            public string? Title => null;
            public string? Description => null;
            public string? SkillDescription => null;
            public string? SkillBody => null;
            public System.Text.Json.Nodes.JsonNode? InputSchema => null;
            public System.Text.Json.Nodes.JsonNode? OutputSchema => null;
            public bool Visible { get; set; } = true;
            public bool? ReadOnlyHint => null;
            public bool? DestructiveHint => null;
            public bool? IdempotentHint => null;
            public bool? OpenWorldHint => null;
            public int TokenCount => 0;
            public Task<ResponseCallTool> Run(string requestId, IReadOnlyDictionary<string, JsonElement>? namedParameters, System.Threading.CancellationToken cancellationToken = default)
                => Task.FromException<ResponseCallTool>(_exception);
        }

        public static class Prompts
        {
            public static string Greet(int count) => $"hello {count}";
            public static string Faults() => throw new NullReferenceException("a bug in the plugin");
            public static string Stops()
            {
                ToolCallCancellation.Token.ThrowIfCancellationRequested();
                return "ran";
            }
        }

        [Fact]
        public async Task RunPrompt_CancelledByItsCaller_OrWithoutRequestId_IsNotLoggedAsAnError()
        {
            var logger = new CapturingLogger();
            var stops = RunPrompt.CreateFromStaticMethod(new Reflector(), "stops", logger, typeof(Prompts).GetMethod(nameof(Prompts.Stops))!);
            var cancelled = await ToolCallCancellation.RunWith(new CancellationToken(canceled: true), () => stops.Run("request-1", EmptyArgs));
            cancelled.ErrorKind.ShouldBe(ResponseErrorKind.BadRequest);
            cancelled.Log(logger); // as McpPromptManager.RunGetPrompt logs the answer

            var greet = RunPrompt.CreateFromStaticMethod(new Reflector(), "greet", logger, typeof(Prompts).GetMethod(nameof(Prompts.Greet))!);
            var withoutRequestId = await greet.Run(string.Empty, EmptyArgs);
            withoutRequestId.ErrorKind.ShouldBe(ResponseErrorKind.BadRequest);
            withoutRequestId.Log(logger);

            ShouldLogOnlyWarnings(logger);
        }

        [Fact]
        public async Task RunPrompt_ArgumentsThatDoNotBind_LogWarning_AndAFault_LogsError()
        {
            var refused = new CapturingLogger();
            var prompt = RunPrompt.CreateFromStaticMethod(new Reflector(), "greet", refused, typeof(Prompts).GetMethod(nameof(Prompts.Greet))!);
            var response = await prompt.Run("request-1", new Dictionary<string, JsonElement> { ["count"] = JsonSerializer.SerializeToElement("not a number") });
            response.ErrorKind.ShouldBe(ResponseErrorKind.BadRequest);
            ShouldLogOnlyWarnings(refused);

            var faulted = new CapturingLogger();
            var faulting = RunPrompt.CreateFromStaticMethod(new Reflector(), "faults", faulted, typeof(Prompts).GetMethod(nameof(Prompts.Faults))!);
            response = await faulting.Run("request-1", EmptyArgs);
            response.ErrorKind.ShouldBe(ResponseErrorKind.Internal);
            faulted.AtOrAbove(LogLevel.Error).ShouldNotBeEmpty();
        }
    }
}
