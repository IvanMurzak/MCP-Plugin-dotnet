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
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using global::Rql;
using global::Rql.Execution;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Rql.Tests
{
    public class DescribeTests
    {
        const string Preamble = "Argument types — give these arguments as RQL values (as in rql-mutate): {key: value, …}, [a, b], \"text\", 1.5, true, " +
            "ref(\"FakeNode#1\") from a query result, fake.find(\"Name\"); leave out keys you do not need:";

        [Description("a group")]
        public class Group
        {
            [Description(" shown ")] public string? title;
            [RqlDescription("from RQL")] public Mode mode;
            public List<Item>? items;
            public Dictionary<string, Vec3>? spots;
            public Group? parent;
            public FakeNode? node;
            public int? limit;
            public object? any;
            public readonly int fixedCount = 1;
            public int Computed => 1;
        }

        public class Immutable { public Immutable([Description("its id")] string id, int size = 3) { Id = id; Size = size; } public string Id { get; } public int Size { get; } public float Weight { get; set; } }
        public class TwoShapes { public TwoShapes(int a) { A = a; } public TwoShapes(string text, int b) { Text = text; B = b; } public int A { get; } public string? Text { get; } public int B { get; } }
        public class SameShapes { public SameShapes(int id) { Id = id; } public SameShapes(long id) { Id = id; } public long Id { get; } }
        public record Place(string Name, Vec3 At);
        public record struct Cell(int X, int Y);
        public class Empty { }
        public class Wrapper<T> { public T? value; }
        public class Outer { public class Settings { public float speed; } }
        public class Settings { public string? color; }
        public class D1 { public D2? n; } public class D2 { public D3? n; } public class D3 { public D4? n; } public class D4 { public D5? n; } public class D5 { public D6? n; }
        public class D6 { public D7? n; } public class D7 { public D8? n; } public class D8 { public D9? n; } public class D9 { public D10? n; } public class D10 { public int leaf; }

        static ToolSignature Describe(RqlHost host, MethodInfo method, string? description = null) => new RqlToolBinding(host).Describe("tool", method, description)!;

        static JsonObject Property(ToolSignature signature, string name = "value") => signature.InputSchema["properties"]![name]!.AsObject();

        // The parameter's schema description, then the lines below the preamble.
        public static IEnumerable<object[]> Types => new (Type type, string expected)[]
        {
            (typeof(Vec3), "RQL: Vec3|Vec3 — Vec3: [x, y, z]"),
            (typeof(Vec3?), "RQL: Vec3|Vec3 — Vec3: [x, y, z]"),
            (typeof(Vec3[]), "RQL: [Vec3]|Vec3 — Vec3: [x, y, z]"),
            (typeof(List<Vec3?>), "RQL: [Vec3]|Vec3 — Vec3: [x, y, z]"),
            (typeof(List<List<int>>), "type: array"),
            (typeof(Dictionary<string, Vec3>), "RQL: {string: Vec3}|Vec3 — Vec3: [x, y, z]"),
            (typeof(Dictionary<Mode, int[]>), "RQL: {Fast|Slow: [int]}"),
            (typeof(object), "RQL: any"),
            (typeof(JsonElement), "RQL: any"),
            (typeof(JsonNode), "RQL: any"),
            (typeof(object[]), "RQL: [any]"),
            (typeof(FakeNode), "RQL: FakeNode|FakeNode — ref(\"FakeNode#12\") from a query"),
            (typeof(FakeAsset), "RQL: FakeAsset|FakeAsset — an asset: \"res://…\""),
            (typeof(NodeName), "RQL: NodeName|NodeName — a node: its name or path"),
            (typeof(Item), "RQL: Item|Item {name string, count int}"),
            (typeof(Box3), "RQL: Box3|Box3 {Min Vec3, Size Vec3, Center Vec3, Weight float}|Vec3 — Vec3: [x, y, z]"),
            (typeof(Group), "RQL: Group|Group {title string (shown), mode Fast|Slow (from RQL), items [Item], spots {string: Vec3}, parent Group, node FakeNode, limit int, any any} — a group"
                + "|Item {name string, count int}|Vec3 — Vec3: [x, y, z]|FakeNode — ref(\"FakeNode#12\") from a query"),
            (typeof(Immutable), "RQL: Immutable|Immutable {Id string (its id), Size int, Weight float}"),
            (typeof(TwoShapes), "RQL: TwoShapes|TwoShapes {A int} or {Text string, B int}"),
            (typeof(Place), "RQL: Place|Place {Name string, At Vec3}|Vec3 — Vec3: [x, y, z]"),
            (typeof(Cell), "RQL: Cell|Cell {X int, Y int}"),
            (typeof(SameShapes), "RQL: SameShapes|SameShapes {Id int}"), // each shape once
            (typeof(Service), "RQL: Service|Service {Level int}"), // built by no literal: its writable members
            (typeof(Options), "RQL: Options|Options {Size int}"),
            (typeof(Empty), "RQL: Empty|Empty {}"),
            (typeof(Wrapper<Wrapper<Item>>), "RQL: Wrapper<Wrapper<Item>>|Wrapper<Wrapper<Item>> {value Wrapper<Item>}|Wrapper<Item> {value Item}|Item {name string, count int}"),
            // Nested deeper than types are named: a type met only while the block is written has its short name.
            (typeof(D1), "RQL: D1|" + string.Join("|", Enumerable.Range(1, 8).Select(i => $"D{i} {{n D{i + 1}}}")) + "|D9 {n D10}"),
        }.SelectMany(c => new[] { new object[] { c.type, AccessorMode.Compiled, c.expected }, new object[] { c.type, AccessorMode.Reflection, c.expected } });

        [Theory]
        [MemberData(nameof(Types))]
        public void EveryTypeIsDescribedOnce(Type type, AccessorMode mode, string expected)
        {
            var signature = Describe(new FakeHost(mode), Calls.Taking(type), "Does it. ");
            var property = Property(signature);
            var text = property["description"]?.GetValue<string>() ?? "type: " + property["type"];
            var block = "";
            if (signature.Description != "Does it. ")
            {
                signature.Description!.ShouldStartWith("Does it.\n\n" + Preamble + "\n");
                property["type"]!.GetValue<string>().ShouldBe("string");
                block = "|" + string.Join("|", signature.Description!.Split('\n').Skip(3));
            }
            (text + block).ShouldBe(expected);
            signature.OutputSchema.ShouldBeNull();
        }

        public static IEnumerable<object[]> Simple => new (Type type, string expected)[]
        {
            (typeof(string), "{\"type\":\"string\"}"), (typeof(char), "{\"type\":\"string\"}"), (typeof(bool?), "{\"type\":\"boolean\"}"),
            (typeof(byte), "{\"type\":\"integer\"}"), (typeof(ulong), "{\"type\":\"integer\"}"), (typeof(int?), "{\"type\":\"integer\"}"),
            (typeof(float), "{\"type\":\"number\"}"), (typeof(decimal?), "{\"type\":\"number\"}"),
            (typeof(Mode?), "{\"type\":\"string\",\"enum\":[\"Fast\",\"Slow\"]}"),
            (typeof(int[]), "{\"type\":\"array\",\"items\":{\"type\":\"integer\"}}"),
            (typeof(List<Mode>), "{\"type\":\"array\",\"items\":{\"type\":\"string\",\"enum\":[\"Fast\",\"Slow\"]}}"),
            (typeof(string[][]), "{\"type\":\"array\",\"items\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}}}"),
        }.Select(c => new object[] { c.type, c.expected });

        [Theory]
        [MemberData(nameof(Simple))]
        public void SimpleTypesArePlainJsonSchema(Type type, string expected)
        {
            var signature = Describe(new FakeHost(), Calls.Taking(type), "Does it.");
            Property(signature).ToJsonString().ShouldBe(expected);
            signature.Description.ShouldBe("Does it.");
        }

        static string Arguments([Description(" where ")] Vec3 at, [Description("JSON shape"), RqlArgument(" its name ")] Item item, [RqlArgument("how many")] int count, [RequestID] string id,
            CancellationToken cancel, string? note, int? limit, FakeNode? node, [Optional] Mode mode, string name, float scale = 1) => "";

        [Fact]
        public void ParametersHaveTheirDescriptionsAndOnlyTheNeededAreRequired()
        {
            var signature = Describe(new FakeHost(), typeof(DescribeTests).GetMethod(nameof(Arguments), BindingFlags.Static | BindingFlags.NonPublic)!);
            signature.InputSchema.ToJsonString().ShouldBe(JsonNode.Parse("""
                {"type":"object","properties":{"at":{"type":"string","description":"where RQL: Vec3"},"item":{"type":"string","description":"its name RQL: Item"},
                "count":{"type":"integer","description":"how many"},"note":{"type":"string"},"limit":{"type":"integer"},"node":{"type":"string","description":"RQL: FakeNode"},
                "mode":{"type":"string","enum":["Fast","Slow"]},"name":{"type":"string"},"scale":{"type":"number"}},"required":["at","item","count","name"]}
                """)!.ToJsonString());
            signature.Description.ShouldBe(Preamble + "\nVec3 — Vec3: [x, y, z]\nItem {name string, count int}\nFakeNode — ref(\"FakeNode#12\") from a query");
        }

        static void Clash(Outer.Settings a, Settings b, Wrapper<Settings> c) { }
        static void None() { }

        [Fact]
        public void TypesOfOneNameAreToldApart()
        {
            var signature = Describe(new FakeHost(), typeof(DescribeTests).GetMethod(nameof(Clash), BindingFlags.Static | BindingFlags.NonPublic)!);
            string.Join("|", new[] { "a", "b", "c" }.Select(p => Property(signature, p)["description"]!.GetValue<string>())).ShouldBe("RQL: Outer.Settings|RQL: DescribeTests.Settings|RQL: Wrapper<Settings>");
            signature.Description!.Split('\n').Skip(1).ShouldBe(new[] { "Outer.Settings {speed float}", "DescribeTests.Settings {color string}", "Wrapper<Settings> {value DescribeTests.Settings}" });
        }

        [Theory]
        [InlineData(null)]
        [InlineData("Does it.")]
        public void AToolWithoutParametersKeepsItsDescription(string? description)
        {
            var signature = Describe(new FakeHost(), typeof(DescribeTests).GetMethod(nameof(None), BindingFlags.Static | BindingFlags.NonPublic)!, description);
            signature.Description.ShouldBe(description);
            signature.InputSchema.ToJsonString().ShouldBe("{\"type\":\"object\",\"properties\":{}}");
        }

        sealed class NoFindHost : FakeHost
        {
            protected internal override string? FindFunction => null;
            protected internal override string RefExample => "Thing#7";
        }

        sealed class OwnPreambleHost : FakeHost { protected internal override string Preamble => "Types:"; }

        [Fact]
        public void TheHostGivesThePreambleAndHowToGiveItsObjects()
        {
            string First(RqlHost host) => Describe(host, Calls.Taking(typeof(Vec3))).Description!.Split('\n')[0];
            First(new NoFindHost()).ShouldBe(Preamble.Replace("FakeNode#1", "Thing#7").Replace(", fake.find(\"Name\")", ""));
            First(new OwnPreambleHost()).ShouldBe("Types:");
            // With an adapter's description too, both are shown.
            Describe(new TextsHost(), Calls.Taking(typeof(FakeAsset))).Description!.Split('\n')[1].ShouldBe("FakeAsset — an asset: \"res://…\"; fake.find(\"FakeAsset\")");
            Describe(new TextsHost(), Calls.Taking(typeof(FakeNode))).Description!.Split('\n')[1].ShouldBe("FakeNode — fake.find(\"FakeNode\")");
        }

        sealed class ModalHost : FakeHost
        {
            public int Modal;
            protected internal override void RunThroughModalWindows(Action action) { Modal++; action(); }
        }

        [Fact]
        public void ASignatureIsBuiltOnceThroughModalWindowsAndKeptUntilReset()
        {
            var host = new ModalHost();
            var binding = new RqlToolBinding(host);
            var method = Calls.Taking(typeof(Vec3));
            var first = binding.Describe("tool", method, null);
            binding.Describe("tool", method, null).ShouldBeSameAs(first);
            (host.Modal, host.MainCalls).ShouldBe((1, 0));
            binding.Reset();
            host.Rql!.AddAdapter(new OtherVec3Adapter());
            binding.Describe("tool", method, null)!.Description.ShouldEndWith("Vec3 — another Vec3");
            host.Modal.ShouldBe(2);
        }

        [Fact]
        public async System.Threading.Tasks.Task ToolsShowTheNewSignatureAfterResetAndInstall()
        {
            var host = new FakeHost();
            var binding = new RqlToolBinding(host);
            var manager = Calls.Manager(null, ("vector", Calls.Taking(typeof(Vec3))));
            async System.Threading.Tasks.Task<string> Listed() => (await manager.RunListTool(new Common.Model.RequestListTool())).Value!.Single().Description!;
            binding.Install(manager, ToolTextEscaping.Minimal);
            (await Listed()).ShouldEndWith("Vec3 — Vec3: [x, y, z]");
            host.Rql!.AddAdapter(new OtherVec3Adapter());
            binding.Reset();
            binding.Install(manager, ToolTextEscaping.Minimal);
            (await Listed()).ShouldEndWith("Vec3 — another Vec3");
            manager.ToolBinding.ShouldBeSameAs(binding);
        }

        public class N1 { public N1? a; public N2? b; public N3? c; public N4? d; public N5? e; public N6? f; public N7? g; public N8? h; }
        public class N2 : N1 { } public class N3 : N1 { } public class N4 : N1 { } public class N5 : N1 { } public class N6 : N1 { } public class N7 : N1 { } public class N8 : N1 { }

        public class R { public L1? first; public X? x; } public class L1 { public L2? n; } public class L2 { public L3? n; } public class L3 { public L4? n; } public class L4 { public L5? n; }
        public class L5 { public L6? n; } public class L6 { public L7? n; } public class L7 { public X? n; } public class X { public Y? y; } public class Y { public int v; }

        // X is met at the depth limit first, where its keys are not named.
        [Fact]
        public void ATypeMetAgainLessDeepNamesItsKeys() => Describe(new FakeHost(), Calls.Taking(typeof(R))).Description.ShouldEndWith("\nX {y Y}\nY {v int}");

        // Every type names every other one: 8^8 paths.
        [Fact]
        public void TypesThatAllReferToEachOtherAreDescribedInNoTime()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Describe(new FakeHost(), Calls.Taking(typeof(N1))).Description!.Split('\n').Length.ShouldBe(9);
            clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));
        }

        sealed class OtherVec3Adapter : RqlTypeAdapter<Vec3>
        {
            public OtherVec3Adapter() : base(priority: 5) { }
            public override string Description => "another Vec3";
        }

        [Fact]
        public void AFailedDescribeIsNotKept()
        {
            var host = new FakeHost();
            var binding = new RqlToolBinding(host);
            var engine = host.Rql;
            host.Rql = null;
            Should.Throw<InvalidOperationException>(() => binding.Describe("tool", Calls.Taking(typeof(Vec3)), null)).Message.ShouldBe("no engine");
            host.Rql = engine;
            binding.Describe("tool", Calls.Taking(typeof(Vec3)), null)!.Description.ShouldEndWith("Vec3 — Vec3: [x, y, z]");
        }
    }

    public class TypeNamesTests
    {
        [Theory]
        [InlineData("Game.Serialized+Member|Game.NodeRef|Game.Tool_Screen-View", "Member|NodeRef|View")]
        [InlineData("Game.Alpha.Settings|Game.Beta.Settings|Game.Item", "Alpha.Settings|Beta.Settings|Item")]
        [InlineData("A.Core.Settings|B.Core.Settings", "A.Core.Settings|B.Core.Settings")]
        [InlineData("Ns.Outer+Settings|Ns.Settings", "Outer.Settings|Ns.Settings")]
        [InlineData("Game.Wrapper(Game.Item)", "Wrapper<Item>")]
        [InlineData("System.Collections.Generic.Dictionary(System.String,Game.Item)", "Dictionary<String, Item>")]
        [InlineData("Game.Box(Game.Wrapper(Game.Item))", "Box<Wrapper<Item>>")]
        public void NamesAreShortAndUniqueInAnyOrder(string fullNames, string expected)
        {
            var names = fullNames.Split('|');
            var assigned = TypeNames.Assign(names);
            string.Join("|", names.Select(n => assigned[n])).ShouldBe(expected);
            TypeNames.Assign(names.Reverse()).OrderBy(kv => kv.Key).ShouldBe(assigned.OrderBy(kv => kv.Key));
        }

        [Fact]
        public void NamesThatReadTheSameAtEveryDepthStayFull() => TypeNames.Assign(new[] { "A+B", "A.B" }).Values.ShouldBe(new[] { "A+B", "A.B" });

        [Fact]
        public void ClrTypesUseTheReflectorNetForm()
        {
            TypeNames.FullName(typeof(List<List<string>>)).ShouldBe("System.Collections.Generic.List(System.Collections.Generic.List(System.String))");
            TypeNames.Display(TypeNames.FullName(typeof(List<List<string>>)), 1).ShouldBe("List<List<String>>");
            TypeNames.FullName(typeof(Item[])).ShouldBe("com.IvanMurzak.McpPlugin.Rql.Tests.Item[]");
        }
    }
}
