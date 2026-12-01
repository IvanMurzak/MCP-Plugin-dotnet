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
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Hub.Client;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Tests.Mcp
{
    /// <summary>
    /// A <see cref="CancellationToken"/> parameter is no argument of the agent: it is in no schema and receives the request's token.
    /// <see cref="ValueTask"/> results are awaited like tasks.
    /// </summary>
    [Collection("McpPlugin")]
    public class CancellationTokenParameterTests
    {
        static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
        static CancellationToken _got;
        static TaskCompletionSource<CancellationToken> _started = null!;

        public static class Methods
        {
            public static string Plain(int a, CancellationToken token) { _got = token; return "a" + a; }
            public static string Defaulted(int a, CancellationToken token = default) { _got = token; return "a" + a; }
            public static string Nullable(CancellationToken? token = null, int a = 1) { _got = token ?? default; return "a" + a; }
            public static string In(in CancellationToken token, int a = 1) { _got = token; return "a" + a; }
            public static ResponseCallTool Processing(CancellationToken token) { _got = token; return ResponseCallTool.Processing("later"); }
            public static string Only(CancellationToken token) { _got = token; return "only"; }

            public static async Task<string> Waits(CancellationToken token)
            {
                _started.SetResult(token);
                await Task.Delay(Timeout.Infinite, token);
                return "not cancelled";
            }
            public static async Task<ResponseResourceContent[]> Read(string uri, CancellationToken token)
            {
                _started.SetResult(token);
                await Task.Delay(Timeout.Infinite, token);
                return Array.Empty<ResponseResourceContent>();
            }
            public static ResponseListResource[] List(CancellationToken token) { _got = token; return Array.Empty<ResponseListResource>(); }

            public static ValueTask ValueVoid() => default;
            public static async ValueTask ValueVoidLater() => await Task.Yield();
            public static ValueTask<int> ValueNow() => new ValueTask<int>(5);
            public static async ValueTask<string> ValueLater() { await Task.Delay(20); return "later"; }
            public static async ValueTask<string> ValueThrows() { await Task.Yield(); throw new InvalidOperationException("boom"); }
            public static async ValueTask<int> ValueWaits(CancellationToken token) { await Task.Delay(Timeout.Infinite, token); return 1; }
        }

        static MethodInfo Method(string name) => typeof(Methods).GetMethod(name)!;
        static RunTool Tool(string name) => RunTool.CreateFromStaticMethod(new Reflector(), NullLogger.Instance, name, Method(name));
        static Dictionary<string, JsonElement> Args(string json) => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

        [Theory]
        [InlineData(nameof(Methods.Plain), "{\"type\":\"object\",\"properties\":{\"a\":{\"type\":\"integer\"}},\"required\":[\"a\"]}")]
        [InlineData(nameof(Methods.Defaulted), "{\"type\":\"object\",\"properties\":{\"a\":{\"type\":\"integer\"}},\"required\":[\"a\"]}")]
        [InlineData(nameof(Methods.Nullable), "{\"type\":\"object\",\"properties\":{\"a\":{\"type\":\"integer\"}}}")]
        [InlineData(nameof(Methods.In), "{\"type\":\"object\",\"properties\":{\"a\":{\"type\":\"integer\"}}}")]
        [InlineData(nameof(Methods.Only), "{\"type\":\"object\",\"additionalProperties\":false}")] // as a tool without parameters
        public void TheToken_IsInNoSchema(string name, string expected)
        {
            Tool(name).InputSchema!.ToJsonString().ShouldBe(expected);
            RunPrompt.CreateFromStaticMethod(new Reflector(), "p", NullLogger.Instance, Method(name)).InputSchema!.ToJsonString().ShouldBe(expected.Replace(",\"additionalProperties\":false", ""));
        }

        // What an agent sends under the parameter's name is ignored, as any argument the schema does not have.
        [Theory]
        [InlineData(nameof(Methods.Plain), "{\"a\":2}", "a2")]
        [InlineData(nameof(Methods.Plain), "{\"a\":2,\"token\":{\"x\":1}}", "a2")]
        [InlineData(nameof(Methods.Plain), "{\"a\":2,\"token\":null}", "a2")]
        [InlineData(nameof(Methods.Defaulted), "{\"a\":2,\"token\":\"text\"}", "a2")]
        [InlineData(nameof(Methods.Nullable), "{\"token\":5}", "a1")]
        [InlineData(nameof(Methods.In), "{\"a\":2,\"token\":{}}", "a2")]
        [InlineData(nameof(Methods.Only), "{}", "only")]
        [InlineData(nameof(Methods.Only), null, "only")]
        public async Task TheToken_IsTheRequests(string name, string? json, string expected)
        {
            using var source = new CancellationTokenSource();
            _got = default;
            var answer = await Tool(name).Run("r", json == null ? null : Args(json), source.Token);
            answer.StructuredContent!.ToJsonString().ShouldBe($"{{\"result\":\"{expected}\"}}", answer.GetMessage());
            _got.ShouldBe(source.Token);

            _got = default;
            var prompt = await RunPrompt.CreateFromStaticMethod(new Reflector(), "p", NullLogger.Instance, Method(name)).Run("r", json == null ? null : Args(json), source.Token);
            prompt.Messages.Single().Content.Text.ShouldBe(expected);
            _got.ShouldBe(source.Token);

            _got = default; // positional
            await Tool(name).Run("r", source.Token, name == nameof(Methods.Plain) || name == nameof(Methods.Defaulted) ? new object?[] { 1 } : Array.Empty<object?>());
            _got.ShouldBe(source.Token);
        }

        [Fact]
        public async Task ATokenPassedFromCode_Stays()
        {
            using var request = new CancellationTokenSource();
            using var own = new CancellationTokenSource();
            await Tool(nameof(Methods.Plain)).Run("r", request.Token, 1, own.Token);
            _got.ShouldBe(own.Token);

            (await Tool(nameof(Methods.Plain)).Run("r", request.Token, 1, "no token")).ErrorKind.ShouldBe(ResponseErrorKind.BadRequest);
        }

        [Fact]
        public async Task InsideACall_TheTokenIsTheCalls_OrBoth()
        {
            using var call = new CancellationTokenSource();
            await ToolCallCancellation.RunWith(call.Token, () => Tool(nameof(Methods.Plain)).Run("r", Args("{\"a\":1}")));
            _got.ShouldBe(call.Token);

            foreach (var cancelTheCall in new[] { true, false })
            {
                using var outer = new CancellationTokenSource();
                using var own = new CancellationTokenSource();
                _started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
                var running = ToolCallCancellation.RunWith(outer.Token, () => Tool(nameof(Methods.Waits)).Run("r", Args("{}"), own.Token));
                var token = await _started.Task.WaitAsync(Wait);
                token.IsCancellationRequested.ShouldBeFalse();
                (cancelTheCall ? outer : own).Cancel();
                token.IsCancellationRequested.ShouldBeTrue();
                (await running.WaitAsync(Wait)).Status.ShouldBe(ResponseStatus.Error);
            }
        }

        [Fact]
        public async Task AToolThatAnsweredProcessing_KeepsBothTokens()
        {
            using var call = new CancellationTokenSource();
            using var own = new CancellationTokenSource();
            (await ToolCallCancellation.RunWith(call.Token, () => Tool(nameof(Methods.Processing)).Run("r", Args("{}"), own.Token))).Status.ShouldBe(ResponseStatus.Processing);
            _got.IsCancellationRequested.ShouldBeFalse();
            own.Cancel();
            _got.IsCancellationRequested.ShouldBeTrue();
        }

        sealed class Refusing : IToolBinding
        {
            public ToolSignature? Describe(string toolName, MethodInfo method, string? description) => null;
            public bool TryConvert(MethodInfo method, ParameterInfo parameter, JsonElement value, out object? converted)
                => parameter.ParameterType == typeof(int) ? (converted = null) != null : throw new ArgumentException("the binding was asked for " + parameter.Name);
            public ResponseCallTool? Result(MethodInfo method, object? value) => null;
        }

        [Fact]
        public async Task ABinding_IsNotAskedForTheToken()
        {
            using var source = new CancellationTokenSource();
            var tool = Tool(nameof(Methods.Plain));
            tool.Binding = new Refusing();
            (await tool.Run("r", Args("{\"a\":1,\"token\":1}"), source.Token)).Status.ShouldBe(ResponseStatus.Success);
            _got.ShouldBe(source.Token);
        }

        [Fact]
        public void VerifyParameters_DoesNotKnowTheToken()
        {
            var wrapper = MethodWrapper.Create(new Reflector(), NullLogger.Instance, Method(nameof(Methods.Only)));
            wrapper.VerifyParameters(null, out _).ShouldBeTrue();
            wrapper.VerifyParameters(new Dictionary<string, object?> { ["token"] = CancellationToken.None }, out _).ShouldBeFalse();
        }

        // The whole way inside the plugin: the hub's request is cancelled by its id.
        [Theory]
        [InlineData("tool")]
        [InlineData("system tool")]
        [InlineData("prompt")]
        [InlineData("resource")]
        public async Task CancelCall_FiresTheTokenOfTheRunningRequest(string kind)
        {
            _started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            var reflector = new Reflector();
            var tools = new McpToolManager(NullLogger<McpToolManager>.Instance, reflector, new ToolRunnerCollection(reflector, null) { ["waits"] = Tool(nameof(Methods.Waits)) });
            var system = new McpSystemToolManager(NullLogger<McpSystemToolManager>.Instance, new SystemToolRunnerCollection(reflector, null) { ["waits"] = Tool(nameof(Methods.Waits)) });
            var prompts = new McpPromptManager(NullLogger<McpPromptManager>.Instance, reflector, new PromptRunnerCollection(reflector, null) { ["waits"] = RunPrompt.CreateFromStaticMethod(reflector, "waits", NullLogger.Instance, Method(nameof(Methods.Waits))) });
            var resources = Resources(reflector);
            var manager = new McpManager(NullLogger<McpManager>.Instance, reflector, tools, prompts, resources, system);
            var prompt = new RequestGetPrompt("waits", new Dictionary<string, JsonElement>()) { RequestID = "id" };
            var read = new RequestResourceContent("wait://x") { RequestID = "id" };

            Task<ResponseStatus> request = kind switch
            {
                "tool" => Status(manager.ToolHub!.RunCallTool(new RequestCallTool("id", "waits", Args("{}")))),
                "system tool" => Status(manager.SystemToolHub!.RunSystemTool(new RequestCallTool("id", "waits", Args("{}")))),
                "prompt" => Status(manager.PromptHub!.RunGetPrompt(prompt)),
                _ => Status(manager.ResourceHub!.RunResourceContent(read)),
            };
            var token = await _started.Task.WaitAsync(Wait);
            token.CanBeCanceled.ShouldBeTrue();
            token.IsCancellationRequested.ShouldBeFalse();

            ((IClientCallCancellation)manager.ToolHub!).CancelCall(new RequestCancelCall("id"));
            await request.WaitAsync(Wait);
            token.IsCancellationRequested.ShouldBeTrue();
            manager.CallCancellations.Count.ShouldBe(0);
            manager.RequestActivity.InFlightCount.ShouldBe(0);
        }

        // The methods of prompts and resources, as on the SignalR invocation loop: never at once, each with its own request id.
        static int _running, _mostRunning;

        public static string Serial([RequestID] string id)
        {
            _mostRunning = Math.Max(_mostRunning, Interlocked.Increment(ref _running));
            Thread.Sleep(1);
            Interlocked.Decrement(ref _running);
            return id;
        }

        public static async Task<string> Overlapping([RequestID] string id)
        {
            await Task.Yield();
            return id;
        }

        [Fact]
        public async Task PromptMethods_DoNotOverlap_AndGetTheirOwnRequestIds()
        {
            _mostRunning = 0;
            var reflector = new Reflector();
            var prompt = RunPrompt.CreateFromStaticMethod(reflector, "p", NullLogger.Instance, typeof(CancellationTokenParameterTests).GetMethod(nameof(Serial))!);
            var prompts = new McpPromptManager(NullLogger<McpPromptManager>.Instance, reflector, new PromptRunnerCollection(reflector, null) { ["p"] = prompt });
            var hub = new McpManager(NullLogger<McpManager>.Instance, reflector, prompts: prompts).PromptHub!;

            var ids = Enumerable.Range(0, 100).Select(i => "id" + i).ToArray();
            var answers = await Task.WhenAll(ids.Select(id => hub.RunGetPrompt(new RequestGetPrompt("p", new Dictionary<string, JsonElement>()) { RequestID = id })));
            answers.Select(a => a.Value!.Messages.Single().Content.Text).ShouldBe(ids);
            _mostRunning.ShouldBe(1);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task RequestsThatRunAtOnce_GetTheirOwnRequestIds(bool asTool)
        {
            var method = typeof(CancellationTokenParameterTests).GetMethod(nameof(Overlapping))!;
            var tool = RunTool.CreateFromStaticMethod(new Reflector(), NullLogger.Instance, "t", method);
            var prompt = RunPrompt.CreateFromStaticMethod(new Reflector(), "p", NullLogger.Instance, method);
            await Task.WhenAll(Enumerable.Range(0, 8).Select(thread => Task.Run(async () =>
            {
                for (var i = 0; i < 300; i++)
                {
                    var id = $"{thread}-{i}";
                    var got = asTool ? (await tool.Run(id, Args("{}"))).StructuredContent!["result"]!.GetValue<string>() : (await prompt.Run(id, Args("{}"))).Messages.Single().Content.Text;
                    got.ShouldBe(id);
                }
            })));
        }

        // A server that gave up on a request sends it again with its id.
        [Fact]
        public async Task ARequestSentAgain_CancelsItsPreviousRun_AndIsCancelledItself()
        {
            var reflector = new Reflector();
            var manager = new McpManager(NullLogger<McpManager>.Instance, reflector, resources: Resources(reflector));
            var tokens = new List<CancellationToken>();
            var answers = new List<Task<ResponseStatus>>();
            for (var run = 0; run < 2; run++)
            {
                _started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
                answers.Add(Status(manager.ResourceHub!.RunResourceContent(new RequestResourceContent("wait://x") { RequestID = "id" })));
                tokens.Add(await _started.Task.WaitAsync(Wait));
            }
            (await answers[0].WaitAsync(Wait)).ShouldBe(ResponseStatus.Error);
            tokens[0].IsCancellationRequested.ShouldBeTrue();
            tokens[1].IsCancellationRequested.ShouldBeFalse();

            ((IClientCallCancellation)manager.ResourceHub!).CancelCall(new RequestCancelCall("id"));
            await answers[1].WaitAsync(Wait);
            tokens[1].IsCancellationRequested.ShouldBeTrue();
        }

        static async Task<ResponseStatus> Status<T>(Task<ResponseData<T>> task) => (await task).Status;

        static McpResourceManager Resources(Reflector reflector) => new McpResourceManager(NullLogger<McpResourceManager>.Instance, reflector, new ResourceRunnerCollection(reflector, null)
        {
            ["wait"] = new RunResource("wait://x", "wait",
                RunResourceContent.CreateFromStaticMethod(reflector, NullLogger.Instance, Method(nameof(Methods.Read))),
                RunResourceList.CreateFromStaticMethod(reflector, NullLogger.Instance, Method(nameof(Methods.List)))),
        });

        [Fact]
        public async Task AResourceManagersToken_ReachesTheMethods()
        {
            using var source = new CancellationTokenSource();
            var resources = Resources(new Reflector());
            await resources.RunListResources(new RequestListResources(), source.Token);
            _got.ShouldBe(source.Token);

            _started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            var read = resources.RunResourceContent(new RequestResourceContent("wait://x"), source.Token);
            (await _started.Task.WaitAsync(Wait)).ShouldBe(source.Token);
            source.Cancel();
            await Should.ThrowAsync<OperationCanceledException>(() => read.WaitAsync(Wait));
        }

        // ── ValueTask ──────────────────────────────────────────────────────────────────────

        public static IEnumerable<object?[]> ValueTasks => new[]
        {
            new object?[] { nameof(Methods.ValueVoid), null }, new object?[] { nameof(Methods.ValueVoidLater), null },
            new object?[] { nameof(Methods.ValueNow), 5 }, new object?[] { nameof(Methods.ValueLater), "later" },
        };

        [Theory]
        [MemberData(nameof(ValueTasks))]
        public async Task AValueTask_IsAwaited(string name, object? expected)
        {
            var wrapper = MethodWrapper.Create(new Reflector(), NullLogger.Instance, Method(name));
            (await wrapper.Invoke()).ShouldBe(expected);
            (await wrapper.InvokeDict(null)).ShouldBe(expected);

            var answer = await Tool(name).Run("r", Args("{}"));
            answer.StructuredContent?["result"]?.ToJsonString().ShouldBe(expected == null ? null : JsonSerializer.Serialize(expected));
            (answer.StructuredContent == null).ShouldBe(expected == null);
        }

        [Fact]
        public async Task AFailingValueTask_IsItsError()
        {
            var wrapper = MethodWrapper.Create(new Reflector(), NullLogger.Instance, Method(nameof(Methods.ValueThrows)));
            (await Should.ThrowAsync<InvalidOperationException>(() => wrapper.Invoke())).Message.ShouldBe("boom");
            (await Should.ThrowAsync<InvalidOperationException>(() => wrapper.InvokeDict(null))).Message.ShouldBe("boom");
        }

        [Fact]
        public async Task AWaitingValueTask_IsCancelled()
        {
            var wrapper = MethodWrapper.Create(new Reflector(), NullLogger.Instance, Method(nameof(Methods.ValueWaits)));
            using var source = new CancellationTokenSource(100);
            await Should.ThrowAsync<OperationCanceledException>(() => wrapper.Invoke(source.Token).WaitAsync(Wait));
            using var other = new CancellationTokenSource(100);
            await Should.ThrowAsync<OperationCanceledException>(() => wrapper.InvokeDict(null, other.Token).WaitAsync(Wait));
        }
    }
}
