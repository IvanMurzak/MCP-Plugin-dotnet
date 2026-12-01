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
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging.Abstractions;
using global::Rql.Execution;
using Shouldly;
using Xunit;
using JsonSerializer = System.Text.Json.JsonSerializer;
using TypeInfo = global::Rql.Execution.TypeInfo;

namespace com.IvanMurzak.McpPlugin.Rql.Tests
{
    public class JsonConverterTests
    {
        public class Holder { public Vec3 At; public Vec3? Maybe; public List<FakeNode?>? Nodes; public object? Any; }

        static Reflector NewReflector(RqlHost host, params JsonConverter[] more)
        {
            var reflector = new Reflector();
            reflector.JsonSerializer.AddConverter(new RqlJsonConverter(host));
            foreach (var converter in more) reflector.JsonSerializer.AddConverter(converter);
            return reflector;
        }

        static JsonSerializerOptions Options(RqlHost host, params JsonConverter[] more) => NewReflector(host, more).JsonSerializerOptions;

        static string Write(object? value, JsonSerializerOptions options) => JsonSerializer.SerializeToNode(value, options)?.ToJsonString() ?? "null";

        static string Read(string json, Type type, JsonSerializerOptions options)
        {
            try { return ConvertTests.Show(JsonSerializer.Deserialize(json, type, options)); }
            catch (JsonException e) { return "!" + e.Message; }
        }

        // ------------------------------------------------------------ which types

        [Theory]
        [InlineData(typeof(Vec3), true)]
        [InlineData(typeof(Vec3?), true)]
        [InlineData(typeof(FakeNode), true)]
        [InlineData(typeof(Hit), true)]
        [InlineData(typeof(Vec3[]), false)]
        [InlineData(typeof(List<Vec3>), false)]
        [InlineData(typeof(Holder), false)]
        [InlineData(typeof(Mode), false)]
        [InlineData(typeof(int?), false)]
        [InlineData(typeof(object), false)]
        [InlineData(typeof(OwnNode), false)] // the type says how
        [InlineData(typeof(DerivedOwnNode), true)] // System.Text.Json does not inherit that
        public void OnlyTheEnginesTypesAreClaimed(Type type, bool expected)
        {
            var host = new FakeHost { Rql = null }; // without an engine: schemas are made when a plugin is built
            new RqlJsonConverter(host).CanConvert(type).ShouldBe(expected);
        }

        sealed class OwnNodeConverter : JsonConverter<OwnNode>
        {
            public override OwnNode Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => new() { Name = reader.GetString()! };
            public override void Write(Utf8JsonWriter writer, OwnNode value, JsonSerializerOptions options) => writer.WriteStringValue("own " + value.Name);
        }

        [JsonConverter(typeof(OwnNodeConverter))] public class OwnNode : FakeNode { }
        public class DerivedOwnNode : OwnNode { }

        sealed class XConverter : JsonConverter<Vec3>
        {
            public override Vec3 Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => new(reader.GetInt32(), 0, 0);
            public override void Write(Utf8JsonWriter writer, Vec3 value, JsonSerializerOptions options) => writer.WriteNumberValue((int)value.x);
        }

        sealed class XFactory : JsonConverterFactory
        {
            private readonly JsonConverter? _made;
            public XFactory(JsonConverter? made) { _made = made; }
            public override bool CanConvert(Type type) => type == typeof(Vec3);
            public override JsonConverter? CreateConverter(Type type, JsonSerializerOptions options) => _made;
        }

        [Fact]
        public void AnotherConverterOfTheOptionsWins()
        {
            var at = new Holder { At = new Vec3(7, 8, 9), Maybe = new Vec3(6, 5, 4) };
            foreach (var other in new JsonConverter[] { new XConverter(), new XFactory(new XConverter()) })
            {
                var options = Options(new FakeHost(), other);
                Write(at, options).ShouldBe("{\"At\":7,\"Maybe\":6}");
                Write(new List<Vec3?> { new Vec3(1, 2, 3), null }, options).ShouldBe("[1,null]");
                Read("[7, null]", typeof(List<Vec3?>), options).ShouldBe("[(7, 0, 0), null]");
                Read("{\"Maybe\": 5}", typeof(Holder), options).ShouldContain("Holder");
                JsonSerializer.Deserialize<Holder>("{\"Maybe\": 5}", options)!.Maybe.ShouldBe(new Vec3(5, 0, 0));
                JsonSerializer.Deserialize<Vec3?>("null", options).ShouldBeNull();
            }
            Write(at, Options(new FakeHost(), new XFactory(null))).ShouldBe("{\"At\":\"(7, 8, 9)\",\"Maybe\":\"(6, 5, 4)\"}");
            Write(new OwnNode { Name = "a" }, Options(new FakeHost())).ShouldBe("\"own a\"");
            Write(new DerivedOwnNode { Id = 5, Name = "a" }, Options(new FakeHost())).ShouldBe("{\"$ref\":\"DerivedOwnNode#5\",\"name\":\"a\"}");
        }

