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
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Hub.Client;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Server.Strategy;
using com.IvanMurzak.McpPlugin.Server.Tools;
using com.IvanMurzak.McpPlugin.Server.Tests.Infrastructure;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Shouldly;
using Xunit;
using Version = com.IvanMurzak.McpPlugin.Common.Version;

namespace com.IvanMurzak.McpPlugin.Server.Tests
{
    /// <summary>
    /// What an agent gets from a real plugin through the real server and transports: null arguments, blobs, the errors of
    /// resources, JSON arguments, cancellation of every kind of request.
    /// </summary>
    [Collection("McpPlugin.Server")]
    public sealed class ReflectedRequestsOverHttpTests
    {
        static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);
        static readonly byte[] Bytes = { 0, 1, 2, 0xFB, 0xFF, 0x80, (byte)'"', (byte)'\n' };
        static int _reads;
        static TaskCompletionSource<CancellationToken> _started = null!;

        [AiToolType]
        public static class Tools
        {
            [AiTool("optional", "Optional arguments")]
            public static string Optional(int count = 7, string text = "dflt", string? note = null, int? limit = null)
                => $"{count}|{text}|{note ?? "null"}|{limit?.ToString() ?? "null"}";

            [AiTool("json", "Any JSON")]
            public static string Json(JsonNode node, JsonValue? value = null, JsonElement element = default)
                => $"{node?.ToJsonString() ?? "null"}|{value?.ToJsonString() ?? "null"}|{element.ValueKind}";

            [AiTool("system-json", "Any JSON", ToolType = McpToolType.System)]
            public static string SystemJson(JsonNode node) => node.ToJsonString();

            [AiTool("waits", "Waits")]
            public static async Task<string> Waits(int a = 1, CancellationToken cancellationToken = default) => await Until(cancellationToken) + a;

            [AiTool("value-task", "ValueTask")]
            public static async ValueTask<int> ValueTask() { await Task.Yield(); return 5; }
        }

        [AiPromptType]
        public static class Prompts
        {
            [AiPrompt(Name = "prompt", Role = Role.User)]
            [Description("Optional arguments")]
            public static string Optional(int count = 7, string? note = null) => $"{count}|{note ?? "null"}";

            [AiPrompt(Name = "json", Role = Role.User)]
            [Description("Any JSON")]
            public static string Json(JsonNode node) => node.ToJsonString();

            [AiPrompt(Name = "waits", Role = Role.User)]
            [Description("Waits")]
            public static Task<string> Waits(CancellationToken cancellationToken) => Until(cancellationToken);

            [AiPrompt(Name = "throws", Role = Role.User)]
            [Description("Throws")]
            public static string Throws() => throw new InvalidOperationException("the scene is not loaded");

            [AiPrompt(Name = "no-image", Role = Role.User)]
            [Description("An image without data")]
            public static ResponseGetPrompt NoImage() => ResponseGetPrompt.Success(new ResponsePromptMessage { Content = new ContentBlock { Type = "image" } });

            // Answers as a plugin before ErrorKind does.
            [AiPrompt(Name = "returns-error", Role = Role.User)]
            [Description("Returns an error")]
            public static ResponseGetPrompt ReturnsError() => ResponseGetPrompt.Error("the project is closed");
        }

        [AiResourceType]
        public static class Resources
        {
            [AiResource(Route = "t://blob", Name = "blob", MimeType = "application/octet-stream", ListResources = nameof(List)), Description("d")]
            public static ResponseResourceContent[] Blob(string uri) => new[] { ResponseResourceContent.CreateBlob(uri, Convert.ToBase64String(Bytes), "application/octet-stream") };

            [AiResource(Route = "t://not-base64", Name = "not-base64", ListResources = nameof(List)), Description("d")]
            public static ResponseResourceContent[] NotBase64(string uri) => new[] { ResponseResourceContent.CreateBlob(uri, "***") };

            [AiResource(Route = "t://throws", Name = "throws", ListResources = nameof(List)), Description("d")]
            public static ResponseResourceContent[] Throws(string uri) { Interlocked.Increment(ref _reads); throw new InvalidOperationException("the scene is not loaded"); }

