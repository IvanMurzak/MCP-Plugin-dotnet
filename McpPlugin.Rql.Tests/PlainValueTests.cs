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
        public class Identified { public int Id { get; set; } }

        static RqlToolBinding Hanging(Action<Action>? main = null) => new RqlToolBinding(new FakeHost { Main = main ?? (_ => throw new TimeoutException("the main thread hangs")) });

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

        // What only the main thread can do is done there: something that fails elsewhere, and is refused there.
        [Fact]
        public void WhatFailsElsewhereIsDoneOnTheMainThread()
        {
            var onMain = false;
            var host = new FakeHost { Main = a => { onMain = true; try { a(); } finally { onMain = false; } } };
            host.Rql!.EnumAliases = _ => onMain ? new Dictionary<string, string> { ["Quick"] = "Fast" } : throw new InvalidOperationException("only on the main thread");
            Calls.TryConvert(new RqlToolBinding(host), typeof(Mode), "\"Quick\"", out var value).ShouldBeTrue();
            value.ShouldBe(Mode.Fast);
        }

        public static IEnumerable<object?[]> Results() => new (object value, string? text)[]
        {
            (5, "5"), (1.5f, "1.5"), (true, "true"), (Mode.Slow, "Slow"), (new DateTime(2020, 1, 2), "2020-01-02T00:00:00.0000000"), (new[] { 1, 2 }, "2 results\n1\n2"), (new List<string> { "a" }, "1 result\na"), (new Dictionary<string, int> { ["a"] = 1 }, "{a:1}"), (new Vec3(1, 2, 3), "(1, 2, 3)"),
            (new { a = 1, b = new[] { "x" } }, "{a:1,b:[x]}"), (new Rec(1, new DateTime(2020, 1, 2)), "{A:1,At:\"2020-01-02T00:00:00.0000000\"}"), ((1, "x"), "{Item1:1,Item2:x}"), (new KeyValuePair<string, int>("k", 1), "{Key:k,Value:1}"), (new Data { Count = 1, Parts = new() { new Data() } }, "{Text:null,Count:1,Parts:[{Text:null,Count:0,Parts:null,Mode:Fast,At:\"(0, 0, 0)\"}],Mode:Fast,At:\"(0, 0, 0)\"}"),
            // Code that may read the engine, its objects, a lazy sequence, an identity that is looked up.
            (new Computed(), null), (new Identified(), null), (FakeHost.Lamp, null), (new object[] { 1, FakeHost.Lamp }, null), (Enumerable.Range(0, 2).Where(_ => true), null), (new { node = FakeHost.Lamp }, null), (new Service(), null), (new Options(), null), (Enumerable.Range(0, 3000).ToList(), null),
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
