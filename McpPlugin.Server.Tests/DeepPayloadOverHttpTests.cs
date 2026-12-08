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
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Server.Strategy;
using com.IvanMurzak.McpPlugin.Server.Tests.Infrastructure;
using com.IvanMurzak.McpPlugin.Tests.Infrastructure;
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

            [AiTool("system-deep-result", "Returns arrays nested `levels` deep", ToolType = McpToolType.System)]
            public static JsonNode SystemDeepResult(int levels) => Nested(levels);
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

        Task Run(Func<ToolCallClient, Func<string?>, Task> test, params IRunTool[] extraTools)
            => Run((_, client, connection) => test(client, connection), extraTools);

        async Task Run(Func<NoneAuthMcpHost, ToolCallClient, Func<string?>, Task> test, params IRunTool[] extraTools)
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
                .AddLogging(logging => logging.SetMinimumLevel(LogLevel.Information).AddXunitTestOutput(_output))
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
                await test(host, client, Connection);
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
        public Task ASystemToolResultTooDeep_IsA500SayingTheToolRan_AndTheConnectionStays() => Run(async (host, _, connection) =>
        {
            var before = connection().ShouldNotBeNull();
            using var http = new HttpClient();
            async Task<(int Status, string Body)> Call(int levels)
            {
                using var response = await http.PostAsync(host.BaseUrl + "/api/system-tools/system-deep-result",
                    new StringContent($"{{\"levels\":{levels}}}", Encoding.UTF8, "application/json"));
                return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
            }

            var (status, body) = await Call(Max - 1);
            status.ShouldBe(200, body);

            (status, body) = await Call(62);
            _output.WriteLine($"POST /api/system-tools/system-deep-result levels=62 -> {status} {body}");
            status.ShouldBe(500, body);
            body.ShouldContain("Tool 'system-deep-result' ran, but its result is nested deeper than");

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
    }
}
