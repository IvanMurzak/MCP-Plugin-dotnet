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
using global::Rql.Execution;
using TypeInfo = global::Rql.Execution.TypeInfo;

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
            public static Animal[] Same() => new Animal[] { new Dog { Age = 3 }, new Dog { Age = 4 } };
            public static object Untyped() => new List<Dog> { new Dog { Age = 3 }, new Dog { Age = 4 } };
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
        [InlineData(nameof(Tools.Same), null, "2 results of $type Dog\nAge|Bark|Chip\n3|a b|")]
        [InlineData(nameof(Tools.Untyped), null, "2 results of $type \"com.IvanMurzak.McpPlugin.Rql.Tests.GivenBackTests+Dog\"\nAge|")]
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
        [InlineData("[FakeNode#9(Gone)]", "!")]
        [InlineData("[FakeNode#1(Lamp)]", "!")]
        [InlineData("[ref(\"FakeNode#9\")]", "!")]
        [InlineData("[\"a\",\"b\"]", "!")]
        [InlineData("[0, 0, 0]", "!")]
        [InlineData("( ref(\"FakeNode#9\") )", "!does not resolve")]
        [InlineData("{`a`: 1}", "!no member 'a'")]
        [InlineData("error(getter-threw)", "!")]
        [InlineData("…", "!shortened")]
        [InlineData("…+3", "!shortened")]
        [InlineData("\"Root\"…+12", "!shortened")]
        [InlineData("Root/La…+12", "!shortened")]
        [InlineData("[a,b,…+3]", "!")]
        [InlineData("[…]", "!")]
        [InlineData("1 result\nFakeNode#1(Lamp)", "!")]
        [InlineData("2 results\nname|count\na|1\nb|2", "!shortened")]
        [InlineData("FakeNode#1(2)/Bulb", "!")]
        [InlineData("FakeNode#1 copy", "!")]
        [InlineData("\"ref(\\\"FakeNode#1\\\")\"", "!without quotes")]
        [InlineData("{$ref: \"Lamp\"}", "!malformed reference 'Lamp'")]
        [InlineData("[a,b]", "!")]
        [InlineData("[[FakeNode#9(Gone)]]", "!")]
        [InlineData("[[FakeNode#1(Lamp)]]", "!")]
        [InlineData("[[1,2]]", "!")]
        [InlineData("[[{Text:a}]]", "!")]
        [InlineData("[ref(\"FakeNode#9\").Name]", "!")]
        [InlineData("[fake.find(\"Gone\").Name - 1]", "!")]
        [InlineData("[\"a]\",…+2", "!shortened")]
        [InlineData("[[Managers]]", "[[Managers]]")]
        [InlineData("[[Level-1]]", "[[Level-1]]")]
        [InlineData("[[[x]]]", "[[[x]]]")]
        [InlineData("[Loading…]", "[Loading…]")]
        [InlineData("[UI] Loading…", "[UI] Loading…")]
        [InlineData("{0} wait…", "{0} wait…")]
        [InlineData("[]", "!")]
        [InlineData("12 results", "12 results")]
        [InlineData("3 results found:\nx", "3 results found:\nx")]
        [InlineData("Loading…", "Loading…")]
        [InlineData("[Level-1]", "[Level-1]")]
        [InlineData("[1]", "[1]")]
        [InlineData("error(1)", "error(1)")]
        [InlineData("ref(x)", "ref(x)")]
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

        // Nested texts too, as an agent gives a list of shown elements.
        [Theory]
        [InlineData("[\"ref(\\\"FakeNode#1\\\")\"]", "without quotes")]
        [InlineData("[\"FakeNode#9(Gone)\"]", "does not resolve")]
        public void NestedReferencesAreNoNames(string json, string why) => Refused(typeof(NodeName[]), json).ShouldContain(why);

        // Where any value is taken: a text is that text, a reference is an object or refused.
        [Theory]
        [InlineData("2020-01-02", "2020-01-02")]
        [InlineData("12-3", "12-3")]
        [InlineData("a/b", "a/b")]
        [InlineData("Loading…", "Loading…")]
        [InlineData("Issue#12(fix)", "Issue#12(fix)")]
        [InlineData("3 results\na", "3 results\na")]
        [InlineData("( Issue#12 )", "( Issue#12 )")]
        [InlineData("[Issue#12]", "[Issue#12]")]
        [InlineData("[Loading…]", "[Loading…]")]
        [InlineData("[INFO] a: [loading…]", "[INFO] a: [loading…]")]
        [InlineData("{count:N0} items loading…", "{count:N0} items loading…")]
        [InlineData("{user: hi} please wait…", "{user: hi} please wait…")]
        [InlineData("[UI] Loading…", "[UI] Loading…")]
        [InlineData("{x}", "{x}")]
        [InlineData("Page#1(x).Title", "Page#1(x).Title")]
        [InlineData("-5", -5d)]
        [InlineData("5", 5d)]
        [InlineData("Enemy#2", "Enemy#2")]
        public void AnyValueOfAText(string text, object expected) => Given(typeof(object), Json(text)).ShouldBe(expected);

        // What names an object, a type or what was left out is no text.
        [Theory]
        [InlineData("{$type:\"com.IvanMurzak.McpPlugin.Rql.Tests.GivenBackTests+Dog\",Nope:1}")]
        [InlineData("[{$type:\"com.IvanMurzak.McpPlugin.Rql.Tests.GivenBackTests+Dog\",Nope:1}]")]
        [InlineData("{Age:3,X:error(getter-threw)}")]
        [InlineData("{Age: 3, Bark: …}")]
        [InlineData("{Age:3, X: …, B: 1}")]
        [InlineData("[FakeNode#1(Lamp),…+3]")]
        [InlineData("{a: FakeNode#9(Gone), b: …}")]
        [InlineData("( FakeNode#9 )")]
        [InlineData("( ref(\"Gone#9\") )")]
        [InlineData("{a: fake.find(\"Gone\")}")]
        [InlineData("[fake.find(\"Gone\")]")]
        [InlineData("{a: ref(\"FakeNode#9\").Name}")]
        public void NoTextWhereAnyValueIsTaken(string text) => Refused(typeof(object), Json(text));

        [Theory]
        [InlineData(typeof(Uri), "http://x/a…")]
        [InlineData(typeof(Uri), "Page#1(x)")]
        [InlineData(typeof(char), "…")]
        public void TextsOfScalars(Type type, string text) => Given(type, Json(text))!.ToString().ShouldBe(text);

        [Fact]
        public void AnyValueOfAReference()
        {
            Given(typeof(object), Json("FakeNode#1(Lamp)")).ShouldBeSameAs(FakeHost.Lamp);
            Given(typeof(List<object>), Json("[FakeNode#1(Lamp)]")).ShouldBeOfType<List<object?>>()[0].ShouldBeSameAs(FakeHost.Lamp);
            foreach (var (type, text) in new[] { (typeof(object), "FakeNode#9(Gone)"), (typeof(object), "FakeNode#9"), (typeof(object), "{$ref: FakeNode#9}"), (typeof(object[]), "[{$ref: FakeNode#9}]"), (typeof(Dictionary<string, object>), "{a:{$ref: FakeNode#9}}"), (typeof(List<object>), "[FakeNode#9(Gone)]"), (typeof(object[]), "[FakeNode#9(Gone)]") })
                Should.Throw<ArgumentException>(() => Given(type, Json(text)), type + text).Message.ShouldContain("does not resolve");
        }

        // An object of the host's is never read by its class's converter.
        [System.Text.Json.Serialization.JsonConverter(typeof(MarkedConverter))]
        public sealed class Marked : FakeNode { }
        public sealed class MarkedConverter : System.Text.Json.Serialization.JsonConverter<Marked>
        {
            public override Marked Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) { reader.Skip(); return new Marked { Id = -77 }; }
            public override void Write(Utf8JsonWriter writer, Marked value, JsonSerializerOptions options) => writer.WriteStringValue("x");
        }
        [System.Text.Json.Serialization.JsonConverter(typeof(WordConverter))]
        public sealed class Word { public string Text = ""; }
        public sealed class WordConverter : System.Text.Json.Serialization.JsonConverter<Word>
        {
            public override Word Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => new Word { Text = reader.GetString()! };
            public override void Write(Utf8JsonWriter writer, Word value, JsonSerializerOptions options) => writer.WriteStringValue(value.Text);
        }

        [Fact]
        public void ConvertersAndReferences()
        {
            var marked = new Marked { Id = 5, Name = "M" };
            var host = new FakeHost();
            host.Rql!.ResolveStableRef = (type, id) => id == "5" ? marked : null;
            var binding = new RqlToolBinding(host);
            foreach (var json in new[] { "{\"$ref\": \"Marked#5\"}", "\"Marked#5\"", "\"Marked#5(M)\"", "\"ref(\\\"Marked#5\\\")\"" })
            {
                Calls.TryConvert(binding, typeof(Marked), json, out var value).ShouldBeTrue();
                value.ShouldBeSameAs(marked);
            }
            foreach (var text in new[] { "C#1(x)", "Page#1", "a…", "FakeNode#hi there" }) Given(typeof(Word), Json(text)).ShouldBeOfType<Word>().Text.ShouldBe(text);
            Given(typeof(Word), "\"a b\"").ShouldBeOfType<Word>().Text.ShouldBe("a b");
        }

        public sealed class Work<T> : Task<T> { public Work(T value) : base(() => value) { RunSynchronously(); } }
        public static Work<Animal> Worked() => new Work<Animal>(new Dog());

        [Fact]
        public void ATasksValueNamesItsType() =>
            Calls.Text(Binding.Result(typeof(GivenBackTests).GetMethod(nameof(Worked))!, new Dog())!).ShouldStartWith("{$type:Dog,");

        [Fact]
        public void EscapesOfJsonReadBack()
        {
            var binding = new RqlToolBinding(new FakeHost()) { Escaping = ToolTextEscaping.Json };
            var response = new ResponseCallTool { StructuredContent = JsonNode.Parse("{\"of\": {\"b\": \"a\\b\\f/b\"}}")!, Content = new List<ContentBlock>() };
            var shown = Calls.Text(binding.Result(typeof(Tools).GetMethod(nameof(Tools.Any))!, response)!).Substring("of: ".Length);
            Given(typeof(Dictionary<string, string>), Json(shown)).ShouldBeOfType<Dictionary<string, string>>()["b"].ShouldBe("a\b\f/b");
        }

        // A result the tool built itself: what is inside a value is written as RQL writes it, what stands alone as it is.
        [Fact]
        public void StructuredContentQuotesWhatWouldNotReadBack()
        {
            var json = JsonNode.Parse("{\"id\": \"a-1\", \"of\": {\"id\": \"a-1\", \"path\": \"a/b\", \"word\": \"up\", \"yes\": \"True\", \"é\": 1}, \"list\": [\"a.b\", \"c\"]}")!;
            var shown = Calls.Text(Binding.Result(typeof(Tools).GetMethod(nameof(Tools.Any))!, new ResponseCallTool { StructuredContent = json, Content = new List<ContentBlock>() })!);
            shown.ShouldBe("id: a-1\nof: {id: \"a-1\", path: \"a/b\", word: up, yes: \"True\", \"é\": 1}\nlist: [\"a.b\", c]");
        }

        // ------------------------------------------------------------ what is gone

        public struct Handle { public int Value { get; set; } }
        public struct Def { public Handle A { get; set; } public int N { get; set; } }
        private sealed class HandleAdapter : RqlTypeAdapter<Handle> { protected override bool? Alive(Handle h) => h.Value != 0; }
        private sealed class NamedHandleAdapter : RqlTypeAdapter
        {
            public NamedHandleAdapter() : base(typeof(Handle)) { }
            public override AdapterOutcome TryCoerce(object? value, Type target, RqlKernel kernel, out object? result, out string? reason)
            {
                (result, reason) = (null, value == null ? "a handle is not null" : null);
                return reason == null ? AdapterOutcome.NotHandled : AdapterOutcome.Failed;
            }
        }
        private sealed class HandleHost : FakeHost
        {
            public HandleHost() { Rql!.AddAdapter(new HandleAdapter()); }
            protected internal override bool IsEngineType(Type type) => base.IsEngineType(type) || type == typeof(Def) || type == typeof(Handle);
            protected internal override IReadOnlyList<KeyValuePair<string, MemberAccessor>>? JsonMembers(TypeInfo info) => LiteralMembers(info);
        }

        [Fact]
        public void ADeadHandleIsNullInJson()
        {
            var options = new JsonSerializerOptions { Converters = { new RqlJsonConverter(new HandleHost()) } };
            JsonSerializer.Serialize(default(Def), options).ShouldBe("{\"A\":null,\"N\":0}");
            JsonSerializer.Serialize(new Def { A = new Handle { Value = 5 } }, options).ShouldBe("{\"A\":{\"Value\":5},\"N\":0}");
            Should.Throw<JsonException>(() => JsonSerializer.Deserialize<Def>("{\"A\":null}", options)).Message.ShouldContain("leave the key out");
            var host = new HandleHost();
            host.Rql!.AddAdapter(new NamedHandleAdapter());
            options = new JsonSerializerOptions { Converters = { new RqlJsonConverter(host) } };
            foreach (var (type, json) in new[] { (typeof(Def), "{\"A\":null}"), (typeof(Handle), "null") })
            {
                Should.Throw<JsonException>(() => JsonSerializer.Deserialize(json, type, options)).Message.ShouldContain("a handle is not null");
                Should.Throw<ArgumentException>(() => Calls.TryConvert(new RqlToolBinding(host), type, json, out _)).Message.ShouldContain(type == typeof(Def) ? "a handle is not null" : "null is not allowed");
            }
            Should.Throw<ArgumentException>(() => Calls.TryConvert(new RqlToolBinding(new HandleHost()), typeof(Handle), "null", out _)).Message.ShouldStartWith("'value': null is not allowed.");
        }

        [Fact]
        public void AReferenceToWhatIsGoneIsStaleNotNull()
        {
            var host = new FakeHost();
            var gone = new FakeNode { Id = -1, Name = "Gone" };
            host.Rql!.ResolveStableRef = (type, id) => id == "3" ? gone : null;
            host.Rql.AddFunction("fake.find", _ => gone);
            var binding = new RqlToolBinding(host);
            string Why(Type type, string json) => Should.Throw<ArgumentException>(() => Calls.TryConvert(binding, type, json, out _), type + json).Message;
            foreach (var text in new[] { "ref(\"FakeNode#3\")", "FakeNode#3(Gone)", "FakeNode#3", "{$ref: \"FakeNode#3\"}", "fake.find(\"Gone\")" })
            {
                foreach (var type in new[] { typeof(FakeNode), typeof(NodeName), typeof(object) }) Why(type, Json(text)).ShouldContain("destroyed");
                Why(typeof(Zoo), Json("{Keeper: " + text + "}")).ShouldContain("destroyed");
                Why(typeof(FakeNode[]), Json("[" + text + "]")).ShouldContain("destroyed");
            }
            Why(typeof(FakeNode), "{\"$ref\": \"FakeNode#3\"}").ShouldContain("destroyed");
            host.Rql.AddFunction("other.get", _ => gone);
            foreach (var text in new[] { "other.get(\"x\")", "other.get()", "( fake.find(\"Gone\") )", "coalesce(fake.find(\"Gone\"), null)", "fake.find(x)" })
                foreach (var type in new[] { typeof(object), typeof(NodeName), typeof(FakeNode) }) Why(type, Json(text)).ShouldContain("destroyed");
            foreach (var json in new[] { "null", "\"null\"" })
            {
                Calls.TryConvert(binding, typeof(FakeNode), json, out var none).ShouldBeTrue();
                none.ShouldBeNull();
            }
            Calls.TryConvert(binding, typeof(Zoo), "{\"Keeper\": null}", out var zoo).ShouldBeTrue();
            ((Zoo)zoo!).Keeper.ShouldBeNull();
        }

        [Fact]
        public void AValueThatNoMethodReturnedIsShown() => Calls.Text(Binding.Result(null!, new Dog { Age = 3 })!).ShouldStartWith("{Age:3,");
    }
}