        [Fact]
        public void OfTwoHostsInOneReflectorTheFirstConverts()
        {
            Write(new Vec3(1, 2, 3), Options(new FakeHost(), new RqlJsonConverter(new TextsHost()))).ShouldBe("\"(1, 2, 3)\"");
            Write(new Vec3(1, 2, 3), Options(new TextsHost(), new RqlJsonConverter(new FakeHost()))).ShouldBe("{\"x\":1,\"y\":2,\"z\":3}");
        }

        // ------------------------------------------------------------ writing

        static readonly Box3 Box = new() { Min = new Vec3(1, 2, 3), Size = new Vec3(4, 5, 6), Weight = 0.5 };

        public static IEnumerable<object[]> Written => new (string name, object? value, string presented, string members)[]
        {
            ("vector", new Vec3(1, 2.5f, 3), "\"(1, 2.5, 3)\"", "{\"x\":1,\"y\":2.5,\"z\":3}"),
            ("NaN", new Vec3(float.NaN, float.PositiveInfinity, float.NegativeInfinity), "\"(NaN, Infinity, -Infinity)\"", "{\"x\":\"NaN\",\"y\":\"Infinity\",\"z\":\"-Infinity\"}"),
            ("double NaN", new Box3 { Weight = double.NaN }, "{\"Min\":\"(0, 0, 0)\",\"Size\":\"(0, 0, 0)\",\"Center\":\"(0, 0, 0)\",\"Weight\":\"NaN\"}",
                "{\"min\":{\"x\":0,\"y\":0,\"z\":0},\"Size\":{\"x\":0,\"y\":0,\"z\":0},\"Weight\":\"NaN\"}"),
            ("box", Box, "{\"Min\":\"(1, 2, 3)\",\"Size\":\"(4, 5, 6)\",\"Center\":\"(1, 2, 3)\",\"Weight\":0.5}", "{\"min\":{\"x\":1,\"y\":2,\"z\":3},\"Size\":{\"x\":4,\"y\":5,\"z\":6},\"Weight\":0.5}"),
            ("object", FakeHost.Lamp, "{\"$ref\":\"FakeNode#1\",\"name\":\"Lamp\"}", "{\"$ref\":\"FakeNode#1\",\"name\":\"Lamp\"}"),
            // A getter that throws is left out, an object it refers to is its reference, obsolete and read-only members are not shown.
            ("hit", new Hit { Point = new Vec3(1, 2, 3), Node = FakeHost.Lamp }, "", "{\"Point\":{\"x\":1,\"y\":2,\"z\":3},\"Node\":{\"$ref\":\"FakeNode#1\",\"name\":\"Lamp\"},\"Near\":{\"$ref\":\"FakeNode#1\",\"name\":\"Lamp\"}}"),
            ("shared state", new Module { At = new Vec3(1, 2, 3) }, "{\"At\":\"(1, 2, 3)\"}", "{\"At\":\"(1, 2, 3)\"}"),
            ("freed object", new FakeNode { Id = -1 }, "null", "null"),
            ("handle", new Rid(5), "{\"Value\":5}", "{\"Value\":5}"), // nothing a literal sets
            ("list", new List<Vec3?> { new Vec3(1, 2, 3), null }, "[\"(1, 2, 3)\",null]", "[{\"x\":1,\"y\":2,\"z\":3},null]"),
            ("holder", new Holder { At = new Vec3(1, 2, 3), Nodes = new() { FakeHost.Lamp, null }, Any = FakeHost.Asset },
                "{\"At\":\"(1, 2, 3)\",\"Nodes\":[{\"$ref\":\"FakeNode#1\",\"name\":\"Lamp\"},null],\"Any\":{\"$ref\":\"FakeAsset#2\",\"name\":\"Wood\"}}",
                "{\"At\":{\"x\":1,\"y\":2,\"z\":3},\"Nodes\":[{\"$ref\":\"FakeNode#1\",\"name\":\"Lamp\"},null],\"Any\":{\"$ref\":\"FakeAsset#2\",\"name\":\"Wood\"}}"),
        }.Select(c => new object[] { c.name, c.value!, c.presented, c.members });

