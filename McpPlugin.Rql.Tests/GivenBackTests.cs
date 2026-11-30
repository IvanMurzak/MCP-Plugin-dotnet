/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2026 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Model;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Rql.Tests
{
    /// <summary>What a tool's result shows is an argument that means the same, or it is refused; never another value.</summary>
    public class GivenBackTests
    {
        public abstract class Animal { public int Age { get; set; } }
        public class Dog : Animal { public string Bark { get; set; } = "a b"; public Guid Chip { get; set; } }
        public class Zoo { public Animal? First { get; set; } public FakeNode? Keeper { get; set; } public NodeName? Gate { get; set; } }

        public static class Tools
        {
            public static Animal Abstract() => new Dog { Age = 3 };
            public static Task<Animal> Later() => Task.FromResult<Animal>(new Dog { Age = 3 });
            public static ValueTask<Animal> Soon() => new ValueTask<Animal>(new Dog { Age = 3 });
            public static object Any() => new Dog { Age = 3 };
            public static Dog Exact() => new Dog { Age = 3 };
            public static List<Animal> Many() => new List<Animal> { new Dog { Age = 3 } };
        }

        private static readonly RqlToolBinding Binding = new RqlToolBinding(new FakeHost());

        private static object? Given(Type type, string json)
        {
            Calls.TryConvert(Binding, type, json, out var value).ShouldBeTrue();
            return value;
        }

        private static string Refused(Type type, string json) => Should.Throw<ArgumentException>(() => Given(type, json)).Message;

        private static string Json(string text) => JsonSerializer.Serialize(text);

        private static string Shown(string tool) => Calls.Text(Binding.Result(typeof(Tools).GetMethod(tool)!, typeof(Tools).GetMethod(tool)!.Invoke(null, null) switch
        {
            Task<Animal> t => t.Result,
            ValueTask<Animal> t => t.Result,
            var v => v,
        })!);

        [Theory]
        [InlineData(nameof(Tools.Abstract), typeof(Animal), "{$type:Dog,")]
        [InlineData(nameof(Tools.Later), typeof(Animal), "{$type:Dog,")]
        [InlineData(nameof(Tools.Soon), typeof(Animal), "{$type:Dog,")]
        [InlineData(nameof(Tools.Any), typeof(object), "{$type:\"com.IvanMurzak.McpPlugin.Rql.Tests.GivenBackTests+Dog\",")]
        [InlineData(nameof(Tools.Exact), typeof(Dog), "{Age:3,")]
        [InlineData(nameof(Tools.Many), null, "1 result\n{$type:Dog,")]
        public void AResultOfAnotherTypeThanTheMethodReturnsNamesIt(string tool, Type? type, string start)
        {
            var text = Shown(tool);
            text.ShouldStartWith(start);
            if (type == null) return;
            Given(type, Json(text)).ShouldBeOfType<Dog>().Age.ShouldBe(3);
            if (tool != nameof(Tools.Exact)) Given(typeof(Zoo), Json("{First: " + text + "}")).ShouldBeOfType<Zoo>().First?.Age.ShouldBe(3);
        }

        [Fact]
        public void AValueWithTextIdsAndObjectsIsTakenBack()
        {
            var zoo = new Zoo { First = new Dog { Chip = new Guid("01234567-89ab-cdef-0123-456789abcdef") }, Keeper = FakeHost.Lamp, Gate = new NodeName { Text = "Level/Gate 1" } };
            Binding.TryPresent(zoo, out var text).ShouldBeTrue();
            text.ShouldBe("{First:{$type:Dog,Age:0,Bark:\"a b\",Chip:\"01234567-89ab-cdef-0123-456789abcdef\"},Keeper:FakeNode#1(Lamp),Gate:{Text:\"Level/Gate 1\"}}".Replace("Age:0,Bark:\"a b\",Chip:\"01234567-89ab-cdef-0123-456789abcdef\"", Between(text, "$type:Dog,", "}")));
            var back = Given(typeof(Zoo), Json(text)).ShouldBeOfType<Zoo>();
            Binding.TryPresent(back, out var again).ShouldBeTrue();
            again.ShouldBe(text);
            back.Keeper.ShouldBeSameAs(FakeHost.Lamp);
        }

        private static string Between(string text, string from, string to) => text.Substring(text.IndexOf(from, StringComparison.Ordinal) + from.Length).Split(to)[0];

        // A type that takes any text as a name: what is a value or a reference never becomes one.
        [Theory]
        [InlineData("FakeNode#1(Lamp)", "#1")]
        [InlineData("FakeNode#1", "#1")]
        [InlineData("\"FakeNode#1(Lamp)\"", "#1")]
        [InlineData("{$ref: \"FakeNode#1\", name: \"Lamp\"}", "#1")]
        [InlineData("{$ref:FakeNode#1,name:Lamp}", "#1")]
        [InlineData("FakeNode#9(Gone)", "!does not resolve")]
        [InlineData("FakeNode#9", "!does not resolve")]
        [InlineData("{$ref: \"FakeNode#9\"}", "!does not resolve")]
        [InlineData("{InstanceID:\"12\",Path:Root/Lamp,Name:Lamp}", "!")]
        [InlineData("{Text: Root/Lamp}", "!missing")]
        [InlineData("[{Text: \"a\"}]", "!expected NodeName")]
        [InlineData("{\"a b\": 1}", "!no member 'a b'")]
        [InlineData("Enemy#2", "Enemy#2")]
        [InlineData("Root/Lamp", "Root/Lamp")]
        [InlineData("[Managers]/Player", "[Managers]/Player")]
        [InlineData("[Managers]", "[Managers]")]
        [InlineData("{x}", "{x}")]
        [InlineData("Wall (1)", "Wall (1)")]
        public void AReferenceOrALiteralIsNoName(string text, string expected)
        {
            if (expected[0] == '!') Refused(typeof(NodeName), Json(text)).ShouldContain(expected.Substring(1));
            else Given(typeof(NodeName), Json(text)).ShouldBeOfType<NodeName>().Text.ShouldBe(expected);
        }

        [Fact]
        public void AJsonReferenceIsTheObjectAndChangesNothing()
        {
            Given(typeof(FakeNode), "{\"$ref\": \"FakeNode#1\"}").ShouldBeSameAs(FakeHost.Lamp);
            Given(typeof(FakeNode), "{\"$ref\": \"FakeNode#1\", \"name\": \"its old name\"}").ShouldBeSameAs(FakeHost.Lamp);
            Given(typeof(NodeName), "{\"$ref\": \"FakeNode#1\"}").ShouldBeOfType<NodeName>().Text.ShouldBe("#1");
            Given(typeof(FakeNode[]), "[{\"$ref\": \"FakeNode#1\"}]").ShouldBeOfType<FakeNode[]>()[0].ShouldBeSameAs(FakeHost.Lamp);
            Refused(typeof(FakeNode), "{\"$ref\": \"FakeNode#1\", \"Name\": \"Other\", \"Id\": 1}").ShouldContain("Name of FakeNode#1 is another value now");
            Refused(typeof(NodeName), "{\"$ref\": \"FakeNode#9\"}").ShouldContain("does not resolve");
        }

        // A result the tool built itself: what is inside a value is written as RQL writes it, what stands alone as it is.
        [Fact]
        public void StructuredContentQuotesWhatWouldNotReadBack()
        {
            var json = JsonNode.Parse("{\"id\": \"a-1\", \"of\": {\"id\": \"a-1\", \"path\": \"a/b\", \"word\": \"up\", \"yes\": \"True\", \"é\": 1}, \"list\": [\"a.b\", \"c\"]}")!;
            var shown = Calls.Text(Binding.Result(typeof(Tools).GetMethod(nameof(Tools.Any))!, new ResponseCallTool { StructuredContent = json, Content = new List<ContentBlock>() })!);
            shown.ShouldBe("id: a-1\nof: {id: \"a-1\", path: \"a/b\", word: up, yes: \"True\", \"é\": 1}\nlist: [\"a.b\", c]");
        }
    }
}
