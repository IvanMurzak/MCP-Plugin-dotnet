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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Server.Strategy;
using com.IvanMurzak.McpPlugin.Server.Tests.Infrastructure;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;
using Xunit;
using Xunit.Abstractions;
using Version = com.IvanMurzak.McpPlugin.Common.Version;

namespace com.IvanMurzak.McpPlugin.Server.Tests
{
    /// <summary>
    /// DEV-354: what the plugin sends must fit the server's SignalR reader (64 levels of objects and arrays), which fails
    /// on the whole message and drops the plugin's connection. A real plugin and a real server: a tool result, a deferred
    /// completion and a tool schema nested too deep reach the agent as an error (or a missing tool), never as a reconnect.
    /// </summary>
    [Collection("McpPlugin.Server")]
    public sealed class DeepPayloadOverHttpTests
    {
        static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);
        readonly ITestOutputHelper _output;

        public DeepPayloadOverHttpTests(ITestOutputHelper output) => _output = output;

        static JsonNode Nested(int levels) => JsonNode.Parse(new string('[', levels) + new string(']', levels))!;

        [AiToolType]
        public static class Tools
        {
            [AiTool("deep-result", "Returns arrays nested `levels` deep")]
            public static JsonNode DeepResult(int levels) => Nested(levels);
        }

        /// <summary>A deferred tool: answers Processing, then completes with structured content nested `levels` deep.</summary>
        static ProxyTool Deferred(Func<IMcpPlugin> plugin) => new ProxyTool("deferred-deep", null, "Completes later", null, null,
            JsonNode.Parse("{\"type\":\"object\",\"properties\":{\"levels\":{\"type\":\"integer\"}},\"required\":[\"levels\"]}"), null,
            null, null, null, null,
            (requestId, arguments, cancellationToken) =>
            {
                var levels = arguments!["levels"].GetInt32();
                _ = Task.Run(async () =>
                {
                    await Task.Delay(100);
                    await plugin().McpManagerHub.NotifyToolRequestCompleted(new RequestToolCompletedData
                    {
                        RequestId = requestId,
                        Result = ResponseCallTool.SuccessStructured(Nested(levels)).SetRequestID(requestId)
                    });
                });
                return Task.FromResult(ResponseCallTool.Processing().SetRequestID(requestId));
            });