        [Theory]
        [MemberData(nameof(Written))]
        public void AValueIsWrittenAsAResultOrAsItsMembers(string name, object value, string presented, string members)
        {
            foreach (var mode in new[] { AccessorMode.Compiled, AccessorMode.Reflection })
            {
                if (presented != "") Write(value, Options(new FakeHost(mode))).ShouldBe(presented, name);
                Write(value, Options(new TextsHost(mode))).ShouldBe(members, name);
            }
        }

        // The host gave up waiting, the action runs later: what the thread serializes next must not get its output.
        [Fact]
        public void AWriteTheHostAbandonedChangesNothingElse()
        {
            Action? late = null;
            var options = Options(new TextsHost { Main = action => { late = action; throw new TimeoutException("blocked"); } });
            var other = Options(new FakeHost(), new XFactory(new RunsConverter(() => late!())));
            Should.Throw<TimeoutException>(() => JsonSerializer.Serialize(new Hit { Point = new Vec3(1, 2, 3) }, options));
            Write(new List<Vec3> { new(1, 2, 3) }, other).ShouldBe("[\"other\"]");
            Should.Throw<TimeoutException>(() => JsonSerializer.Deserialize<FakeNode>("{\"$ref\": \"FakeNode#1\"}", options));
            GC.Collect();
            late!(); // reads JSON of its own
        }

        sealed class RunsConverter : JsonConverter<Vec3>
        {
            private readonly Action _run;
            public RunsConverter(Action run) { _run = run; }
            public override Vec3 Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new NotSupportedException();
            public override void Write(Utf8JsonWriter writer, Vec3 value, JsonSerializerOptions options) { _run(); writer.WriteStringValue("other"); }
        }

        [Fact]
        public void AMainThreadValueIsIndentedAsTheOptionsSay()
        {
            var reflector = NewReflector(new TextsHost());
            reflector.JsonSerializerOptions.WriteIndented.ShouldBeTrue();
            JsonSerializer.Serialize(new Hit { Point = new Vec3(1, 2, 3) }, reflector.JsonSerializerOptions).Replace("\r", "")
                .ShouldBe("{\n  \"Point\": {\n    \"x\": 1,\n    \"y\": 2,\n    \"z\": 3\n  },\n  \"Node\": null,\n  \"Near\": null\n}");
        }

        sealed class ClaimsHost : FakeHost { protected internal override bool IsEngineType(Type type) => type == typeof(List<string>) || type == typeof(Mode); }

        [Fact]
        public void AnEnginesListAndEnumAreWrittenAsTheyAreShown()
        {
            var options = new JsonSerializerOptions();
            options.Converters.Add(new RqlJsonConverter(new ClaimsHost()));
            Write(Mode.Slow, options).ShouldBe("\"Slow\"");
            Write(new List<string>(), options).ShouldBe("[]");
            Write(new List<string> { "a" }, options).ShouldBe("[\"a\"]");
            var large = JsonSerializer.SerializeToNode(Enumerable.Repeat(new string('a', 1000), 200).ToList(), options)!.AsArray();
            large.Count.ShouldBeInRange(10, 199);
            large[^1]!.GetValue<string>().ShouldBe("…+" + (200 - (large.Count - 1))); // shortened, and it says so
        }

        [Fact]
        public void EveryElementOfALargeListIsWritten() => JsonSerializer.SerializeToNode(Enumerable.Repeat(new Vec3(1, 2, 3), 20_000).ToList(), Options(new FakeHost()))!.AsArray().Count.ShouldBe(20_000);

        [Fact]
        public void AnUnknownMemberIsTheHostsError() =>
            Should.Throw<ArgumentException>(() => Write(new Vec3(), Options(new BadMembersHost()))).Message.ShouldBe("Vec3 has no member 'nope'");

        sealed class BadMembersHost : FakeHost
        {
            protected internal override IReadOnlyList<KeyValuePair<string, MemberAccessor>>? JsonMembers(TypeInfo info) => NamedMembers(info, "x=nope");
        }

        // ------------------------------------------------------------ reading

