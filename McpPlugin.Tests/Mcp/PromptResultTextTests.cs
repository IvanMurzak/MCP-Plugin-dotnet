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
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Tests.Mcp
{
    [Collection("McpPlugin")]
    public class PromptResultTextTests
    {
        public enum Mode { Off, On }

        // An engine type: its ToString loses precision, the host registered a converter for it.
        public struct Vec
        {
            public float x, y;
            public Vec(float x, float y) { this.x = x; this.y = y; }
            public override string ToString() => FormattableString.Invariant($"({x:F2}, {y:F2})");
        }

        public sealed class VecConverter : JsonConverter<Vec>
        {
            public override Vec Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();
            public override void Write(Utf8JsonWriter writer, Vec value, JsonSerializerOptions options)
            {
                writer.WriteStartObject();
                writer.WriteNumber("x", value.x);
                writer.WriteNumber("y", value.y);
                writer.WriteEndObject();
            }
        }

        public struct Path { public string Text; public override string ToString() => "Path!"; }

        public sealed class PathConverter : JsonConverter<Path>
        {
            public override Path Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();
            public override void Write(Utf8JsonWriter writer, Path value, JsonSerializerOptions options) => writer.WriteStringValue(value.Text);
        }

        public sealed class Plain { public int A { get; set; } = 1; public Vec Position { get; set; } = new Vec(0.125f, 2); }
        public sealed class Named { public override string ToString() => "named"; }
        public record Point(int X, int Y);
        public record struct PointStruct(int X, string Name);
        public record Report(string Title, List<string> Lines);
        public record Placed(string Title, Vec Position);
        public record Custom(List<int> Items) { public override string ToString() => "custom"; }
        public record Nested(Point Point, Report Report);
        public record Cyclic(string Name)
        {
            public Cyclic? Parent { get; set; }
            public int Throws => throw new InvalidOperationException("getter");
            protected virtual bool PrintMembers(StringBuilder b) { b.Append("Name = " + Name); return true; }
        }
        public record Printed(string Title, List<string> Lines) { protected virtual bool PrintMembers(StringBuilder b) { b.Append(Lines[0]); return true; } }
        public record PrintedChild(string Title, List<string> Lines) : Printed(Title, Lines);
        public sealed class GenericToString { public override string ToString() => "generic"; public string ToString<T>() => "x"; }
        public sealed class OwnTuple : System.Runtime.CompilerServices.ITuple
        {
            public int Length => 1;
            public object? this[int index] => new List<int>();
            public override string ToString() => "row";
        }
        public sealed class Node { public Node? Next => this; public Func<int> Callback => () => 1; }

        static Reflector CreateReflector()
        {
            var reflector = new Reflector();
            reflector.JsonSerializer.AddConverter(new VecConverter());
            reflector.JsonSerializer.AddConverter(new PathConverter());
            return reflector;
        }

        public sealed class Prompts
        {
            private readonly object? _result;
            public Prompts(object? result) => _result = result;
            public object? Get() => _result;
        }

        static async Task<ResponseGetPrompt[]> Run(object? result)
        {
            var prompt = RunPrompt.CreateFromInstanceMethod(CreateReflector(), NullLogger.Instance, "p", new Prompts(result), typeof(Prompts).GetMethod(nameof(Prompts.Get))!);
            return new[]
            {
                await prompt.Run("r1", default, Array.Empty<object?>()),
                await prompt.Run("r1", new Dictionary<string, JsonElement>()),
            };
        }

        // Both ways to run a prompt: the text must be the same.
        static async Task<string> Text(object? result)
        {
            var responses = await Run(result);
            foreach (var r in responses) r.Status.ShouldBe(ResponseStatus.Success);
            var texts = responses.Select(r => r.Messages.Single().Content.Text).ToArray();
            texts[1].ShouldBe(texts[0]);
            return texts[0]!;
        }

        static string Compact(string json) => JsonNode.Parse(json)!.ToJsonString();

        public static IEnumerable<object[]> Unchanged() => new object[]
        {
            "text", "", "{\"a\":1}", "[1]", "\"quoted\"", "Текст",
            42, -1L, (byte)7, 1.5, 1.5f, 1.10m, true, 'c', double.NaN,
            Mode.On, DayOfWeek.Friday, BindingFlags.Public | BindingFlags.Static,
            new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(2)), TimeSpan.FromSeconds(90),
            Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
            new Uri("https://ai-game.dev/a b"), new Version(1, 2, 3), new System.Numerics.BigInteger(123), typeof(string), new StringBuilder("built"),
            new InvalidOperationException("boom"), CultureInfo.InvariantCulture, JsonNode.Parse("{\"a\":[1,2]}")!, JsonDocument.Parse("{\"a\":  1}").RootElement,
            new Named(), new Point(1, 2), new PointStruct(1, "n"), new Custom(new List<int>()), (1, "a"), Tuple.Create(1, "a"), new { A = 1, B = "b" },
            new KeyValuePair<string, int>("k", 1), new KeyValuePair<string, Point>("k", new Point(1, 2)), (1, (2, Mode.On)), (1, (string?)null),
            Ring(), new Printed("t", new List<string> { "a" }), new PrintedChild("t", new List<string> { "a" }), new GenericToString(), new OwnTuple(),
        }.Select(v => new[] { v });

        [Theory]
        [MemberData(nameof(Unchanged), DisableDiscoveryEnumeration = true)]
        public async Task ATextThatReadsWell_IsItsToString(object result)
            => (await Text(result)).ShouldBe(In(CultureInfo.InvariantCulture, () => result.ToString()));

        static T In<T>(CultureInfo culture, Func<T> action)
        {
            var before = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = culture;
            try { return action(); }
            finally { CultureInfo.CurrentCulture = before; }
        }

        public record Measured(double X, DateTime At);

        public static IEnumerable<object[]> OfCulture() => new[]
        {
            new object[] { -1.5, "-1.5" },
            new object[] { -1.5f, "-1.5" },
            new object[] { -1.10m, "-1.10" },
            new object[] { (Half)(-1.5), "-1.5" },
            new object[] { -42, "-42" },
            new object[] { new System.Numerics.BigInteger(-42), "-42" },
            new object[] { new DateOnly(2026, 1, 2), "01/02/2026" },
            new object[] { new DateTime(2026, 1, 2, 13, 4, 5), "01/02/2026 13:04:05" },
            new object[] { new DateTimeOffset(2026, 1, 2, 13, 4, 5, TimeSpan.FromHours(-2)), "01/02/2026 13:04:05 -02:00" },
            new object[] { Mode.On, "On" },
            new object[] { DayOfWeek.Friday, "Friday" },
            new object[] { (Mode)(-5), "-5" },
            new object[] { (1.5, -2.5), "(1.5, -2.5)" },
            new object[] { new KeyValuePair<string, double>("a", 1.5), "[a, 1.5]" },
            new object[] { new { A = -1.5 }, "{ A = -1.5 }" },
            new object[] { new Measured(1.5, new DateTime(2026, 1, 2)), "Measured { X = 1.5, At = 01/02/2026 00:00:00 }" },
            new object[] { new System.Numerics.Complex(1.5, -2.5), "<1.5; -2.5>" },
        };

        [Theory]
        [MemberData(nameof(OfCulture), DisableDiscoveryEnumeration = true)]
        public async Task ANumberOrDate_IsTheSameOnEveryMachine(object result, string expected)
        {
            foreach (var name in new[] { "", "en-US", "de-DE", "sv-SE", "tr-TR", "fa-IR" })
            {
                CultureInfo culture;
                try { culture = CultureInfo.GetCultureInfo(name); }
                catch (CultureNotFoundException) { continue; } // globalization-invariant mode

                var task = In(culture, () =>
                {
                    var text = Text(result);
                    CultureInfo.CurrentCulture.ShouldBe(culture); // put back
                    return text;
                });
                (await task).ShouldBe(expected, name);
            }
        }

        static Cyclic Ring()
        {
            var a = new Cyclic("a");
            a.Parent = new Cyclic("b") { Parent = a };
            return a;
        }

        public static IEnumerable<object[]> Serialized() => new[]
        {
            new object[] { new List<string> { "a", "b" }, "[\"a\",\"b\"]" },
            new object[] { new[] { 1, 2 }, "[1,2]" },
            new object[] { Enumerable.Range(1, 2).Select(i => i * 2), "[2,4]" },
            new object[] { new Dictionary<string, int> { ["a"] = 1 }, "{\"a\":1}" },
            new object[] { new Plain(), "{\"A\":1,\"Position\":{\"x\":0.125,\"y\":2}}" },
            // Engine types: their converter, whatever their ToString
            new object[] { new Vec(0.125f, 2), "{\"x\":0.125,\"y\":2}" },
            new object[] { new[] { new Vec(0.125f, 2) }, "[{\"x\":0.125,\"y\":2}]" },
            // Texts composed of their members' texts, one of which does not read well
            new object[] { new Report("t", new List<string> { "a" }), "{\"Title\":\"t\",\"Lines\":[\"a\"]}" },
            new object[] { new Placed("t", new Vec(0.125f, 2)), "{\"Title\":\"t\",\"Position\":{\"x\":0.125,\"y\":2}}" },
            new object[] { new Nested(new Point(1, 2), new Report("t", new List<string>())), "{\"Point\":{\"X\":1,\"Y\":2},\"Report\":{\"Title\":\"t\",\"Lines\":[]}}" },
            new object[] { (1, new List<int> { 2 }), "{\"Item1\":1,\"Item2\":[2]}" },
            new object[] { new KeyValuePair<string, int[]>("k", new[] { 1 }), "{\"Key\":\"k\",\"Value\":[1]}" },
            new object[] { new { A = new[] { 1 } }, "{\"A\":[1]}" },
        };

        [Theory]
        [MemberData(nameof(Serialized), DisableDiscoveryEnumeration = true)]
        public async Task AnythingElse_IsTheReflectorsJson(object result, string json)
            => Compact(await Text(result)).ShouldBe(json);

        [Fact]
        public async Task TheJsonIsWrittenWithTheReflectorsOptions()
            => (await Text(new[] { 1, 2 })).ShouldBe(JsonSerializer.Serialize(new[] { 1, 2 }, CreateReflector().JsonSerializerOptions));

        [Fact]
        public async Task AConverterThatWritesText_GivesTheTextWithoutQuotes()
            => (await Text(new Path { Text = "a \"b\"" })).ShouldBe("a \"b\"");

        [Fact]
        public async Task AResultThatCannotBeSerialized_KeepsItsToString()
            => (await Text(new Node())).ShouldBe(typeof(Node).FullName);

        [Fact]
        public async Task ResponseGetPrompt_IsReturnedAsIs()
        {
            var response = ResponseGetPrompt.Success("hi", Role.Assistant, "d");
            foreach (var r in await Run(response)) r.ShouldBeSameAs(response);
        }

        [Fact]
        public async Task Null_IsStillAnError()
        {
            foreach (var r in await Run(null)) r.Status.ShouldBe(ResponseStatus.Error);
        }
    }
}
