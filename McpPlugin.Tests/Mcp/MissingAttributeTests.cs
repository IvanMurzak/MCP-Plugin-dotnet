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
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Tests.Infrastructure;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging;
using Shouldly;
using Xunit;
using Version = com.IvanMurzak.McpPlugin.Common.Version;

namespace com.IvanMurzak.McpPlugin.Tests.Mcp
{
    /// <summary>A plugin whose types, members, methods and parameters carry an attribute of an assembly that is not there.</summary>
    [Collection("McpPlugin")]
    public sealed class MissingAttributeTests : IDisposable
    {
        readonly CapturingLogger _logger = new();
        readonly IMcpPlugin _plugin;
        readonly Assembly _assembly = MissingAttributePlugin.Load();
        readonly Reflector _reflector = new();

        sealed class Provider : ILoggerProvider
        {
            readonly ILogger _logger;
            public Provider(ILogger logger) { _logger = logger; }
            public ILogger CreateLogger(string categoryName) => _logger;
            public void Dispose() { }
        }

        public MissingAttributeTests()
        {
            var builder = new McpPluginBuilder(new Version { Api = "1.0.0", Plugin = "1.0.0", Environment = "test" }, new Provider(_logger));
            builder.WithConfig(config => config.GenerateSkillFiles = false);
            _plugin = builder
                .WithToolsFromAssembly(_assembly)
                .WithPromptsFromAssembly(_assembly)
                .WithResourcesFromAssembly(_assembly)
                .WithSkillsFromAssembly(_assembly)
                .Build(_reflector);
        }

        public void Dispose() => _plugin.Dispose();

        IRunTool Tool(string name) => _plugin.McpManager.ToolManager!.GetAllTools().Single(x => x.Name == name);

        async Task<(string text, JsonNode? structured)> Run(string tool, string arguments)
        {
            var values = JsonDocument.Parse(arguments).RootElement.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.Clone());
            var result = (await _plugin.McpManager.ToolManager!.RunCallTool(new RequestCallTool(tool, values))).Value!;
            return (result.GetMessage()!, result.StructuredContent);
        }

        [Fact]
        public void OnlyTheToolsThatNeedAMissingTypeThemselvesAreSkipped()
        {
            _plugin.McpManager.ToolManager!.GetAllTools().Select(x => x.Name).OrderBy(x => x, StringComparer.Ordinal).ShouldBe(new[]
            {
                "flags", "holder", "nullable-async", "nullable-result", "on-constructor", "on-converter", "on-enum", "on-members",
                "on-method", "on-record", "on-struct", "on-type", "result-members", "results"
            });

            var line = _logger.Warnings.Where(x => x.Contains("cannot be loaded completely")).ShouldHaveSingleItem();
            line.ShouldContain("Missing: MissingAttributes.");
            line.ShouldContain("Skipped: Missing.Tools.NeedsList, Missing.Tools.NeedsParameter, Missing.Tools.NeedsResult.");
            _logger.Warnings.ShouldNotContain(x => x.Contains("is not registered"));
        }

        [Theory]
        [InlineData("on-type", """{"value":{"X":1,"Next":{"X":2}}}""", "1 2")]
        [InlineData("on-type", """{"value":"{\"x\":1}"}""", "1 ")]
        [InlineData("on-members", """{"value":{"A":1,"renamed":2,"Ignored":3,"Needed":4,"Field":"f","Kept":5,"D":6,"Must":"m","N":8}}""", "1 2 0 4 f 5 12 m 8")]
        [InlineData("on-record", """{"value":{"X":1,"why":"w"}}""", "1 w")]
        [InlineData("on-record", """{"value":{"X":1}}""", "1 none")]
        [InlineData("on-constructor", """{"value":{"X":3}}""", "3")]
        [InlineData("on-constructor", """{"value":{"X":-3}}""", "x is negative")]
        [InlineData("on-struct", """{"value":{"X":3}}""", "3")]
        [InlineData("on-struct", "{}", "")]
        [InlineData("on-converter", """{"value":"text"}""", "text")]
        [InlineData("on-enum", """{"value":"two"}""", "2 2")]
        [InlineData("on-enum", """{"value":-1,"flags":"a, C"}""", "-1 5")]
        [InlineData("on-enum", """{"value":"Three"}""", "Valid values are: One, Two, Minus")]
        [InlineData("on-enum", """{"value":"1","flags":8}""", "'8' is not defined")]
        [InlineData("holder", """{"value":{"Inner":{"X":1},"Records":[{"X":2}],"Enum":"Minus"}}""", "1 2 -1")]
        [InlineData("on-method", """{"a":1}""", "1 ")]
        [InlineData("on-members", """{"value":{"Needed":4}}""", "'Must'")]
        public async Task AToolIsCalled(string tool, string arguments, string expected)
            => (await Run(tool, arguments)).text.ShouldContain(expected);

        [Fact]
        public async Task TheDefaultsOfMarkedParametersAreUsed()
            => (await Run("on-method", """{"a":1}""")).text.ShouldContain(" null 1.5 2 x");

        [Fact]
        public async Task AResultIsWrittenWithTheAttributesThatCanBeRead()
        {
            (await Run("results", "{}")).structured!["result"]!.ToJsonString()
                .ShouldBe("""{"Inner":{"X":1},"Records":[{"X":2}],"Enum":"Two"}""");
            (await Run("result-members", "{}")).structured!["result"]!.ToJsonString()
                .ShouldBe("""{"A":1,"renamed":2,"Needed":4,"Kept":0,"D":5,"ReadOnly":7,"Must":"m"}""");
            (await Run("flags", "{}")).text.ShouldContain("A, C");
        }