        [Theory]
        [InlineData(typeof(Vec3), "[1, 2, 3]", "(1, 2, 3)")]
        [InlineData(typeof(Vec3), "\"(1, 2, 3)\"", "(1, 2, 3)")]
        [InlineData(typeof(Vec3), "\"[1, 2, 3] * 2\"", "(2, 4, 6)")]
        [InlineData(typeof(Vec3), "{\"x\": 1, \"z\": 3}", "(1, 0, 3)")]
        [InlineData(typeof(Vec3?), "[1, 2, 3]", "(1, 2, 3)")]
        [InlineData(typeof(Vec3?), "null", "null")]
        [InlineData(typeof(Vec3?), "\"null\"", "null")]
        [InlineData(typeof(List<Vec3>), "[[1, 2, 3], \"(4, 5, 6)\"]", "[(1, 2, 3), (4, 5, 6)]")]
        [InlineData(typeof(FakeNode), "null", "null")]
        [InlineData(typeof(FakeNode), "\"ref('FakeNode#1')\"", "Lamp#1")]
        [InlineData(typeof(FakeNode), "\"fake.find(\\\"Lamp\\\")\"", "Lamp#1")]
        [InlineData(typeof(FakeNode), "{\"$ref\": \"FakeNode#1\", \"name\": \"Lamp\"}", "Lamp#1")]
        [InlineData(typeof(FakeNode[]), "[{\"$ref\": \"FakeNode#1\"}, null]", "[Lamp#1, null]")]
        [InlineData(typeof(Vec3), "null", "!null is not allowed for a Vec3")]
        [InlineData(typeof(List<Vec3>), "[null]", "!null is not allowed for a Vec3")]
        [InlineData(typeof(Vec3), "[1, 2]", "!expected (x, y, z) or [x, y, z]. Expected Vec3 — Vec3: [x, y, z]")]
        [InlineData(typeof(Vec3?), "\"[1\"", "!expected ']' to close list, found end of query at 2. Expected Vec3 — Vec3: [x, y, z]")]
        [InlineData(typeof(FakeNode), "\"Lamp\"", "!no object named 'Lamp'. Expected FakeNode — ref(\"FakeNode#12\") from a query")]
        [InlineData(typeof(FakeNode), "{\"$ref\": \"FakeNode#9\"}", "!reference 'FakeNode#9' does not resolve to a live object. Expected FakeNode — ref(\"FakeNode#12\") from a query")]
        [InlineData(typeof(FakeNode), "5", "!expected FakeNode. Expected FakeNode — ref(\"FakeNode#12\") from a query")]
        public void AValueIsReadAsAnArgumentIs(Type type, string json, string expected)
        {
            foreach (var mode in new[] { AccessorMode.Compiled, AccessorMode.Reflection }) Read(json, type, Options(new FakeHost(mode))).ShouldBe(expected);
        }

        [Theory]
        [InlineData(typeof(Vec3), "{\"x\": \"NaN\", \"y\": \"Infinity\", \"z\": \"-Infinity\"}", "(NaN, Infinity, -Infinity)")]
        [InlineData(typeof(Vec3), "{\"z\": \"-Infinity\"}", "(0, 0, -Infinity)")]
        [InlineData(typeof(Vec3), "[1, \"NaN\", 2]", "(1, NaN, 2)")]
        [InlineData(typeof(Vec3), "[1, 2]", "!expected (x, y, z) or [x, y, z] >> Vec3")] // the host's refusal text
        [InlineData(typeof(FakeNode), "5", "!expected FakeNode >> FakeNode")]
        [InlineData(typeof(Vec3?), "null", "null")]
        public void TheHostDecidesTheJsonOfItsTypes(Type type, string json, string expected)
        {
            foreach (var mode in new[] { AccessorMode.Compiled, AccessorMode.Reflection }) Read(json, type, Options(new TextsHost(mode))).ShouldBe(expected);
        }

        public struct Tag { public string? Name { get; set; } public double Weight { get; set; } }

        sealed class TagHost : FakeHost
        {
            public bool Plain;
            protected internal override bool IsEngineType(Type type) => type == typeof(Tag);
            protected internal override bool IsPlainValue(Type type) => Plain;
            protected internal override IReadOnlyList<KeyValuePair<string, MemberAccessor>>? JsonMembers(TypeInfo info) => LiteralMembers(info);
        }

        [Theory]
        [InlineData(true, "Infinity", 1, true)]
        [InlineData(true, "a", double.NaN, true)]
        [InlineData(false, "NaN", 1, true)]
        [InlineData(false, "a", double.NaN, false)] // only plain values have the form
        public void ATextThatReadsLikeNaNStaysText(bool plain, string name, double weight, bool readBack)
        {
            var options = Options(new TagHost { Plain = plain });
            var json = JsonSerializer.Serialize(new Tag { Name = name, Weight = weight }, options);
            if (readBack) JsonSerializer.Deserialize<Tag>(json, options).ShouldBe(new Tag { Name = name, Weight = weight });
            else Should.Throw<JsonException>(() => JsonSerializer.Deserialize<Tag>(json, options));
        }

