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
using System.Buffers;
using System.Collections.Concurrent;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Tests.Network
{
    /// <summary>
    /// DEV-354: <see cref="SendDepthGuard"/> lets through what the server's SignalR reader reads with a margin to spare,
    /// and stops what it cannot. The messages are written by SignalR's own JSON protocol, configured as the plugin's.
    /// </summary>
    public sealed class SendDepthGuardTests
    {
        const int Max = SendDepthGuard.MaxLevels;
        static readonly JsonHubProtocol Protocol = CreateProtocol();

        static JsonHubProtocol CreateProtocol()
        {
            var options = new JsonHubProtocolOptions();
            SignalR_JsonConfiguration.ConfigureJsonSerializer(new Reflector(), options);
            return new JsonHubProtocol(Options.Create(options));
        }

        static JsonNode Arrays(int levels) => JsonNode.Parse(new string('[', levels) + new string(']', levels))!;

        static JsonNode Objects(int levels)
        {
            JsonNode node = new JsonObject();
            for (var i = 1; i < levels; i++)
                node = new JsonObject { ["x"] = node };
            return node;
        }

        /// <summary>A tool result whose structured content (<c>{"result": value}</c>) is nested <paramref name="levels"/> deep.</summary>
        static ResponseCallTool Structured(int levels) => ResponseCallTool.SuccessStructured(Arrays(levels - 1)).SetRequestID("r");

        static ResponseListTool Tool(string name, JsonNode schema) => new ResponseListTool { Name = name, InputSchema = schema.ToJsonElement()!.Value };

        // The deepest nesting of the message as it goes on the wire, counted by the reader that reads it.
        static int MessageLevels(HubMessage message)
        {
            var buffer = new ArrayBufferWriter<byte>();
            Protocol.WriteMessage(message, buffer);
            var json = buffer.WrittenSpan[..^1]; // the record separator
            var reader = new Utf8JsonReader(json, new JsonReaderOptions { MaxDepth = 1000 });
            var levels = 0;
            while (reader.Read())
            {
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                    levels = Math.Max(levels, reader.CurrentDepth + 1);
            }
            return levels;
        }

        static HubMessage CallAnswer(int levels)
            => CompletionMessage.WithResult("1", ResponseData<ResponseCallTool>.Success("r").SetData(Structured(levels)));

        static HubMessage DeferredCompletion(int levels)
            => new InvocationMessage("1", nameof(Common.Hub.Server.IServerMcpManager.NotifyToolRequestCompleted),
                new object[] { new RequestToolCompletedData { RequestId = "r", Result = Structured(levels) } });

        static HubMessage ToolsListAnswer(JsonNode schema)
            => CompletionMessage.WithResult("1", ResponseData<ResponseListTool[]>.Success("r").SetData(new[] { Tool("t", schema) }));

        [Fact]
        public void WhatTheGuardSends_FitsTheReaderWithTheMarginToSpare()
        {
            var limit = JsonDepth.ReaderLevels - SendDepthGuard.SafetyMarginLevels;
            MessageLevels(DeferredCompletion(Max)).ShouldBe(limit, "the deepest message: the guard's envelope is exact");
            MessageLevels(ToolsListAnswer(Arrays(Max))).ShouldBe(limit, "the deepest message: the guard's envelope is exact");
            MessageLevels(ToolsListAnswer(Objects(Max))).ShouldBe(limit);
            MessageLevels(CallAnswer(Max)).ShouldBe(limit - 1);
        }

        [Fact]
        public void TheMessageTheGuardStops_WouldFailTheServersReader()
        {
            // Past the margin, the default reader (SignalR's) fails on the whole message.
            var buffer = new ArrayBufferWriter<byte>();
            Protocol.WriteMessage(DeferredCompletion(Max + SendDepthGuard.SafetyMarginLevels + 1), buffer);
            Should.Throw<JsonException>(() =>
            {
                var reader = new Utf8JsonReader(buffer.WrittenSpan[..^1]);
                while (reader.Read()) { }
            });
        }

        [Fact]
        public void ACallResult_TooDeep_BecomesAnInternalErrorSayingTheToolRan()
        {
            var fits = ResponseData<ResponseCallTool>.Success("r").SetData(Structured(Max));
            SendDepthGuard.Result(fits, "t", NullLogger.Instance).ShouldBeSameAs(fits);

            var answer = SendDepthGuard.Result(ResponseData<ResponseCallTool>.Success("r").SetData(Structured(Max + 1)), "t", NullLogger.Instance);
            answer.Status.ShouldBe(ResponseStatus.Error);
            answer.RequestID.ShouldBe("r");
            answer.ErrorKind.ShouldBe(ResponseErrorKind.Internal);
            answer.Message!.ShouldStartWith($"Tool 't' ran, but its result is nested deeper than {Max} levels");
        }

        [Fact]
        public void AValueThatWrapsAnObject_CountsTheLevelsItIsWrittenWith()
        {
            var wrapped = new JsonObject { ["x"] = JsonValue.Create(new[] { new[] { 1 } }) }; // {"x":[[1]]}
            JsonDepth.IsDeeperThan(wrapped, 2).ShouldBeTrue();
            JsonDepth.IsDeeperThan(wrapped, 3).ShouldBeFalse();
            JsonDepth.IsDeeperThan(JsonValue.Create(5), 0).ShouldBeFalse();
        }

        sealed class Chain { public Chain? Next { get; set; } }

        [Fact]
        public void AValueThatWrapsAnObjectTooDeepToWrite_IsTooDeep_NotAnException()
        {
            var chain = new Chain();
            for (var i = 0; i < 100; i++)
                chain = new Chain { Next = chain };
            JsonDepth.IsDeeperThan(new JsonObject { ["x"] = JsonValue.Create(chain) }, Max).ShouldBeTrue();
        }

        [Fact]
        public void ADeferredResult_TooDeep_IsSentAsAnError()
        {
            var fits = new RequestToolCompletedData { RequestId = "r", Result = Structured(Max) };
            SendDepthGuard.Completion(fits, NullLogger.Instance).ShouldBeSameAs(fits);

            var sent = SendDepthGuard.Completion(new RequestToolCompletedData { RequestId = "r", Result = Structured(Max + 1) }, NullLogger.Instance);
            sent.RequestId.ShouldBe("r");
            sent.Result.RequestID.ShouldBe("r");
            sent.Result.Status.ShouldBe(ResponseStatus.Error);
            sent.Result.ErrorKind.ShouldBe(ResponseErrorKind.Internal);
            sent.Result.StructuredContent.ShouldBeNull();
            sent.Result.GetMessage()!.ShouldStartWith($"The tool ran, but its result is nested deeper than {Max} levels");
        }

        [Fact]
        public void AToolWithASchemaTooDeep_IsLeftOut_AndTheOthersListed()
        {
            var outputTooDeep = Tool("deep-output", Objects(2));
            outputTooDeep.OutputSchema = Objects(Max + 1).ToJsonElement();
            var response = ResponseData<ResponseListTool[]>.Success("r").SetData(new[]
            {
                Tool("fits", Objects(Max)), Tool("deep-input", Objects(Max + 1)), outputTooDeep, Tool("plain", Objects(1))
            });

            SendDepthGuard.Tools(response, new ConcurrentDictionary<string, byte>(), NullLogger.Instance).Value!.Select(t => t.Name).ShouldBe(new[] { "fits", "plain" });
        }

        /// <summary>A schema past the reader's own limit must not fail the whole list before the guard sees it.</summary>
        [Theory]
        [InlineData(McpToolType.Standard)]
        [InlineData(McpToolType.System)]
        public async Task AToolWithASchemaDeeperThanAnyReader_IsLeftOut_AndTheOthersListed(McpToolType type)
        {
            static IRunTool Tool(string name, JsonNode schema, McpToolType type)
            {
                var tool = new Mock<IRunTool>();
                tool.SetupGet(t => t.Name).Returns(name);
                tool.SetupGet(t => t.Visible).Returns(true);
                tool.SetupGet(t => t.InputSchema).Returns(schema);
                tool.SetupGet(t => t.ToolType).Returns(type);
                return tool.Object;
            }
            var plugin = new McpPluginBuilder(new Common.Version())
                .AddTool("deep", Tool("deep", Objects(80), type))
                .AddTool("plain", Tool("plain", Objects(1), type))
                .Build(new Reflector());

            var response = type == McpToolType.System
                ? await plugin.McpManager.SystemToolManager!.RunListSystemTool(new RequestListTool())
                : await plugin.McpManager.ToolManager!.RunListTool(new RequestListTool());

            response.Status.ShouldBe(ResponseStatus.Success, response.Message);
            SendDepthGuard.Tools(response, new ConcurrentDictionary<string, byte>(), NullLogger.Instance).Value!.Select(t => t.Name).ShouldBe(new[] { "plain" });
        }
    }
}
