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
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace com.IvanMurzak.McpPlugin.Tests.Mcp
{
    /// <summary>
    /// JSON null for an optional argument (nullable or with a default) counts as not given. The arguments travel as they do from
    /// the server: through the SignalR JSON options.
    /// </summary>
    [Collection("McpPlugin")]
    public class NullArgumentTests
    {
        public enum Color { Red, Green }
        public struct Vec { public float x { get; set; } }
        public sealed class Person { public string? Name { get; set; } }

        static string? _got;

        static string Show(params object?[] values)
            => _got = string.Join("|", values.Select(v => v switch { null => "null", JsonElement e => e.ValueKind.ToString(), Vec w => $"vec{w.x}", Person p => "person " + p.Name, _ => v.ToString() }));

        public static class Methods
        {
            public static string Defaults(int number = 7, string text = "dflt", bool flag = true, Color color = Color.Green, Vec vec = default, decimal dec = 1.5m, int? nullableNumber = 5, string? nullableText = "nt", Color? nullableColor = Color.Green)
                => Show(number, text, flag, color, vec, dec, nullableNumber, nullableText, nullableColor);
            public static string Nullables(int? number, string? text, bool? flag, Color? color, Vec? vec, Person? person, List<int>? list, JsonNode? node, JsonElement? element)
                => Show(number, text, flag, color, vec, person, list, node, element);
            public static string Optional([System.Runtime.InteropServices.Optional] int number) => Show(number);
            public static string Json(JsonElement required, JsonElement defaulted = default) => Show(required, defaulted);
            public static string RequiredInt(int value) => Show(value);
            public static string RequiredStruct(Vec value) => Show(value);
            public static string RequiredEnum(Color value) => Show(value);
            public static string RequiredString(string value) => Show(value);
        }

        static MethodInfo Method(string name) => typeof(Methods).GetMethod(name)!;

        // The request as the plugin gets it from the hub.
        static T OverTheWire<T>(T request)
        {
            var options = new Microsoft.AspNetCore.SignalR.JsonHubProtocolOptions();
            SignalR_JsonConfiguration.ConfigureJsonSerializer(new Reflector(), options);
            return JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(request, options.PayloadSerializerOptions), options.PayloadSerializerOptions)!;
        }

        static Dictionary<string, JsonElement> Nulls(string name)
            => Method(name).GetParameters().ToDictionary(p => p.Name!, _ => JsonDocument.Parse("null").RootElement.Clone());

        static RequestCallTool Call(string name) => OverTheWire(new RequestCallTool("r", "tool", Nulls(name)));

        static RunTool Tool(string name, IToolBinding? binding = null)
        {
            var tool = RunTool.CreateFromStaticMethod(new Reflector(), NullLogger.Instance, "tool", Method(name));
            tool.Binding = binding;
            return tool;
        }

        // Refuses everything it is asked, so an argument that counts as not given must not reach it; "null" it knows only for nullables.
        sealed class Binding : IToolBinding
        {
            public ToolSignature? Describe(string toolName, MethodInfo method, string? description) => null;
            public bool TryConvert(MethodInfo method, ParameterInfo parameter, JsonElement value, out object? converted)
            {
                converted = null;
                if (value.ValueKind != JsonValueKind.Null || parameter.ParameterType.IsValueType && Nullable.GetUnderlyingType(parameter.ParameterType) == null)
                    throw new ArgumentException($"binding: '{parameter.Name}' {value.ValueKind} refused");
                return true;
            }
            public ResponseCallTool? Result(MethodInfo method, object? value) => null;
        }

        const string AllDefaults = "7|dflt|True|Green|vec0|1.5|5|nt|Green";
        const string AllNull = "null|null|null|null|null|null|null|null|null";

        [Theory]
        [InlineData(nameof(Methods.Defaults), AllDefaults, false)]
        [InlineData(nameof(Methods.Defaults), AllDefaults, true)]
        [InlineData(nameof(Methods.Nullables), AllNull, false)]
        [InlineData(nameof(Methods.Nullables), AllNull, true)]
        [InlineData(nameof(Methods.Optional), "0", false)]
        [InlineData(nameof(Methods.Optional), "0", true)]
        public async Task NullForAnOptionalToolArgument_CountsAsNotGiven(string name, string expected, bool bound)
        {
            var reflector = new Reflector();
            var tools = new ToolRunnerCollection(reflector, NullLogger.Instance) { ["tool"] = Tool(name) };
            var manager = new McpToolManager(NullLogger<McpToolManager>.Instance, reflector, tools) { ToolBinding = bound ? new Binding() : null };

            var answer = (await manager.RunCallTool(Call(name))).Value!;
            answer.Status.ShouldBe(ResponseStatus.Success, answer.GetMessage());
            _got.ShouldBe(expected);
        }

        [Theory]
        [InlineData(nameof(Methods.Defaults), AllDefaults)]
        [InlineData(nameof(Methods.Nullables), AllNull)]
        public async Task NullForAnOptionalSystemToolArgument_CountsAsNotGiven(string name, string expected)
        {
            var tools = new SystemToolRunnerCollection(new Reflector(), NullLogger.Instance) { ["tool"] = Tool(name) };
            var answer = (await new McpSystemToolManager(NullLogger<McpSystemToolManager>.Instance, tools).RunSystemTool(Call(name))).Value!;
            answer.Status.ShouldBe(ResponseStatus.Success, answer.GetMessage());
            _got.ShouldBe(expected);
        }

        [Theory]
        [InlineData(nameof(Methods.Defaults), AllDefaults)]
        [InlineData(nameof(Methods.Nullables), AllNull)]
        public async Task NullForAnOptionalPromptArgument_CountsAsNotGiven(string name, string expected)
        {
            var prompts = new PromptRunnerCollection(new Reflector(), NullLogger.Instance) { ["prompt"] = RunPrompt.CreateFromStaticMethod(new Reflector(), "prompt", NullLogger.Instance, Method(name)) };
            var manager = new McpPromptManager(NullLogger<McpPromptManager>.Instance, new Reflector(), prompts);
            var answer = (await manager.RunGetPrompt(OverTheWire(new RequestGetPrompt("prompt", Nulls(name))))).Value!;
            answer.Messages.Single().Content.Text.ShouldBe(expected);
        }

        [Theory]
        [InlineData(nameof(Methods.Defaults), AllDefaults)]
        [InlineData(nameof(Methods.Nullables), AllNull)]
        public async Task NullForAnOptionalParameterOfAnyMethod_CountsAsNotGiven(string name, string expected) // resources read theirs this way
            => (await MethodWrapper.Create(new Reflector(), NullLogger.Instance, Method(name)).InvokeDict(Call(name).Arguments.ToDictionary(p => p.Key, p => (object?)p.Value))).ShouldBe(expected);

        [Theory]
        [InlineData(nameof(Methods.Defaults), AllDefaults)]
        [InlineData(nameof(Methods.Nullables), AllNull)]
        public async Task PositionalJsonNull_CountsAsNotGiven(string name, string expected)
        {
            var answer = await Tool(name).Run("r", CancellationToken.None, Call(name).Arguments.Values.Cast<object?>().ToArray());
            answer.Status.ShouldBe(ResponseStatus.Success, answer.GetMessage());
            _got.ShouldBe(expected);
        }

        [Fact]
        public async Task NullIsAValueOfAJsonElement()
        {
            var request = Call(nameof(Methods.Json));
            request.Arguments["required"].ValueKind.ShouldBe(JsonValueKind.Null); // not Undefined, which can be neither read nor written
            (await Tool(nameof(Methods.Json)).Run("r", request.Arguments)).Status.ShouldBe(ResponseStatus.Success);
            _got.ShouldBe("Null|Null");
        }

        [Theory]
        [InlineData(nameof(Methods.RequiredInt))]
        [InlineData(nameof(Methods.RequiredStruct))]
        [InlineData(nameof(Methods.RequiredEnum))]
        public async Task NullForARequiredValue_IsRefusedWithItsType(string name)
        {
            _got = null;
            var answer = await Tool(name).Run("r", Call(name).Arguments);
            answer.ErrorKind.ShouldBe(ResponseErrorKind.BadRequest);
            var message = answer.GetMessage()!;
            message.ShouldContain("Invalid value for parameter 'value'");
            message.ShouldNotContain("current state of the object");
            message.ShouldContain(Method(name).GetParameters()[0].ParameterType.Name);
            _got.ShouldBeNull("the tool must not run");
        }

        [Theory] // the owner's rule: an omitted required argument becomes zero
        [InlineData(nameof(Methods.RequiredInt), "0")]
        [InlineData(nameof(Methods.RequiredStruct), "vec0")]
        [InlineData(nameof(Methods.RequiredEnum), "Red")]
        [InlineData(nameof(Methods.RequiredString), "null")]
        public async Task AnOmittedRequiredArgument_StaysZero(string name, string expected)
        {
            (await Tool(name).Run("r", new Dictionary<string, JsonElement>())).Status.ShouldBe(ResponseStatus.Success);
            _got.ShouldBe(expected);
        }

        [Fact]
        public void ANullArgument_IsWrittenBackAsNull() // a proxy passes the arguments on
        {
            var request = Call(nameof(Methods.RequiredInt));
            JsonSerializer.Serialize(request.Arguments, new Reflector().JsonSerializerOptions).Replace(" ", "").ShouldContain("\"value\":null");
        }
    }
}