        [Fact]
        public void MembersAreReadBack()
        {
            var options = Options(new TextsHost());
            JsonSerializer.Deserialize<Vec3>(Write(new Vec3(float.NaN, 2, float.PositiveInfinity), options), options).ShouldBe(new Vec3(float.NaN, 2, float.PositiveInfinity));
            var box = JsonSerializer.Deserialize<Box3>(Write(new Box3 { Min = new Vec3(1, 2, 3), Size = new Vec3(0, float.NaN, 0), Weight = double.NegativeInfinity }, options), options);
            (box.Min, box.Size, box.Weight).ShouldBe((new Vec3(1, 2, 3), new Vec3(0, float.NaN, 0), double.NegativeInfinity));
            // Presented values have no such form: the text "NaN" is no number.
            Read("{\"x\": \"NaN\"}", typeof(Vec3), Options(new FakeHost())).ShouldStartWith("!");
        }

        sealed class NumberNameHost : FakeHost
        {
            public bool Accepts;
            protected internal override bool IsEngineType(Type type) => type == typeof(NodeName) || base.IsEngineType(type);
            protected internal override bool AcceptsNumberAsText(Type type) => Accepts;
        }

        [Theory]
        [InlineData("5", "name:5")]
        [InlineData("true", "name:true")]
        [InlineData("1.50", "name:1.50")]
        public void ANumberIsTheTextOfANameWhereTheHostSaysSo(string json, string expected)
        {
            Read(json, typeof(NodeName), Options(new NumberNameHost { Accepts = true })).ShouldBe(expected);
            Read(json, typeof(NodeName), Options(new NumberNameHost())).ShouldStartWith("!expected NodeName");
        }

        // ------------------------------------------------------------ keys

        [Fact]
        public void AKeyIsTheValuesTextWhereTheHostAllowsIt()
        {
            var host = new TextsHost();
            var allowed = Options(host);
            var keyed = new Dictionary<Vec3, int> { [new Vec3(1, 2, 3)] = 4 };
            Write(keyed, allowed).ShouldBe("{\"(1, 2, 3)\":4}");
            JsonSerializer.Deserialize<Dictionary<Vec3, int>>("{\"(1, 2, 3)\":4}", allowed).ShouldBe(keyed);
            var maybe = new Dictionary<Vec3?, int> { [new Vec3(1, 2, 3)] = 4 };
            Write(maybe, allowed).ShouldBe("{\"(1, 2, 3)\":4}");
            JsonSerializer.Deserialize<Dictionary<Vec3?, int>>("{\"(1, 2, 3)\":4}", allowed).ShouldBe(maybe);
            host.MainCalls.ShouldBe(0);

            var nodes = new NodeKeyHost();
            Write(new Dictionary<FakeNode, int> { [FakeHost.Lamp] = 1 }, Options(nodes)).ShouldContain("FakeNode#1");
            nodes.MainCalls.ShouldBe(1);

            var refused = Options(new FakeHost());
            Should.Throw<NotSupportedException>(() => Write(keyed, refused)).Message.ShouldContain("A Vec3 cannot be the key of a JSON object");
            Should.Throw<NotSupportedException>(() => JsonSerializer.Deserialize<Dictionary<Vec3, int>>("{\"(1, 2, 3)\":4}", refused)).Message.ShouldContain("A Vec3 cannot be the key of a JSON object");
            Should.Throw<NotSupportedException>(() => Write(new Dictionary<FakeNode, int> { [FakeHost.Lamp] = 1 }, allowed)).Message.ShouldContain("A FakeNode cannot be the key of a JSON object");
        }

        // .NET 11 asks a converter over object for no key; that runtime runs what was built for net8.0 too.
        [Fact]
        public void TheConverterOfATypeIsOneOfThatType()
        {
            var options = Options(new TextsHost());
            options.GetConverter(typeof(Vec3)).ShouldBeAssignableTo<JsonConverter<Vec3>>();
            options.GetConverter(typeof(Vec3?)).ShouldBeAssignableTo<JsonConverter<Vec3?>>();
            options.GetConverter(typeof(FakeNode)).ShouldBeAssignableTo<JsonConverter<FakeNode>>();
            Options(new FakeHost()).GetConverter(typeof(Vec3?)).ShouldBeAssignableTo<JsonConverter<Vec3?>>(); // described
            Options(new FakeHost(), new XConverter()).GetConverter(typeof(Vec3?)).ShouldBeAssignableTo<JsonConverter<Vec3?>>();
            new RqlJsonConverter(new FakeHost()).CreateObjectConverter(typeof(Vec3)).CanConvert(typeof(Vec3)).ShouldBeTrue();
        }

