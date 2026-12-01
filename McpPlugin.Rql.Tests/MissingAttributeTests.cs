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
using System.Linq;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Tests;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Rql.Tests
{
    /// <summary>With RQL as the value layer: types, members and parameters with an attribute of an assembly that is not there.</summary>
    public class MissingAttributeTests
    {
        static readonly string[] Methods = { "OnType", "OnMembers", "OnRecord", "OnEnum", "OnMethod", "Holder", "ResultMembers" };

        static McpToolManager Manager()
        {
            var type = MissingAttributePlugin.Load().GetType("Missing.Tools")!;
            var reflector = new Reflector();
            var host = new FakeHost();
            reflector.JsonSerializer.AddConverter(new RqlJsonConverter(host));
            var manager = Calls.Manager(reflector);
            foreach (var name in Methods)
                manager.AddTool(name, RunTool.CreateFromClassMethod(reflector, NullLogger.Instance, name, type, type.GetMethod(name)!));
            new RqlToolBinding(host).Install(manager, ToolTextEscaping.Minimal);
            return manager;
        }

        [Fact]
        public async Task ToolsAreDescribedWithTheAttributesThatCanBeRead()
        {
            var tools = (await Manager().RunListTool(new RequestListTool())).Value!.ToDictionary(x => x.Name);
            tools["OnType"].Description!.ShouldContain("OnType {X int, Next OnType} — a marked type");
            tools["OnMembers"].Description!.ShouldContain("a marked property");
            tools["OnMembers"].Description!.ShouldNotContain("Ignored");
            tools["OnEnum"].InputSchema.GetRawText().ShouldContain("\"Minus\"");
            var schema = tools["OnMethod"].InputSchema;
            schema.GetProperty("properties").GetProperty("a").GetProperty("description").GetString().ShouldBe("a marked parameter");
            schema.GetProperty("properties").TryGetProperty("requestId", out _).ShouldBeFalse();
            schema.GetProperty("required").GetRawText().ShouldBe("[\"a\"]");
        }

        // Not of an enum with such an attribute: RQL asks the runtime for its names.
        [Theory]
        [InlineData("OnType", """{"value":"{X: 1, Next: {X: 2}}"}""", "1 2")]
        [InlineData("OnRecord", """{"value":{"X":1}}""", "1 none")]
        [InlineData("OnMethod", """{"a":1}""", "null 1.5 2 x")]
        [InlineData("Holder", """{"value":"{Inner: {X: 1}, Records: [{X: 2}]}"}""", "1 2 0")]
        [InlineData("ResultMembers", "{}", "Needed:4")]
        public async Task ToolsAreCalled(string tool, string arguments, string expected)
            => (await Calls.Call(Manager(), tool, arguments)).ShouldContain(expected);
    }
}
