/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2026 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using global::Rql.Execution;
using Shouldly;
using Xunit;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace com.IvanMurzak.McpPlugin.Rql.Tests
{
    /// <summary>What needs no main thread works while it hangs; JSON text arrives as it was written.</summary>
    public class PlainValueTests
    {
        public class Data { public int Count { get; set; } public string? Text; public List<Data>? Parts { get; set; } public Mode Mode { get; set; } public Vec3 At { get; set; } }
        public record Rec(int A, DateTime At);
        public class Computed { public int A => DateTime.Now.Year; }
        public class Contract { public int EqualityContract => DateTime.Now.Year; }
        [System.Text.Json.Serialization.JsonConverter(typeof(FooConverter))] public interface IFoo { }
        public class Impl : IFoo { public int A { get; set; } }
        [System.Text.Json.Serialization.JsonConverter(typeof(BaseConverter))] public class BaseC { public int A { get; set; } }
        public class DerivedC : BaseC { }
        public class FooConverter : System.Text.Json.Serialization.JsonConverter<IFoo>
        {
            public override IFoo Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => new Impl();
            public override void Write(Utf8JsonWriter writer, IFoo value, JsonSerializerOptions options) => writer.WriteStringValue("foo");
        }
        public class BaseConverter : System.Text.Json.Serialization.JsonConverter<BaseC>
        {
            public override BaseC Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => new BaseC();
            public override void Write(Utf8JsonWriter writer, BaseC value, JsonSerializerOptions options) => writer.WriteStringValue("base");
        }
        public readonly struct Failing { private readonly Func<bool> _can; public Failing(Func<bool> can) { _can = can; } public int A => _can() ? 1 : throw new InvalidOperationException(); }
        public class Identified { public int Id { get; set; } }

        // Its engine was read on the main thread before (the tools were described).
        static RqlToolBinding Hanging(FakeHost? host = null)
        {
            host ??= new FakeHost();
            _ = host.EngineNow;
            host.Main = _ => throw new TimeoutException("the main thread hangs");
            return new RqlToolBinding(host);
        }

        [Theory]
        [InlineData(typeof(int), "5", "5"), InlineData(typeof(int), "\"5\"", "5"), InlineData(typeof(int), "\"2 + 3\"", "5"), InlineData(typeof(int?), "null", ""), InlineData(typeof(double), "1.5", "1.5"), InlineData(typeof(decimal), "0.1234567890123456789", "0.1234567890123456789"), InlineData(typeof(bool), "true", "True"), InlineData(typeof(string), "\"fake.find('Lamp')\"", "fake.find('Lamp')")]
        [InlineData(typeof(Mode), "\"Slow\"", "Slow"), InlineData(typeof(Mode), "1", "Slow"), InlineData(typeof(Mode), "\"mode.slow\"", null), InlineData(typeof(DateTime), "\"2020-01-02\"", "2020-01-02"), InlineData(typeof(Guid), "\"00000000-0000-0000-0000-000000000001\"", "00000000-0000-0000-0000-000000000001"), InlineData(typeof(char), "\"/\"", "/")]
        [InlineData(typeof(int[]), "[1, 2]", "1,2"), InlineData(typeof(List<string>), "[\"a\", \"b\"]", "a,b"), InlineData(typeof(Mode[]), "\"[Fast, Slow]\"", "Fast,Slow"), InlineData(typeof(Vec3), "[1, 2, 3]", "(1, 2, 3)"), InlineData(typeof(Vec3), "\"(1, 2, 3)\"", "(1, 2, 3)"), InlineData(typeof(List<Vec3>), "[[1, 2, 3]]", "(1, 2, 3)")]
        // Refused there too, with the reason.
        [InlineData(typeof(int), "\"x\"", "!'value': expected a number"), InlineData(typeof(int), "null", "!'value': null is not allowed"), InlineData(typeof(Mode), "\"Faster\"", "!'value': expected one of Fast, Slow"), InlineData(typeof(int[]), "[1, \"x\"]", "!'value': [1]: expected a number")]
        // An expression that reads the engine, a type that may.
        [InlineData(typeof(int), "\"fake.find('Lamp').Id\"", null), InlineData(typeof(Mode), "\"ref('FakeNode#1')\"", null), InlineData(typeof(Item), "{\"count\": 1}", null), InlineData(typeof(FakeNode), "\"ref('FakeNode#1')\"", null), InlineData(typeof(Vec3), "\"fake.find('Lamp').Position\"", null)]
        public void Arguments(Type type, string json, string? expected)
        {
            object? value = null;
            var call = () => { Calls.TryConvert(Hanging(), type, json, out value).ShouldBeTrue(); };
            if (expected == null) Should.Throw<TimeoutException>(call);
            else if (expected.StartsWith('!')) Should.Throw<ArgumentException>(call).Message.ShouldStartWith(expected.Substring(1));
            else
            {
                call();
                (value is DateTime d ? d.ToString("yyyy-MM-dd") : value is string or null ? value as string ?? "" : value is System.Collections.IEnumerable l ? string.Join(",", l.Cast<object>()) : Convert.ToString(value, CultureInfo.InvariantCulture)).ShouldBe(expected);
            }
        }

        // Showing asks the host for no names and no text forms; an enum's number neither.
        [Fact]
        public void HooksOfArgumentsAreNotAskedForResults()
        {
            FakeHost Hooked()
            {
                var host = new FakeHost();
                host.Rql!.EnumAliases = _ => throw new InvalidOperationException("off the main thread");
                host.Rql.Mutations.CoerceText = (_, _) => throw new InvalidOperationException("off the main thread");
                return host;
            }
            foreach (var (value, text) in new (object, string)[] { (Mode.Slow, "Slow"), (new DateTime(2020, 1, 2), "2020-01-02T00:00:00.0000000"), (new { at = new DateTime(2020, 1, 2), mode = Mode.Slow }, "{at:\"2020-01-02T00:00:00.0000000\",mode:Slow}") })
            {
                Hanging(Hooked()).TryPresent(value, out var shown).ShouldBeTrue();
                shown.ShouldBe(text);
            }
            Calls.TryConvert(Hanging(Hooked()), typeof(Mode), "1", out var mode).ShouldBeTrue();
            mode.ShouldBe(Mode.Slow);
            Should.Throw<TimeoutException>(() => Calls.TryConvert(Hanging(Hooked()), typeof(Mode), "\"Slow\"", out _));
        }

        // What only the main thread can do is done there: something that fails elsewhere, and is refused there.
        [Fact]
        public void WhatFailsElsewhereIsDoneOnTheMainThread()
        {
            var onMain = false;
            var host = new FakeHost { Main = a => { onMain = true; try { a(); } finally { onMain = false; } } };
            host.Rql!.EnumAliases = _ => onMain ? new Dictionary<string, string> { ["Quick"] = "Fast" } : throw new InvalidOperationException("only on the main thread");
            _ = host.EngineNow;
            Calls.TryConvert(new RqlToolBinding(host), typeof(Mode), "\"Quick\"", out var value).ShouldBeTrue();
            value.ShouldBe(Mode.Fast);
            // A value that fails to be shown is shown once more there.
            new RqlToolBinding(host).TryPresent(new Failing(() => onMain), out var shown).ShouldBeTrue();
            shown.ShouldBe("{A:1}");
        }

        sealed class AnyInt : RqlTypeAdapter { public AnyInt() : base(typeof(int)) { } public override AdapterOutcome TryCoerce(object? value, Type target, RqlKernel kernel, out object? result, out string? reason) { result = 1; reason = null; return AdapterOutcome.Ok; } }
        sealed class AnyInts : RqlTypeAdapter { public AnyInts() : base(typeof(List<int>)) { } public override AdapterOutcome TryCoerce(object? value, Type target, RqlKernel kernel, out object? result, out string? reason) { result = null; reason = null; return AdapterOutcome.NotHandled; } }
        sealed class Buffers : RqlTypeAdapter { public Buffers() : base(typeof(StringBuilder)) { } public override AdapterOutcome TryCoerce(object? value, Type target, RqlKernel kernel, out object? result, out string? reason) { result = null; reason = "bad text"; return AdapterOutcome.Failed; } }
        sealed class AcceptsRefs : FakeHost { protected internal override bool AcceptsRefObject(Type type) => true; }

        // Code of the host is run where it always was.
        [Fact]
        public void TheHostsCodeRunsOnTheMainThread()
        {
            void Needs(Action<FakeHost> with, Type type, string json, FakeHost? host = null)
            {
                host ??= new FakeHost();
                with(host);
                Should.Throw<TimeoutException>(() => Calls.TryConvert(Hanging(host), type, json, out _));
            }
            Needs(h => h.Rql!.AddAdapter(new AnyInt()), typeof(int), "5");
            Needs(h => h.Rql!.AddAdapter(new AnyInt()), typeof(int[]), "[5]");
            Needs(h => h.Rql!.AddAdapter(new AnyInts()), typeof(List<int>), "[5]");
            Needs(h => h.Rql!.AddAdapter(new Buffers()), typeof(StringBuilder), "\"x\"");
            Needs(h => h.Rql!.Mutations.CoerceText = (_, _) => null, typeof(DateTime), "\"2020-01-02\"");
            foreach (var type in new[] { typeof(int), typeof(Mode), typeof(Vec3), typeof(List<int>) }) Needs(_ => { }, type, "{\"$ref\": \"FakeNode#1\"}", new AcceptsRefs());
            var alive = new FakeHost();
            alive.Rql!.IsAlive = _ => true;
            Should.Throw<TimeoutException>(() => Hanging(alive).TryPresent(new Data(), out _));
            // A host whose engine was never read: not off the main thread.
            var unread = new FakeHost { Main = _ => throw new TimeoutException() };
            Should.Throw<TimeoutException>(() => Calls.TryConvert(new RqlToolBinding(unread), typeof(int), "5", out _));
            Should.Throw<TimeoutException>(() => new RqlToolBinding(unread).TryPresent(5, out _));
            // A refusal of an adapter is one.
            var buffers = new FakeHost();
            buffers.Rql!.AddAdapter(new Buffers());
            Should.Throw<ArgumentException>(() => Calls.TryConvert(new RqlToolBinding(buffers), typeof(StringBuilder), "\"x\"", out _)).Message.ShouldStartWith("'value': bad text");
        }

        // Of every type, as Unity's: only members, or only a text.
        sealed class AnyMembers : RqlTypeAdapter
        {
            public AnyMembers(Type target) : base(target) { }
            public int Reads;
            public override string Description => "described";
            public override void ConfigureMembers(MemberTable members)
            {
                if (members.Contains("Label")) members.Wrap("Label", get: _ => "label " + ++Reads).Display("Label");
                if (members.Contains("Read")) members.Wrap("Read", get: _ => ++Reads);
                if (members.Contains("Named")) members.Add("Title", typeof(string), _ => "title " + ++Reads).Display("Title");
            }
        }
        public class Wrapped { public int Read { get; set; } }
        public class Shown { public int A { get; set; } [System.Text.Json.Serialization.JsonIgnore] public string Label { get; set; } = "l"; }
        public class Titled { public int Named { get; set; } }
        sealed class Anything : RqlTypeAdapter { public Anything() : base(typeof(object)) { } public override bool? IsAlive(object value) => null; }
        [System.Text.Json.Serialization.JsonConverter(typeof(RawConverter))] public class Raw { public string Json = ""; }
        public class RawConverter : System.Text.Json.Serialization.JsonConverter<Raw>
        {
            public override Raw Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) { using var d = JsonDocument.ParseValue(ref reader); return new Raw { Json = d.RootElement.GetRawText() }; }
            public override void Write(Utf8JsonWriter writer, Raw value, JsonSerializerOptions options) => writer.WriteRawValue(value.Json);
        }

        static FakeHost WithMemberAdapters()
        {
            var host = new FakeHost();
            host.Rql!.AddAdapter(new AnyMembers(typeof(object))).AddAdapter(new AnyMembers(typeof(ValueType)));
            return host;
        }

        [Theory]
        [InlineData(typeof(int), "5"), InlineData(typeof(int), "\"10-5\""), InlineData(typeof(string), "\"10-5\""), InlineData(typeof(Mode), "\"Slow\""), InlineData(typeof(List<int>), "[1]"), InlineData(typeof(DateTime), "\"2020-01-02\""), InlineData(typeof(Guid[]), "[\"00000000-0000-0000-0000-000000000001\"]"), InlineData(typeof(StringBuilder), "\"x\""), InlineData(typeof(int), "\"a b\""), InlineData(typeof(long), "\"10-5\""), InlineData(typeof(double), "\"10-5\""), InlineData(typeof(Mode), "\"1-1\"")]
        public void AdaptersOfMembersChangeNoArgument(Type type, string json)
        {
            string Given(FakeHost host)
            {
                try { Calls.TryConvert(Hanging(host), type, json, out var value).ShouldBeTrue(); return JsonSerializer.Serialize(value is StringBuilder s ? s.ToString() : value); }
                catch (ArgumentException e) { return e.Message; }
            }
            Given(WithMemberAdapters()).ShouldBe(Given(new FakeHost()));
        }

        // A text given for a number is RQL, with and without adapters.
        [Fact]
        public void TheTextOfANumberIsAnExpression()
        {
            foreach (var host in new[] { new FakeHost(), WithMemberAdapters() })
            {
                Calls.TryConvert(Hanging(host), typeof(int), "\"10-5\"", out var value).ShouldBeTrue();
                value.ShouldBe(5);
            }
        }

        [Fact]
        public void AConverterGetsTheJsonAsItIs()
        {
            foreach (var host in new[] { new FakeHost(), WithMemberAdapters() })
                foreach (var json in new[] { "0.12345678901234567890123", "\"10-5\"", "{\"a\":1.10}" })
                {
                    Calls.TryConvert(new RqlToolBinding(host), typeof(Raw), json, out var value).ShouldBeTrue();
                    ((Raw)value!).Json.ShouldBe(json);
                }
        }

        [Theory, MemberData(nameof(Results))]
        public void AdaptersOfMembersChangeNoResult(object value, string? text)
        {
            if (text == null) return;
            Hanging(WithMemberAdapters()).TryPresent(value, out var shown).ShouldBeTrue();
            shown.ShouldBe(text);
        }

        // What an adapter reads is read on the main thread; so is what it names the value by.
        [Fact]
        public void MembersThatAnAdapterReadsNeedTheMainThread()
        {
            foreach (var value in new object[] { new Wrapped(), new[] { new { a = new Titled() } }, new Titled(), new Shown(), new { a = new Shown() } })
            {
                var members = new AnyMembers(typeof(object));
                var host = new FakeHost();
                host.Rql!.AddAdapter(members);
                Should.Throw<TimeoutException>(() => Hanging(host).TryPresent(value, out _));
                members.Reads.ShouldBe(0);
            }
            // Looking at what a value holds asks nobody whether it is alive.
            var alive = new FakeHost();
            var asked = new Dead();
            alive.Rql!.AddAdapter(asked);
            Should.Throw<TimeoutException>(() => Hanging(alive).TryPresent(new { node = (object)new Impl() }, out _));
            asked.Calls.ShouldBe(0);
            // An adapter of values is one, whatever it is of.
            var anything = new FakeHost();
            anything.Rql!.AddAdapter(new Anything());
            Should.Throw<TimeoutException>(() => Calls.TryConvert(Hanging(anything), typeof(int), "5", out _));
        }
        sealed class Dead : RqlTypeAdapter { public Dead() : base(typeof(Impl)) { } public int Calls; public override bool? IsAlive(object value) { Calls++; return true; } }

        public static IEnumerable<object?[]> Results() => new (object value, string? text)[]
        {
            (5, "5"), (1.5f, "1.5"), (true, "true"), (Mode.Slow, "Slow"), (new DateTime(2020, 1, 2), "2020-01-02T00:00:00.0000000"), (new[] { 1, 2 }, "2 results\n1\n2"), (new List<string> { "a" }, "1 result\na"), (new Dictionary<string, int> { ["a"] = 1 }, "{a:1}"), (new Vec3(1, 2, 3), "(1, 2, 3)"),
            (new { a = 1, b = new[] { "x" } }, "{a:1,b:[x]}"), (new Rec(1, new DateTime(2020, 1, 2)), "{A:1,At:\"2020-01-02T00:00:00.0000000\"}"), ((1, "x"), "{Item1:1,Item2:x}"), (new KeyValuePair<string, int>("k", 1), "{Key:k,Value:1}"), (new Data { Count = 1, Parts = new() { new Data() } }, "{Text:null,Count:1,Parts:[{Text:null,Count:0,Parts:null,Mode:Fast,At:\"(0, 0, 0)\"}],Mode:Fast,At:\"(0, 0, 0)\"}"),
            // Code that may read the engine, its objects, a lazy sequence, an identity that is looked up.
            (Enumerable.Range(0, 5000).ToList(), "5000 results\n" + string.Join("\n", Enumerable.Range(0, 5000))), (new int?[] { 1, null }, "2 results\n1\nnull"), (new Memory<char>("ab".ToCharArray()), "ab"),
            (new Computed(), null), (new Contract(), null), (new Impl(), null), (new DerivedC(), null), (new List<IFoo> { new Impl() }, null), (new List<object> { new Computed() }, null), (new Identified(), null), (FakeHost.Lamp, null), (new object[] { 1, FakeHost.Lamp }, null), (Enumerable.Range(0, 2).Where(_ => true), null), (new { node = FakeHost.Lamp }, null), (new Service(), null), (new Options(), "{Size:0}"), (Enumerable.Range(0, 3000).Select(i => new Data()).ToList(), null),
        }.Select(r => new object?[] { r.value, r.text });

        [Theory, MemberData(nameof(Results))]
        public void ResultsOfPlainData(object value, string? text)
        {
            var binding = Hanging();
            if (text == null) Should.Throw<TimeoutException>(() => binding.TryPresent(value, out _));
            else
            {
                binding.TryPresent(value, out var shown).ShouldBeTrue();
                shown.ShouldBe(text);
            }
            // The same on the main thread.
            new RqlToolBinding(new FakeHost()).TryPresent(value, out var there).ShouldBeTrue();
            if (text != null) there.ShouldBe(text);
        }

        static string Json(string text, bool escaped) // every character as it is, or escaped in the ways JSON has
        {
            var sb = new StringBuilder("\"");
            foreach (var c in text)
                sb.Append(c switch
                {
                    '"' => "\\\"", '\\' => "\\\\", '\b' => "\\b", '\f' => "\\f", '\n' => "\\n", '\r' => "\\r", '\t' => "\\t",
                    '/' when escaped => "\\/",
                    _ when c < ' ' || escaped || char.IsSurrogate(c) => "\\u" + ((int)c).ToString("X4"),
                    _ => c.ToString(),
                });
            return sb.Append('"').ToString();
        }

        [Fact]
        public void AnyTextArrivesAsItIs()
        {
            var binding = new RqlToolBinding(new FakeHost());
            var texts = Enumerable.Range(0, 0x250).Concat(new[] { 0x2028, 0x2029, 0xFEFF, 0xFFFF, 0xD83D }).Select(c => "a" + (char)c + "b")
                .Concat(new[] { "\\b\\f\\/\\u0041", "C:\\bin\\foo/x", "\ud83d\ude00", "\ude00\ud83d", "\\", "\"", "\b", "/", "\f\f", "{a: 1}", "ref(\"x\")", "" }).ToList();
            foreach (var escaped in new[] { false, true })
                foreach (var text in texts)
                {
                    var json = Json(text, escaped);
                    object? Given(Type type, string j) { Calls.TryConvert(binding, type, j, out var v).ShouldBeTrue(); return v; }
                    Given(typeof(string), json).ShouldBe(text);
                    ((Item)Given(typeof(Item), $"{{\"name\": {json}}}")!).name.ShouldBe(text);
                    ((List<string>)Given(typeof(List<string>), $"[{json}]")!).ShouldBe(new[] { text });
                    ((StringBuilder)Given(typeof(StringBuilder), json)!).ToString().ShouldBe(text);
                    if (text.Length > 0) ((Dictionary<string, int>)Given(typeof(Dictionary<string, int>), $"{{{json}: 1}}")!).Keys.ShouldBe(new[] { text });
                    if (text.Length == 1) Given(typeof(char), json).ShouldBe(text[0]);
                    // A text an adapter takes, and what is no expression.
                    if (text.StartsWith('a') && !char.IsSurrogate(text[1])) ((NodeName)Given(typeof(NodeName), json)!).Text.ShouldBe(text);
                }
        }

        // What a tool returned is what another one takes.
        [Fact]
        public void AResultIsAnArgument()
        {
            var binding = new RqlToolBinding(new FakeHost());
            foreach (var value in new object[] { new Data { Count = 1, Text = "a/b\b\"", Mode = Mode.Slow, At = new Vec3(1, 2, 3), Parts = new() { new Data { Text = "x" } } }, new Identified { Id = 7 }, new Dictionary<Vec3, int> { [new Vec3(1, 2, 3)] = 5 }, new List<Mode> { (Mode)9 }, 0.1234567890123456789m })
            {
                var engine = FakeHost.NewEngine();
                var shown = engine.Present(value);
                var json = shown.HasValue ? shown.Value! : value is List<Mode> ? new System.Text.Json.Nodes.JsonArray(shown.Items!.ToArray()) : shown.Items![0]!;
                Calls.TryConvert(binding, value.GetType(), json.ToJsonString(), out var again).ShouldBeTrue();
                JsonSerializer.Serialize(engine.Present(again).Items).ShouldBe(JsonSerializer.Serialize(engine.Present(value).Items));
            }
        }
    }
}