        sealed class NodeKeyHost : FakeHost { protected internal override bool IsJsonKey(Type type) => true; }

        // ------------------------------------------------------------ the main thread

        [Fact]
        public void PlainValuesDoNotWaitForTheMainThread()
        {
            var host = new TextsHost();
            var options = Options(host);
            var list = new List<Vec3> { new(1, 2, 3), new(4, 5, 6) };
            Write(list, options).ShouldBe("[{\"x\":1,\"y\":2,\"z\":3},{\"x\":4,\"y\":5,\"z\":6}]");
            JsonSerializer.Deserialize<List<Vec3>>("[[1,2,3],{\"x\":4,\"y\":5,\"z\":6}]", options).ShouldBe(list);
            JsonSerializer.Deserialize<Vec3>("\"(1, 2, 3)\"", options).ShouldBe(list[0]); // the host knows this text as plain
            Read("[1]", typeof(Vec3), options).ShouldStartWith("!");
            host.MainCalls.ShouldBe(0);
            JsonSerializer.Deserialize<Vec3>("\"[1, 2, 3] * 1\"", options).ShouldBe(list[0]); // text may be an expression
            host.MainCalls.ShouldBe(1);
            Write(FakeHost.Lamp, options);
            host.MainCalls.ShouldBe(2);
            Write(new Hit(), options); // an engine struct that is no plain value
            host.MainCalls.ShouldBe(3);
            Read("\"(1, 2, 3)\"", typeof(Vec3), Options(host = new TextsHost()));
            host.MainCalls.ShouldBe(0);
            Read("{\"$ref\": \"FakeNode#1\"}", typeof(Vec3), Options(host)).ShouldStartWith("!"); // a reference, to a live object
            host.MainCalls.ShouldBe(1);
        }

        sealed class MainThreadEngineHost : FakeHost
        {
            public bool OnMain;
            public string? Read;
            protected internal override void RunOnMainThread(Action action) { OnMain = true; try { base.RunOnMainThread(action); } finally { OnMain = false; } }
            protected internal override RqlEngine Engine { get { Read += OnMain ? "main " : "elsewhere "; return base.Engine; } }
            protected internal override RqlEngine EngineForPlainValues { get { Read += "plain "; return Rql ?? throw new InvalidOperationException("not yet"); } }
        }

        [Fact]
        public void TheEngineIsReadOnTheMainThreadExceptForPlainValues()
        {
            var host = new MainThreadEngineHost();
            var options = Options(host);
            Read("[1, 2, 3]", typeof(Vec3), options).ShouldBe("(1, 2, 3)");
            Write(new Vec3(1, 2, 3), options).ShouldBe("\"(1, 2, 3)\"");
            host.Read.ShouldBe("plain plain ");
            host.Read = "";
            Read("\"ref('FakeNode#1')\"", typeof(FakeNode), options).ShouldBe("Lamp#1");
            Write(FakeHost.Lamp, options);
            var binding = new RqlToolBinding(host);
            Calls.TryConvert(binding, typeof(Vec3), "[1,2,3]", out _).ShouldBeTrue();
            binding.Result(Calls.Taking(typeof(Vec3)), new Vec3(1, 2, 3));
            Should.Throw<ArgumentException>(() => Calls.TryConvert(binding, typeof(Vec3), "null", out _));
            host.Read.ShouldBe("main main plain plain plain plain ");
        }

        sealed class OnceOnMainAdapter : RqlTypeAdapter<Vec3>
        {
            public Func<bool> OnMain = () => false;
            public bool Always;
            public OnceOnMainAdapter() : base(priority: 5) { }
            public override AdapterOutcome TryCoerce(object? value, Type target, RqlKernel kernel, out object? result, out string? reason) =>
                OnMain() && !Always ? base.TryCoerce(value, target, kernel, out result, out reason) : throw new System.Reflection.TargetInvocationException(new InvalidOperationException("only on the main thread"));
        }

        [Theory]
        [InlineData(false, "(1, 2, 3)")]
        [InlineData(true, "!only on the main thread. Expected Vec3 — Vec3: [x, y, z]")]
        public void WhatThrowsElsewhereIsConvertedOnTheMainThread(bool always, string expected)
        {
            var host = new MainThreadEngineHost();
            host.Rql!.AddAdapter(new OnceOnMainAdapter { OnMain = () => host.OnMain, Always = always });
            Read("[1, 2, 3]", typeof(Vec3), Options(host)).ShouldBe(expected);
            host.MainCalls.ShouldBe(1);
        }

