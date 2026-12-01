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
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Server.Tools;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Server.Tests
{
    /// <summary>The argument depth limit against the reader it protects: SignalR's JSON protocol, as the plugin has it.</summary>
    public sealed class JsonDepthValidationTests
    {
        const int Max = JsonDepthValidation.MaxArgumentLevels;

        public static TheoryData<Func<JsonElement, object>> Requests => new TheoryData<Func<JsonElement, object>>
        {
            value => new RequestCallTool("t", Arguments(value)),
            value => new RequestGetPrompt("p", Arguments(value)),
        };

        static Dictionary<string, JsonElement> Arguments(JsonElement value)
            => new Dictionary<string, JsonElement> { ["first"] = JsonDocument.Parse("1").RootElement, ["deep"] = value };

        static JsonElement Arrays(int levels) => Parse(new string('[', levels) + new string(']', levels));

        static JsonElement Objects(int levels)
            => Parse(string.Concat(Enumerable.Repeat("{\"a\":", levels - 1)) + "{}" + new string('}', levels - 1));

        static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

        [Theory]
        [MemberData(nameof(Requests))]
        public void TheLimit_IsExactlyWhatThePluginReads(Func<JsonElement, object> request)
        {
            foreach (var nested in new Func<int, JsonElement>[] { Arrays, Objects })
            {
                JsonDepthValidation.Check(request(nested(Max))).ShouldBeNull();
                ReadAsPlugin(request(nested(Max)));

                JsonDepthValidation.Check(request(nested(Max + 1))).ShouldNotBeNull();
                Should.Throw<InvalidDataException>(() => ReadAsPlugin(request(nested(Max + 1))));
            }
        }

        [Fact]
        public void TheError_NamesTheArgumentAndTheLimit()
        {
            JsonDepthValidation.Check(new RequestCallTool("t", Arguments(Parse($"{{\"x\":[1,{Arrays(Max - 1).GetRawText()}]}}"))))
                .ShouldBe($"[invalid_params] Invalid params for tool 't': argument 'deep' is nested deeper than {Max} levels of objects and arrays, " +
                          "the most the engine plugin can read. The request was not sent. Flatten the value or split it into several calls.");
            JsonDepthValidation.Check(new RequestGetPrompt("p", Arguments(Arrays(Max + 1))))!.ShouldContain("prompt 'p': argument 'deep'");
        }

        [Fact]
        public void ARequestWithoutCallersJson_IsNotChecked()
        {
            JsonDepthValidation.Check(new RequestListTool()).ShouldBeNull();
            JsonDepthValidation.Check(new RequestCallTool { Arguments = null! }).ShouldBeNull();
            JsonDepthValidation.Check(new RequestCallTool("t", Arguments(default))).ShouldBeNull();
        }

        static void ReadAsPlugin(object request)
        {
            var protocol = new JsonHubProtocol();
            var bytes = new ReadOnlySequence<byte>(protocol.GetMessageBytes(new InvocationMessage("1", "Run", new[] { request })));
            protocol.TryParseMessage(ref bytes, new Binder(request.GetType()), out var message).ShouldBeTrue();
            message.ShouldBeOfType<InvocationMessage>().Arguments.Single().ShouldBeOfType(request.GetType());
        }

        sealed class Binder : IInvocationBinder
        {
            readonly Type _type;
            public Binder(Type type) => _type = type;
            public IReadOnlyList<Type> GetParameterTypes(string methodName) => new[] { _type };
            public Type GetReturnType(string invocationId) => typeof(object);
            public Type GetStreamItemType(string streamId) => typeof(object);
        }
    }
}