        /// <summary>A tool whose input schema is nested `levels` deep.</summary>
        static ProxyTool DeepSchema(string name, int levels)
        {
            // {"type":"object","properties":{"x": arrays of arrays of strings}}: two levels around the property.
            JsonNode property = new JsonObject { ["type"] = "string" };
            for (var i = 3; i < levels; i++)
                property = new JsonObject { ["type"] = "array", ["items"] = property };
            var schema = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["x"] = property } };
            return new ProxyTool(name, null, "A deep schema", null, null, schema, null, null, null, null, null,
                (requestId, _, _) => Task.FromResult(ResponseCallTool.Success("ok").SetRequestID(requestId)));
        }

        async Task Run(Func<ToolCallClient, Func<string?>, Task> test, params IRunTool[] extraTools)
        {
            await using var host = await NoneAuthMcpHost.StartAsync();
            using var client = new ToolCallClient(host);
            var projectRoot = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mcpplugin-deep-" + Guid.NewGuid().ToString("N"))).FullName;
            IMcpPlugin? built = null;
            var builder = new McpPluginBuilder(new Version { Api = Consts.ApiVersion, Plugin = "0.0.0-test", Environment = "test-engine" })
                .WithConfig(config =>
                {
                    config.Host = host.BaseUrl;
                    config.ProjectRootPath = projectRoot;
                    config.GenerateSkillFiles = false;
                })
                .AddLogging(logging => logging.SetMinimumLevel(LogLevel.Information).AddProvider(new OutputLoggerProvider(_output)))
                .WithTools(typeof(Tools))
                .AddTool("deferred-deep", Deferred(() => built!));
            foreach (var tool in extraTools)
                builder.AddTool(tool.Name, tool);
            using var plugin = built = builder.Build(new Reflector());
            try
            {
                await plugin.Connect(CancellationToken.None);
                var until = DateTime.UtcNow + Wait;
                while (plugin.VersionHandshakeStatus?.Compatible != true && DateTime.UtcNow < until)
                    await Task.Delay(50);
                (plugin.VersionHandshakeStatus?.Compatible).ShouldBe(true);

                string? Connection() => host.Services.GetRequiredService<IMcpConnectionStrategy>().ResolveConnectionId(null, 0);
                await test(client, Connection);
            }
            finally
            {
                await plugin.Disconnect();
                try { Directory.Delete(projectRoot, recursive: true); } catch (IOException) { }
            }
        }

        const int Max = SendDepthGuard.MaxLevels;

        [Fact]
        public Task AToolResultTooDeep_IsAnErrorSayingTheToolRan_AndTheConnectionStays() => Run(async (client, connection) =>
        {
            var before = connection().ShouldNotBeNull();

            // A tool's value is wrapped in {"result": value}: one level more.
            var (isError, text) = await client.CallAsync("deep-result", new { levels = Max - 1 });
            _output.WriteLine($"tools/call deep-result levels={Max - 1} -> isError={isError}");
            isError.ShouldBeFalse(text);

            (isError, text) = await client.CallAsync("deep-result", new { levels = 62 }); // DEV-351's case
            _output.WriteLine($"tools/call deep-result levels=62 -> isError={isError} text={text}");
            isError.ShouldBeTrue();
            text.ShouldStartWith($"Tool 'deep-result' ran, but its result is nested deeper than {Max} levels");

            (isError, text) = await client.CallAsync("deep-result", new { levels = Max });
            isError.ShouldBeTrue();
            text.ShouldStartWith("Tool 'deep-result' ran, but");

            connection().ShouldBe(before, "the plugin must not have reconnected");
        });

        [Fact]
        public Task ADeferredResultTooDeep_IsAnError_AndTheConnectionStays() => Run(async (client, connection) =>
        {
            var before = connection().ShouldNotBeNull();

            var (isError, text) = await client.CallAsync("deferred-deep", new { levels = Max - 1 });
            _output.WriteLine($"tools/call deferred-deep levels={Max - 1} -> isError={isError}");
            isError.ShouldBeFalse(text);

            (isError, text) = await client.CallAsync("deferred-deep", new { levels = 62 });
            _output.WriteLine($"tools/call deferred-deep levels=62 -> isError={isError} text={text}");
            isError.ShouldBeTrue();
            text.ShouldStartWith($"The tool ran, but its result is nested deeper than {Max} levels");

            connection().ShouldBe(before, "the plugin must not have reconnected");
        });

        [Fact]
        public Task AToolWhoseSchemaIsTooDeep_IsNotListed_AndTheOthersWork() => Run(async (client, connection) =>
        {
            var before = connection().ShouldNotBeNull();

            var list = await client.RawAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 2, method = "tools/list", @params = new { } }));
            var names = list["result"]!["tools"]!.AsArray().Select(tool => tool!["name"]!.GetValue<string>()).ToArray();
            _output.WriteLine("tools/list -> " + string.Join(", ", names));
            names.ShouldContain("schema-at-limit");
            names.ShouldContain("deep-result");
            names.ShouldNotContain("deep-schema");

            var (isError, text) = await client.CallAsync("schema-at-limit", new { });
            isError.ShouldBeFalse(text);

            connection().ShouldBe(before, "the plugin must not have reconnected");
        }, DeepSchema("schema-at-limit", Max), DeepSchema("deep-schema", Max + 1));

        sealed class OutputLoggerProvider : ILoggerProvider
        {
            readonly ITestOutputHelper _output;
            public OutputLoggerProvider(ITestOutputHelper output) => _output = output;
            public ILogger CreateLogger(string categoryName) => new Logger(_output, categoryName);
            public void Dispose() { }

            sealed class Logger : ILogger
            {
                readonly ITestOutputHelper _output;
                readonly string _category;
                public Logger(ITestOutputHelper output, string category) { _output = output; _category = category; }
                public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
                public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;
                public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                {
                    try { _output.WriteLine($"[plugin {logLevel}] {_category.Split('.').Last()}: {formatter(state, exception)}{(exception == null ? "" : " | " + exception.GetType().Name + ": " + exception.Message)}"); }
                    catch (InvalidOperationException) { } // the test has finished
                }
            }
        }
    }
}