        // As an argument of a tool, too; what a text means is not read another way because its adapter threw.
        [Theory, InlineData(typeof(Vec3), "[1, 2, 3]"), InlineData(typeof(Vec3), "\"[1, 2, 3]\""), InlineData(typeof(List<Vec3>), "[[1, 2, 3]]")]
        public void AnArgumentIsConvertedOnTheMainThreadToo(Type type, string json)
        {
            var host = new MainThreadEngineHost();
            host.Rql!.AddAdapter(new OnceOnMainAdapter { OnMain = () => host.OnMain });
            Calls.TryConvert(new RqlToolBinding(host), type, json, out var value).ShouldBeTrue();
            (value is List<Vec3> list ? list[0] : value).ShouldBe(new Vec3(1, 2, 3));
            host.MainCalls.ShouldBe(1);
        }

        [Fact]
        public void WithoutAnEngineTheHostsErrorIsTold()
        {
            var options = Options(new FakeHost { Rql = null });
            Should.Throw<InvalidOperationException>(() => JsonSerializer.Deserialize<FakeNode>("5", options)).Message.ShouldBe("no engine");
            Should.Throw<InvalidOperationException>(() => JsonSerializer.Deserialize<Vec3>("[1,2,3]", options)).Message.ShouldBe("no engine");
        }

        // ------------------------------------------------------------ schema

        [Theory]
        [InlineData(typeof(Vec3))]
        [InlineData(typeof(Vec3?))]
        [InlineData(typeof(FakeNode))]
        public void TheSchemaIsTheHostsDescriptionOrReflectorNets(Type type)
        {
            var name = (Nullable.GetUnderlyingType(type) ?? type).Name;
            var schema = NewReflector(new TextsHost { Rql = null }).GetArgumentsSchema(Calls.Taking(type)).ToJsonString();
            schema.ShouldContain($"{{\"$ref\":\"#/$defs/com.IvanMurzak.McpPlugin.Rql.Tests.{name}\"}}");
            schema.ShouldContain($"\"com.IvanMurzak.McpPlugin.Rql.Tests.{name}\":{{\"description\":\"fake {name}\"}}");
            NewReflector(new FakeHost { Rql = null }).GetArgumentsSchema(Calls.Taking(type)).ToJsonString().ShouldBe(new Reflector().GetArgumentsSchema(Calls.Taking(type)).ToJsonString());
        }

        // ------------------------------------------------------------ prompts, resources, tools without a binding

        public static class Uses
        {
            public static string Vector(Vec3 value) => value.ToString();
            public static string? Node(FakeNode? value) => value?.Name;
            public static string Vectors(List<Vec3> value) => string.Join(" ", value);
            public static Holder Hold(Holder value) => value;
            public static ResponseResourceContent[] Content(Vec3 value) => new[] { ResponseResourceContent.CreateText("test://r", value.ToString()) };
            public static ResponseResourceContent[] NodeContent(FakeNode value) => new[] { ResponseResourceContent.CreateText("test://r", value.Name) };
            public static ResponseListResource[] List() => Array.Empty<ResponseListResource>();
        }

        [Theory]
        [InlineData(nameof(Uses.Vector), "(1, 2, 3)", "(1, 2, 3)")]
        [InlineData(nameof(Uses.Vector), "[1, 2, 3]", "(1, 2, 3)")]
        [InlineData(nameof(Uses.Node), "ref(\"FakeNode#1\")", "Lamp")]
        [InlineData(nameof(Uses.Vectors), "[[1, 2, 3], \"(4, 5, 6)\"]", "(1, 2, 3) (4, 5, 6)")]
        public async Task APromptTakesTextOfTheEnginesTypes(string method, string text, string expected)
        {
            var prompt = new RunPrompt(NewReflector(new FakeHost()), "p", null, typeof(Uses).GetMethod(method)!);
            var response = await prompt.Run("1", new Dictionary<string, JsonElement> { ["value"] = JsonSerializer.SerializeToElement(text) });
            (response.Status + ": " + string.Join("|", response.Messages.Select(m => m.Content.Text))).ShouldBe("Success: " + expected);
        }

        [Fact]
        public async Task APromptReportsARefusal()
        {
            var prompt = new RunPrompt(NewReflector(new FakeHost()), "p", null, typeof(Uses).GetMethod(nameof(Uses.Vector))!);
            var response = await prompt.Run("1", new Dictionary<string, JsonElement> { ["value"] = JsonSerializer.SerializeToElement("red") });
            response.Status.ShouldBe(ResponseStatus.Error);
            response.Description.ShouldNotBeNull().ShouldContain("Expected Vec3 — Vec3: [x, y, z]");
        }

