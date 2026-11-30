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
using System.Linq;
using System.Text.Json;
using global::Rql.Execution;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Rql.Tests
{
    public class ConvertTests
    {
        public sealed class Immutable { public Immutable(string id, int size = 3) { Id = id; Size = size; } public string Id { get; } public int Size { get; } public override string ToString() => Id + ":" + Size; }

        const string VecExpected = "Expected Vec3 — Vec3: [x, y, z]";
        const string NodeExpected = "Expected FakeNode — ref(\"FakeNode#12\") from a query";
        const string NodeNameExpected = "Expected NodeName — a node: its name or path";

        // type, the agent's JSON, the value as text or "!" + the refusal
        public static IEnumerable<object[]> Cases => new (Type type, string json, string expected)[]
        {
            // plain data: JSON or RQL text
            (typeof(int), "3", "3"), (typeof(int), "\"3\"", "3"), (typeof(int), "\"1 + 2\"", "3"), (typeof(int?), "3", "3"), (typeof(double), "\"1.5\"", "1.5"), (typeof(bool), "\"true\"", "True"),
            (typeof(string), "\"ref(\\\"FakeNode#1\\\")\"", "ref(\"FakeNode#1\")"), (typeof(string), "{\"a\": 1}", "{\"a\": 1}"), (typeof(string), "5", "5"), (typeof(string), "\"\"", ""),
            (typeof(Mode), "\"Slow\"", "Slow"), (typeof(Mode), "\"slow\"", "Slow"), (typeof(Mode?), "\"Slow\"", "Slow"),
            (typeof(int[]), "[1, 2]", "[1, 2]"), (typeof(List<string>), "[\"a\", \"b,c\"]", "[a, b,c]"), (typeof(List<int>), "\"[1, 2]\"", "[1, 2]"),
            (typeof(Dictionary<string, int>), "{\"a\": 1}", "{a=1}"), (typeof(Dictionary<string, int>), "\"{a: 1}\"", "{a=1}"),
            // engine values
            (typeof(Vec3), "[1, 2, 3]", "(1, 2, 3)"), (typeof(Vec3), "\"(1, 2, 3)\"", "(1, 2, 3)"), (typeof(Vec3), "\"[1, 2, 3]\"", "(1, 2, 3)"), (typeof(Vec3), "\"{x: 1, y: 2, z: 3}\"", "(1, 2, 3)"),
            (typeof(Vec3), "{\"x\": 1, \"z\": 3}", "(1, 0, 3)"), (typeof(Vec3), "{}", "(0, 0, 0)"), (typeof(Vec3), "\"[1, 2, 3] * 2\"", "(2, 4, 6)"), // incomplete: the rest is zero
            (typeof(Vec3?), "[1, 2, 3]", "(1, 2, 3)"), (typeof(Vec3?), "\"null\"", "null"), (typeof(List<Vec3>), "[[1, 2, 3], \"(4, 5, 6)\"]", "[(1, 2, 3), (4, 5, 6)]"),
            // objects
            (typeof(Item), "{\"name\": \"a\", \"count\": 2}", "a:2"), (typeof(Item), "\"{name: a}\"", "a:0"), (typeof(Item), "{}", ":0"),
            (typeof(Immutable), "{\"Id\": \"a\"}", "a:3"), (typeof(Immutable), "\"{Id: b, Size: 4}\"", "b:4"),
            (typeof(List<Item>), "[{\"name\": \"a\"}, {\"count\": 1}]", "[a:0, :1]"),
            // references
            (typeof(FakeNode), "\"ref(\\\"FakeNode#1\\\")\"", "Lamp#1"), (typeof(FakeNode), "\"ref('FakeNode#1')\"", "Lamp#1"), (typeof(FakeNode), "\"fake.find(\\\"Lamp\\\")\"", "Lamp#1"), (typeof(FakeObject), "\"ref(\\\"FakeAsset#2\\\")\"", "Wood#2"),
            (typeof(FakeNode), "{\"$ref\": \"FakeNode#1\", \"name\": \"Lamp\"}", "Lamp#1"), (typeof(object), "\"fake.find(\\\"Lamp\\\").Name\"", "Lamp"), (typeof(NodeName), "\"ref(\\\"FakeNode#1\\\")\"", "name:#1"),
            // text that is no expression, or an expression of nothing
            (typeof(NodeName), "\"Root/Lamp\"", "name:Root/Lamp"), (typeof(NodeName), "\"Lamp\"", "name:Lamp"), (typeof(NodeName), "\"'Lamp'\"", "name:Lamp"), (typeof(NodeName), "\"res://a.tres\"", "name:res://a.tres"),
            (typeof(object), "\"a b c\"", "a b c"), (typeof(object), "\"Root/Lamp\"", "Root/Lamp"), (typeof(object), "[1, \"a\"]", "[1, a]"), (typeof(object), "\"refs(\\\"x\\\")\"", "refs(\"x\")"), (typeof(object), "\"fakeXfind(\\\"x\\\")\"", "fakeXfind(\"x\")"),
            // null
            (typeof(JsonElement), "{\"a\": 1}", "declined"), (typeof(System.Text.Json.Nodes.JsonObject), "{\"a\": 1}", "declined"), (typeof(System.Text.Json.Nodes.JsonNode), "\"a\"", "declined"),
            (typeof(string), "null", "null"), (typeof(Vec3?), "null", "null"), (typeof(Item), "null", "null"), (typeof(object), "null", "null"), (typeof(JsonElement), "null", "declined"),
            (typeof(Vec3), "null", $"!'value': null is not allowed. {VecExpected}"), (typeof(int), "null", "!'value': null is not allowed. Expected int"),
            // refused: the reason, then the type as the tool's description shows it
            (typeof(int), "\"a\"", "!'value': expected a number. Expected int"),
            (typeof(Mode), "\"Medium\"", "!'value': expected one of Fast, Slow. Expected Fast|Slow"),
            (typeof(Vec3), "[1, 2]", $"!'value': expected (x, y, z) or [x, y, z]. {VecExpected}"),
            (typeof(Item), "{\"nme\": \"a\"}", "!'value': no member 'nme' on Item. Expected Item {name string, count int}"),
            (typeof(Item), "\"{name: }\"", "!'value': expected an expression, found '}' at 7. Expected Item {name string, count int}"),
            (typeof(FakeNode), "\"Lamp\"", $"!'value': no object named 'Lamp'. {NodeExpected}"),
            (typeof(FakeNode), "\"Root/Lamp\"", $"!'value': no object named 'Root/Lamp'. {NodeExpected}"),
            (typeof(FakeNode), "\"\\\"Lamp\\\"\"", $"!'value': no object named 'Lamp'. {NodeExpected}"),
            (typeof(FakeNode), "{\"Name\": \"a\"}", $"!'value': FakeNode is an engine object and cannot be built from an object literal; pass an existing one (e.g. ref(\"…\")). {NodeExpected}"),
            (typeof(FakeAsset), "\"ref(\\\"FakeNode#1\\\")\"", "!'value': expected FakeAsset. Expected FakeAsset — an asset: \"res://…\""),
            (typeof(NodeName), "\"\"", $"!'value': a node has a name. {NodeNameExpected}"),
            // a reference that does not resolve is never taken as text
            (typeof(object), "\" ref( \\\"FakeNode#9\\\" ) \"", "!'value': reference 'FakeNode#9' does not resolve to a live object. Expected any"),
            (typeof(object), "\"fake.find('Nope').Name\"", "!'value': no node 'Nope'. Expected any"),
            (typeof(NodeName), "\"ref(\\\"FakeNode#9\\\")\"", $"!'value': reference 'FakeNode#9' does not resolve to a live object. {NodeNameExpected}"),
            (typeof(FakeNode), "{\"$ref\": \"FakeNode#9\"}", $"!'value': reference 'FakeNode#9' does not resolve to a live object. {NodeExpected}"),
            (typeof(NodeName), "\"ref(\\\"Lamp\\\")\"", $"!'value': malformed reference 'Lamp' (expected Type#id or Type@handle); ref() takes a $ref from a query result (\"FakeNode#1\"), not a name: find it with fake.find(\"Lamp\"). {NodeNameExpected}"),
            // $ref of a type that is no engine object is data
            (typeof(Dictionary<string, string>), "{\"$ref\": \"FakeNode#1\"}", "{$ref=FakeNode#1}"),
        }.SelectMany(c => new[] { new object[] { c.type, AccessorMode.Compiled, c.json, c.expected }, new object[] { c.type, AccessorMode.Reflection, c.json, c.expected } });

        [Theory]
        [MemberData(nameof(Cases))]
        public void AnArgumentIsConvertedOrRefused(Type type, AccessorMode mode, string json, string expected) => Convert(new FakeHost(mode), type, json).ShouldBe(expected);

        [Theory]
        // The host's reason, hint, $ref rule and refusal text.
        [InlineData(typeof(FakeNode), "\"Root/Lamp\"", "!'value': the value is missing >> FakeNode — fake.find(\"FakeNode\")")]
        [InlineData(typeof(FakeNode), "\"ref('Lamp')\"", "!'value': malformed reference 'Lamp' (expected Type#id or Type@handle); find it with fake.find(\"Lamp\") >> FakeNode — fake.find(\"FakeNode\")")]
        [InlineData(typeof(Item), "{\"name\": {\"x\": \"ref('Lamp')\"}}", "?; find it with fake.find(\"Lamp\")")]
        [InlineData(typeof(FakeNode), "\"ref('FakeNode#9')\"", "!'value': reference 'FakeNode#9' does not resolve to a live object >> FakeNode — fake.find(\"FakeNode\")")]
        [InlineData(typeof(object), "{\"$ref\": \"FakeNode#1\"}", "Lamp#1")]
        [InlineData(typeof(object), "{\"$ref\": 1}", "{$ref=1}")]
        [InlineData(typeof(Vec3), "null", "!'value': null is not allowed >> Vec3 — Vec3: [x, y, z]")]
        public void TheHostDecidesTheTextsOfARefusal(Type type, string json, string expected)
        {
            var actual = Convert(new TextsHost(), type, json);
            if (expected[0] == '?') actual.ShouldContain(expected.Substring(1));
            else actual.ShouldBe(expected);
        }

        sealed class NoFindHost : FakeHost { protected internal override string? FindFunction => null; }

        [Fact]
        public void WithoutAFindFunctionTheHintSaysOnlyWhatRefTakes() => Convert(new NoFindHost(), typeof(FakeNode), "\"ref('Lamp')\"")
            .ShouldBe($"!'value': malformed reference 'Lamp' (expected Type#id or Type@handle); ref() takes a $ref from a query result (\"FakeNode#1\"), not a name. {NodeExpected}");

        [Theory]
        [InlineData("ref(\"Spawner\")", "Spawner")]
        [InlineData("[ref( 'Level/Spawner' )]", "Level/Spawner")]
        [InlineData("ref(\"Node#1\") ref(\"b\")", "b")]
        [InlineData("ref(\"Node#1\")", null)]
        [InlineData("ref(\"Node@x\")", null)]
        [InlineData("xref(\"a\")", null)]
        [InlineData("ref(\"a')", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void ANameInRefIsFound(string? text, string? expected) => RqlToolBinding.NameInRef(text).ShouldBe(expected);

        [Fact]
        public void AnUndefinedArgumentIsNull()
        {
            var method = Calls.Taking(typeof(Item));
            new RqlToolBinding(new FakeHost()).TryConvert(method, method.GetParameters()[0], default, out var value).ShouldBeTrue();
            value.ShouldBeNull();
        }

        protected static string Optionals([System.Runtime.InteropServices.Optional] int optional, int count = 3, string text = "dflt", Mode mode = Mode.Slow, int? limit = 5, Vec3 at = default, string? note = null, FakeNode? node = null)
            => string.Join("|", new object?[] { count, text, mode, limit, at, optional, note, node }.Select(Show));
        protected static string Nullables(int? limit, string? note, FakeNode? node, Vec3? at) => string.Join("|", new object?[] { limit, note, node, at }.Select(Show));
        protected static int Required(int count) => count;

        // JSON null for an optional argument counts as left out; for a required value it stays refused.
        [Theory]
        [InlineData(nameof(Optionals), "{\"count\":null,\"text\":null,\"mode\":null,\"limit\":null,\"at\":null,\"optional\":null,\"note\":null,\"node\":null}", "Success: 3|dflt|Slow|5|(0, 0, 0)|0|null|null")]
        [InlineData(nameof(Optionals), "{}", "Success: 3|dflt|Slow|5|(0, 0, 0)|0|null|null")]
        [InlineData(nameof(Nullables), "{\"limit\":null,\"note\":null,\"node\":null,\"at\":null}", "Success: null|null|null|null")]
        [InlineData(nameof(Required), "{\"count\":null}", "!'count': null is not allowed. Expected int")]
        public async System.Threading.Tasks.Task NullForAnOptionalArgumentCountsAsLeftOut(string name, string json, string expected)
        {
            var manager = Calls.Manager(null, ("tool", typeof(ConvertTests).GetMethod(name, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!));
            manager.ToolBinding = new RqlToolBinding(new FakeHost());
            var answer = await Calls.Call(manager, "tool", json);
            if (expected[0] == '!') answer.ShouldContain(expected.Substring(1));
            else answer.ShouldBe(expected);
        }

        sealed class AskedHost : FakeHost
        {
            public Type? Asked;
            protected internal override bool AcceptsRefObject(Type type) { Asked = type; return false; }
        }

        [Fact]
        public void TheHostIsAskedForTheTypeItselfNotItsNullable()
        {
            var host = new AskedHost();
            Convert(host, typeof(Vec3?), "{\"$ref\": \"FakeNode#1\"}").ShouldStartWith("!");
            host.Asked.ShouldBe(typeof(Vec3));
        }

        [Fact]
        public void TheEngineOfEachCallIsUsed()
        {
            var host = new FakeHost();
            var binding = new RqlToolBinding(host);
            Convert(binding, typeof(FakeNode), "\"ref('FakeNode#1')\"").ShouldBe("Lamp#1");
            host.Rql = new RqlEngine(); // another one: it resolves no reference
            Convert(binding, typeof(FakeNode), "\"ref('FakeNode#1')\"").ShouldStartWith("!'value': reference 'FakeNode#1' does not resolve");
        }

        static string Convert(FakeHost host, Type type, string json) => Convert(new RqlToolBinding(host), type, json);

        static string Convert(RqlToolBinding binding, Type type, string json)
        {
            try { return Calls.TryConvert(binding, type, json, out var value) ? Show(value) : "declined"; }
            catch (ArgumentException e) { return "!" + e.Message; }
        }

        internal static string Show(object? value) => value switch
        {
            null => "null",
            string s => s,
            FakeObject o => o.Name + "#" + o.Id,
            NodeName n => "name:" + n.Text,
            Item i => i.name + ":" + i.count,
            System.Collections.IDictionary d => "{" + string.Join(", ", d.Keys.Cast<object>().Select(k => k + "=" + Show(d[k]))) + "}",
            IDictionary<string, object?> d => "{" + string.Join(", ", d.Select(kv => kv.Key + "=" + Show(kv.Value))) + "}",
            System.Collections.IEnumerable list => "[" + string.Join(", ", list.Cast<object?>().Select(Show)) + "]",
            _ => FormattableString.Invariant($"{value}"),
        };
    }
}