        [Fact]
        public void TheSchemaHasWhatTheAttributesThatCanBeReadSay()
        {
            var defs = Tool("on-members").InputSchema!["$defs"]!.AsObject();
            var schema = defs.Single(x => x.Key.EndsWith("OnMembers")).Value!;
            var properties = schema["properties"]!.AsObject();
            properties.Select(x => x.Key).ShouldBe(new[] { "Field", "A", "renamed", "Needed", "Kept", "D", "ReadOnly", "Must", "N" }, ignoreOrder: true);
            properties["A"]!["description"]!.GetValue<string>().ShouldBe("a marked property");
            properties["Field"]!["description"]!.GetValue<string>().ShouldBe("a marked field");
            schema["required"]!.AsArray().Select(x => x!.GetValue<string>()).ShouldBe(new[] { "Needed", "Must" });

            Tool("on-type").InputSchema!.ToJsonString().ShouldContain("a marked type");
            Tool("on-enum").InputSchema!["properties"]!["value"]!["enum"]!.ToJsonString().ShouldBe("""["One","Two","Minus"]""");
        }

        [Fact]
        public void AMethodKeepsItsOtherAttributes()
        {
            var tool = Tool("on-method");
            tool.Description.ShouldBe("a marked method");
            tool.SkillBody.ShouldBe("the body");
            tool.SkillDescription.ShouldBe("of the skill");

            var properties = tool.InputSchema!["properties"]!.AsObject();
            properties.Select(x => x.Key).ShouldBe(new[] { "a", "nullable", "price", "e", "text" });
            properties["a"]!["description"]!.GetValue<string>().ShouldBe("a marked parameter");
            tool.InputSchema!["required"]!.ToJsonString().ShouldBe("""["a"]""");

            Tool("nullable-result").OutputSchema!["required"].ShouldBeNull();
            Tool("nullable-async").OutputSchema!["required"].ShouldBeNull();
            Tool("on-type").OutputSchema!["required"].ShouldNotBeNull();
        }

        [Fact]
        public async Task PromptsResourcesAndSkillsAreThereToo()
        {
            var prompt = _plugin.McpManager.PromptManager!.GetAllPrompts().Single(x => x.Name == "prompt");
            prompt.Description.ShouldBe("a marked prompt");
            var values = new Dictionary<string, JsonElement> { ["value"] = JsonDocument.Parse("""{"X":3}""").RootElement };
            (await prompt.Run("id", values)).Messages.Single().Content.Text.ShouldBe("3 2");

            var content = await _plugin.McpManager.ResourceManager!.RunResourceContent(new RequestResourceContent("missing://five"));
            content.Value!.Single().Text.ShouldBe("five");

            _logger.Warnings.ShouldNotContain(x => x.Contains("Missing.Skills") || x.Contains("Missing.Prompts") || x.Contains("Missing.Resources"));
        }

        // As of the same type without the missing attribute.
        [Theory]
        [InlineData("WithRest", """{"X":1,"Y":2}""", """{"X":1,"Y":2}""")]
        [InlineData("WithDefault", """{"X":1}""", """{"X":1,"Kind":"Two"}""")]
        [InlineData("WithNullable", """{"D":5}""", """{"D":5}""")]
        [InlineData("WithNullable", """{"D":null}""", "{}")]
        [InlineData("Throwing", "{}", "boom")]
        [InlineData("Strict", """{"X":1,"Y":2}""", "Y")]
        [InlineData("Strict", "{}", "JSON deserialization for type 'Missing.Strict' was missing required properties")]
        [InlineData("Strict", "5", "could not be converted to Missing.Strict")]
        [InlineData("Ordered", """{"D1":1,"F2":2,"B1":3,"F1":4}""", """{"D1":1,"F2":2,"B1":3,"Secret":9,"F1":4}""")]
        [InlineData("Told", """{"Log":"0"}""", "\"0bc\"")]
        [InlineData("Overriding", """{"over":1,"Value":2}""", """{"Value":2}""")]
        [InlineData("OnStruct", "null", "could not be converted to Missing.OnStruct")]
        [InlineData("WithMissingMember", "{}", "MissingAttributes")]
        public void ReadAndWritten(string type, string json, string expected)
        {
            string result;
            try { result = Write(System.Text.Json.JsonSerializer.Deserialize(json, Type(type), _reflector.JsonSerializerOptions)!); }
            catch (Exception ex) { result = ex.Message; }
            result.ShouldContain(expected);
        }

        [Fact]
        public void AnInterfaceIsWrittenWithTheMembersItInherits()
            => Compact(System.Text.Json.JsonSerializer.Serialize(Activator.CreateInstance(Type("Derived")), Type("IDerived"), _reflector.JsonSerializerOptions)).ShouldBe("""{"B":2,"A":1}""");

        [Fact]
        public void ACycleIsNull()
        {
            var type = Type("Cyclic");
            dynamic value = Activator.CreateInstance(type)!;
            value.Self = value;
            Write((object)value).ShouldBe("""{"X":0,"Self":null}""");
            value.Self = null;
            var all = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
            all.Add(value);
            value.All = (dynamic)all;
            Write((object)value).ShouldBe("""{"X":0,"All":[null]}""");
        }

        Type Type(string name) => _assembly.GetType("Missing." + name, throwOnError: true)!;

        string Write(object value) => Compact(System.Text.Json.JsonSerializer.Serialize(value, value.GetType(), _reflector.JsonSerializerOptions));

        static string Compact(string json) => JsonNode.Parse(json)!.ToJsonString();
    }
}