        [Theory]
        [InlineData("{\"value\": {\"At\": \"(1, 2, 3)\", \"Maybe\": [4, 5, 6], \"Nodes\": [{\"$ref\": \"FakeNode#1\"}]}}",
            "{\"result\":{\"At\":\"(1, 2, 3)\",\"Maybe\":\"(4, 5, 6)\",\"Nodes\":[{\"$ref\":\"FakeNode#1\",\"name\":\"Lamp\"}]}}")]
        [InlineData("{\"value\": {}}", "{\"result\":{\"At\":\"(0, 0, 0)\"}}")]
        public async Task AToolWithoutABindingTakesAndGivesTheEnginesTypes(string args, string expected)
        {
            var manager = Calls.Manager(NewReflector(new FakeHost()), ("hold", typeof(Uses).GetMethod(nameof(Uses.Hold))!));
            var response = (await manager.RunCallTool(new RequestCallTool("1", "hold", JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(args)!))).Value!;
            response.Status.ShouldBe(ResponseStatus.Success, Calls.Text(response));
            response.StructuredContent!.ToJsonString().ShouldBe(expected);
        }

        [Theory]
        [InlineData(nameof(Uses.Content), "(1, 2, 3)", "(1, 2, 3)")]
        [InlineData(nameof(Uses.Content), "[1, 2, 3]", "(1, 2, 3)")]
        [InlineData(nameof(Uses.NodeContent), "fake.find('Lamp')", "Lamp")]
        public async Task AResourceTakesUriTextOfTheEnginesTypes(string method, string text, string expected)
        {
            var reflector = NewReflector(new FakeHost());
            var resources = new ResourceRunnerCollection(reflector, NullLogger.Instance)
            {
                ["r"] = new RunResource("test://r/{value}", "r", RunResourceContent.CreateFromStaticMethod(reflector, NullLogger.Instance, typeof(Uses).GetMethod(method)!),
                    RunResourceList.CreateFromStaticMethod(reflector, NullLogger.Instance, typeof(Uses).GetMethod(nameof(Uses.List))!)),
            };
            var response = await new McpResourceManager(NullLogger<McpResourceManager>.Instance, reflector, resources).RunResourceContent(new RequestResourceContent("test://r/" + text));
            response.Value!.Single().Text.ShouldBe(expected);
        }

        // ------------------------------------------------------------ what the calling thread may not read

        sealed class MainThreadOnlyHost : FakeHost
        {
            public bool OnMain;
            public MainThreadOnlyHost() { Main = action => { OnMain = true; try { action(); } finally { OnMain = false; } }; }
            protected internal override RqlEngine Engine => OnMain ? base.Engine : throw new InvalidOperationException("main thread only");
        }

        [Fact]
        public void APlainValueIsWrittenOnTheMainThread_WhereTheEngineMayOnlyBeReadThere()
        {
            Write(new Vec3(1, 2, 3), Options(new MainThreadOnlyHost())).ShouldBe("\"(1, 2, 3)\"");
            Write(new Dictionary<Vec3, int> { [new Vec3(1, 2, 3)] = 1 }, Options(new KeyHost())).ShouldBe("{\"(1, 2, 3)\":1}");
        }

        sealed class KeyHost : FakeHost
        {
            bool _onMain;
            public KeyHost() { Main = action => { _onMain = true; try { action(); } finally { _onMain = false; } }; }
            protected internal override RqlEngine Engine => _onMain ? base.Engine : throw new InvalidOperationException("main thread only");
            protected internal override bool IsJsonKey(Type type) => type == typeof(Vec3);
        }

        [ThreadStatic] static bool s_onMain;

        public struct Guarded
        {
            public int Free { get; set; }
            public int Bound { get => s_onMain ? 7 : throw new InvalidOperationException("main thread only"); set { } }
        }

        sealed class GuardedHost : FakeHost
        {
            public GuardedHost() { Main = action => { s_onMain = true; try { action(); } finally { s_onMain = false; } }; }
            protected internal override bool IsEngineType(Type type) => type == typeof(Guarded) || base.IsEngineType(type);
            protected internal override bool IsPlainValue(Type type) => type == typeof(Guarded) || base.IsPlainValue(type);
            protected internal override IReadOnlyList<KeyValuePair<string, MemberAccessor>>? JsonMembers(TypeInfo info) => LiteralMembers(info);
        }

        [Fact]
        public void AMemberThatMayOnlyBeReadOnTheMainThread_IsWritten()
        {
            Write(new Guarded { Free = 1 }, Options(new GuardedHost())).ShouldBe("{\"Free\":1,\"Bound\":7}");
        }
    }
}