            [AiResource(Route = "t://waits", Name = "waits", ListResources = nameof(List)), Description("d")]
            public static ResponseResourceContent[] Waits(string uri, CancellationToken cancellationToken) // blocks: the cancel must still arrive
            {
                _started.SetResult(cancellationToken);
                cancellationToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(60));
                return Array.Empty<ResponseResourceContent>();
            }

            public static ResponseListResource[] List(CancellationToken cancellationToken) => Array.Empty<ResponseListResource>();
        }

        static async Task<string> Until(CancellationToken cancellationToken)
        {
            _started.SetResult(cancellationToken);
            await Task.Delay(TimeSpan.FromSeconds(60), cancellationToken);
            return "not cancelled";
        }

        static async Task Run(Func<NoneAuthMcpHost, Func<string, object, Task<JsonNode>>, Task> test)
        {
            await using var host = await NoneAuthMcpHost.StartAsync();
            using var client = new ToolCallClient(host);
            var projectRoot = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mcpplugin-reflected-" + Guid.NewGuid().ToString("N"))).FullName;
            using var plugin = new McpPluginBuilder(new Version { Api = Consts.ApiVersion, Plugin = "0.0.0-test", Environment = "test-engine" })
                .WithConfig(config =>
                {
                    config.Host = host.BaseUrl;
                    config.ProjectRootPath = projectRoot;
                    config.GenerateSkillFiles = false;
                })
                .WithTools(typeof(Tools))
                .WithPrompts(typeof(Prompts))
                .WithResources(typeof(Resources))
                .Build(new Reflector());
            try
            {
                await plugin.Connect(CancellationToken.None);
                var until = DateTime.UtcNow + Wait;
                while (plugin.VersionHandshakeStatus?.Compatible != true && DateTime.UtcNow < until)
                    await Task.Delay(50);
                (plugin.VersionHandshakeStatus?.Compatible).ShouldBe(true);

                var id = 100;
                await test(host, (method, @params) => client.RawAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = id++, method, @params })).WaitAsync(TimeSpan.FromSeconds(60)));
            }
            finally
            {
                await plugin.Disconnect();
                try { Directory.Delete(projectRoot, recursive: true); } catch (IOException) { }
            }
        }

        static string Text(JsonNode response) => response["result"]!["content"]![0]!["text"]!.GetValue<string>();
        static JsonNode Content(JsonNode response) => response["result"]!["contents"]![0]!;

        [Fact]
        public Task NullForAnOptionalArgument_CountsAsNotGiven() => Run(async (_, send) =>
        {
            var nulls = JsonNode.Parse("{\"count\":null,\"text\":null,\"note\":null,\"limit\":null}");
            Text(await send("tools/call", new { name = "optional", arguments = nulls })).ShouldBe("{\"result\":\"7|dflt|null|null\"}");

            var prompt = await send("prompts/get", new { name = "prompt", arguments = JsonNode.Parse("{\"count\":null,\"note\":null}") });
            prompt["result"]!["messages"]![0]!["content"]!["text"]!.GetValue<string>().ShouldBe("7|null");
        });

        [Fact]
        public Task AJsonArgument_IsAnyValue() => Run(async (_, send) =>
        {
            foreach (var (arguments, expected) in new[]
            {
                ("{\"node\":1.50,\"value\":\"text\",\"element\":null}", "1.50|\"text\"|Null"),
                ("{\"node\":\"text\",\"value\":true}", "\"text\"|true|Undefined"),
                ("{\"node\":{\"a\":[null]},\"value\":null}", "{\"a\":[null]}|null|Undefined"),
            })
                JsonNode.Parse(Text(await send("tools/call", new { name = "json", arguments = JsonNode.Parse(arguments) })))!["result"]!.GetValue<string>().ShouldBe(expected);
        });

        [Fact]
        public Task AValueTask_IsAwaited() => Run(async (_, send) =>
            Text(await send("tools/call", new { name = "value-task", arguments = new { } })).ShouldBe("{\"result\":5}"));

        [Fact]
        public Task ABlob_IsBase64() => Run(async (_, send) =>
        {
            var content = Content(await send("resources/read", new { uri = "t://blob" }));
            content["blob"]!.GetValue<string>().ShouldBe(Convert.ToBase64String(Bytes));
            content["mimeType"]!.GetValue<string>().ShouldBe("application/octet-stream");
            content["uri"]!.GetValue<string>().ShouldBe("t://blob");

            Content(await send("resources/read", new { uri = "t://not-base64" }))["text"]!.GetValue<string>().ShouldContain("not base64");
        });

        [Fact]
        public Task AnErrorOfAResource_ReachesTheAgent_AfterOneRead() => Run(async (_, send) =>
        {
            _reads = 0;
            Content(await send("resources/read", new { uri = "t://throws" }))["text"]!.GetValue<string>().ShouldBe("Failed to read the resource: the scene is not loaded");
            _reads.ShouldBe(1);

            var text = Content(await send("resources/read", new { uri = "no://such" }))["text"]!.GetValue<string>();
            text.ShouldContain("No route matches the URI: no://such");
            text.ShouldNotContain("retries");
        });

        [Theory]
        [InlineData("{\"name\":\"prompt\",\"arguments\":{\"count\":\"many\"}}", -32602, "Parameter validation failed for prompt 'prompt':", "'count'")]
        [InlineData("{\"name\":\"no-such\",\"arguments\":{}}", -32602, "Prompt with Name 'no-such' not found.", "")]
        [InlineData("{\"name\":\"throws\",\"arguments\":{}}", -32603, "Prompt execution failed for 'throws': the scene is not loaded", "")]
        [InlineData("{\"name\":\"returns-error\",\"arguments\":{}}", -32603, "the project is closed", "")]
        [InlineData("{\"name\":\"no-image\",\"arguments\":{}}", -32603, "[Error] The answer of prompt 'no-image' cannot be sent:", "Image content block is missing Data.")]
        public Task AnErrorOfAPrompt_IsAnErrorWithTheReason(string @params, int code, string message, string also) => Run(async (_, send) =>
        {
            var response = await send("prompts/get", JsonNode.Parse(@params)!);

            response["result"].ShouldBeNull();
            response["error"]!["code"]!.GetValue<int>().ShouldBe(code);
            response["error"]!["message"]!.GetValue<string>().ShouldStartWith(message);
            response["error"]!["message"]!.GetValue<string>().ShouldContain(also);
        });

        /// <summary>One level more would break the plugin's SignalR reader, which drops the connection.</summary>
        [Fact]
        public Task ArgumentsNestedToTheLimit_Arrive_AndDeeperOnesAreRefusedUnsent() => Run(async (host, send) =>
        {
            const int max = JsonDepthValidation.MaxArgumentLevels;
            static string Nested(int levels) => new string('[', levels) + new string(']', levels);
            static JsonNode Call(int levels) => JsonNode.Parse($"{{\"name\":\"json\",\"arguments\":{{\"node\":{Nested(levels)}}}}}")!;
            string? Connection() => host.Services.GetRequiredService<IMcpConnectionStrategy>().ResolveConnectionId(null, 0);
            using var http = new HttpClient();
            async Task<(int Status, string Body)> Rest(string path, int levels)
            {
                using var response = await http.PostAsync(host.BaseUrl + path, new StringContent($"{{\"node\":{Nested(levels)}}}", Encoding.UTF8, "application/json"));
                return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
            }
            var connection = Connection().ShouldNotBeNull();

            Text(await send("tools/call", Call(max))).ShouldContain(Nested(max));
            var refused = await send("tools/call", Call(max + 1));
            refused["result"]!["isError"]!.GetValue<bool>().ShouldBeTrue();
            Text(refused).ShouldStartWith($"[invalid_params] Invalid params for tool 'json': argument 'node' is nested deeper than {max} levels");

            (await send("prompts/get", Call(max)))["result"]!["messages"]![0]!["content"]!["text"]!.GetValue<string>().ShouldBe(Nested(max));
            var error = (await send("prompts/get", Call(max + 1)))["error"]!;
            error["code"]!.GetValue<int>().ShouldBe(-32602);
            error["message"]!.GetValue<string>().ShouldContain($"prompt 'json': argument 'node' is nested deeper than {max} levels");

            foreach (var path in new[] { "/api/tools/json", "/api/system-tools/system-json" })
            {
                var (status, body) = await Rest(path, max);
                status.ShouldBe(200, body);
                body.ShouldContain(Nested(max));
                // A REST body holds a deeper value than an MCP message does.
                foreach (var levels in new[] { max + 1, max + 3 })
                {
                    (status, body) = await Rest(path, levels);
                    status.ShouldBe(400, body);
                    body.ShouldContain("[invalid_params]");
                }
            }

            Connection().ShouldBe(connection, "the plugin must not have reconnected");
        });

        /// <summary>The server's own "not found" (no plugin of the pinned project) says nothing about the params.</summary>
        [Fact]
        public async Task AnErrorOfTheServer_IsNoInvalidParams()
        {
            var prompts = new Mock<IClientPromptHub>();
            prompts.Setup(x => x.RunGetPrompt(It.IsAny<RequestGetPrompt>()))
                .ReturnsAsync(ResponseData<ResponseGetPrompt>.Error("id", "The project is not connected.", ResponseErrorKind.NotFound));
            await using var host = await NoneAuthMcpHost.StartAsync(services => services.AddSingleton(prompts.Object));
            using var client = new ToolCallClient(host);

            var error = (await client.RawAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"prompts/get\",\"params\":{\"name\":\"prompt\"}}"))["error"]!;
            error["code"]!.GetValue<int>().ShouldBe(-32603);
            error["message"]!.GetValue<string>().ShouldBe("The project is not connected.");
        }

        [Fact]
        public Task APromptWithoutArguments_NeedsNone() => Run(async (_, send) =>
            (await send("prompts/get", new { name = "prompt" }))["result"]!["messages"]![0]!["content"]!["text"]!.GetValue<string>().ShouldBe("7|null"));

        [Fact]
        public Task ACancellationToken_IsNoArgument() => Run(async (_, send) =>
        {
            var tools = (await send("tools/list", new { }))["result"]!["tools"]!.AsArray();
            tools.Single(t => t!["name"]!.GetValue<string>() == "waits")!["inputSchema"]!.ToJsonString().ShouldNotContain("ancellation");
            var prompts = (await send("prompts/list", new { }))["result"]!["prompts"]!.AsArray();
            (prompts.Single(p => p!["name"]!.GetValue<string>() == "waits")!["arguments"]?.AsArray().Count ?? 0).ShouldBe(0);
        });

        [Theory]
        [InlineData("tools/call", "{\"name\":\"waits\",\"arguments\":{}}")]
        [InlineData("prompts/get", "{\"name\":\"waits\",\"arguments\":{}}")]
        [InlineData("resources/read", "{\"uri\":\"t://waits\"}")]
        public Task ACancelledRequest_FiresTheMethodsToken(string method, string @params) => Run(async (host, _) =>
        {
            _started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            var session = await host.HandshakeAsync(http);
            var request = Task.Run(async () =>
            {
                try { await host.PostAsync(http, session, new { jsonrpc = "2.0", id = 7, method, @params = JsonNode.Parse(@params) }); }
                catch (Exception) { } // a cancelled request has no answer
            });

            var token = await _started.Task.WaitAsync(Wait);
            token.CanBeCanceled.ShouldBeTrue();
            token.IsCancellationRequested.ShouldBeFalse();

            await host.PostAsync(http, session, new { jsonrpc = "2.0", method = "notifications/cancelled", @params = new { requestId = 7, reason = "test" } });
            var fired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (token.Register(() => fired.TrySetResult(true)))
                (await fired.Task.WaitAsync(Wait)).ShouldBeTrue();
            http.CancelPendingRequests();
            await request.WaitAsync(Wait);
        });
    }
}
