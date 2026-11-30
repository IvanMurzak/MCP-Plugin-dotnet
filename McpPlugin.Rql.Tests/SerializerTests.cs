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
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging;
using global::Rql;
using global::Rql.Execution;
using Shouldly;
using Xunit;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace Newtonsoft.Json
{
    // Found by its name: RQL has no dependency on the library.
    internal sealed class JsonConverterAttribute : Attribute { public JsonConverterAttribute(Type type) { ConverterType = type; } public Type ConverterType { get; } }
    internal sealed class IsoDateTimeConverter { }
}

namespace com.IvanMurzak.McpPlugin.Rql.Tests
{
    /// <summary>Types written for a serializer (RQL's ADR-0017) as arguments, in descriptions and as results of tools.</summary>
    public class SerializerTests
    {
        public sealed class MoneyConverter : JsonConverter<Money>
        {
            public override Money Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.Number) return new Money { Amount = reader.GetInt64(), Currency = "EUR" };
                if (reader.TokenType == JsonTokenType.StartObject) return new Money { Amount = JsonElement.ParseValue(ref reader).GetProperty("amount").GetInt64(), Currency = "JPY" };
                var parts = reader.GetString()!.Split(' ');
                return parts.Length == 2 ? new Money { Amount = long.Parse(parts[0]), Currency = parts[1] } : throw new FormatException("give it as \"5 USD\"");
            }
            public override void Write(Utf8JsonWriter writer, Money value, JsonSerializerOptions options)
            {
                if (value.Amount < 0) throw new InvalidOperationException("no negative money");
                writer.WriteStringValue(value.Amount + " " + value.Currency);
            }
        }

        [JsonConverter(typeof(MoneyConverter)), Description("an amount and a currency: \"5 USD\"")]
        public struct Money { public long Amount; public string Currency; }

        public sealed class TempConverter : JsonConverter<Temp>
        {
            public override Temp Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => new(reader.GetDouble(), options.WriteIndented);
            public override void Write(Utf8JsonWriter writer, Temp value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, new { value.C, value.Host });
        }
        [JsonConverter(typeof(TempConverter))]
        public class Temp { public Temp(double c, bool host) { C = c; Host = host; } public double C { get; } public bool Host { get; } }

        /// <summary>Text as it is: "1 + 2" and "2020-01-02" are no expressions of its.</summary>
        public sealed class TagConverter : JsonConverter<Tag>
        {
            public override Tag Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => new() { Text = reader.TokenType == JsonTokenType.Number ? "number " + reader.GetDouble() : reader.GetString()! };
            public override void Write(Utf8JsonWriter writer, Tag value, JsonSerializerOptions options) => writer.WriteStringValue("tag:" + value.Text);
        }
        [JsonConverter(typeof(TagConverter))] public class Tag { public string Text { get; set; } = ""; }

        public sealed class CodeConverter : JsonConverter<Code>
        {
            public override Code Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.GetString() switch { "code-red" => Code.Red, "code-blue" => Code.Blue, var s => throw new JsonException("no code " + s) };
            public override void Write(Utf8JsonWriter writer, Code value, JsonSerializerOptions options) => writer.WriteStringValue(value == Code.Red ? "code-red" : "code-blue");
        }
        [JsonConverter(typeof(CodeConverter))] public enum Code { Red, Blue }
        [JsonConverter(typeof(JsonStringEnumConverter))] public enum Plain { Fast, Slow }
        public sealed class NumberConverter : JsonConverter<Numbered>
        {
            public override Numbered Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => (Numbered)(reader.GetInt32() / 10);
            public override void Write(Utf8JsonWriter writer, Numbered value, JsonSerializerOptions options) => writer.WriteNumberValue((int)value * 10);
        }
        [JsonConverter(typeof(NumberConverter))] public enum Numbered { A, B }

        public sealed class HexConverter : JsonConverter<int>
        {
            public override int Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => Convert.ToInt32(reader.GetString()!, 16);
            public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString("x"));
        }

        public sealed class PathConverter : JsonConverter<PathList>
        {
            public override PathList Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) { var p = new PathList(); p.AddRange(reader.GetString()!.Split('/')); return p; }
            public override void Write(Utf8JsonWriter writer, PathList value, JsonSerializerOptions options) => writer.WriteStringValue(string.Join("/", value));
        }
        [JsonConverter(typeof(PathConverter))] public class PathList : List<string> { }

        // A converter on an engine type and on one with an adapter: the engine's rules win.
        [JsonConverter(typeof(NodeConverter))] public class OwnNode : FakeNode { }
        public sealed class NodeConverter : JsonConverter<OwnNode>
        {
            public override OwnNode Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new InvalidOperationException("ran");
            public override void Write(Utf8JsonWriter writer, OwnNode value, JsonSerializerOptions options) => throw new InvalidOperationException("ran");
        }

        public class Order
        {
            public Money Price { get; set; }
            public List<Money>? Parts { get; set; }
            [JsonConverter(typeof(HexConverter)), Description("the colour")] public int Color { get; set; }
            [JsonConverter(typeof(JsonStringEnumConverter))] public Plain Mode { get; set; }
            [JsonIgnore] public string? Secret { get; set; }
            [JsonPropertyName("klass")] public string? Class { get; set; }
            [NonSerialized] public int Cache;
            [Description("the pass")] public string Password { set => Seen = value; }
            internal string Seen = "";
        }
        public class Priced { public Priced(Money price, [Description("how many")] int count = 1) { Price = price; Count = count; } public Money Price { get; } public int Count { get; } }
        public class Box<T> { public T? Value { get; set; } }

        static readonly AccessorMode[] Modes = { AccessorMode.Compiled, AccessorMode.Reflection };
        static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        static string Quoted(string s) => "\"" + Esc(s) + "\"";

        const string MoneyExpected = " Expected Money — JSON that its converter MoneyConverter reads (text, a number, a list or an object: not known here); an amount and a currency: \"5 USD\"";

        // type, the agent's JSON, what a tool that returns its argument answers
        public static IEnumerable<object[]> Arguments => new (Type type, string json, string expected)[]
        {
            // a JSON value, the same as an RQL literal in text, text
            (typeof(Money), "{\"amount\": 5}", "5 JPY"), (typeof(Money), Quoted("{amount: 5}"), "5 JPY"), (typeof(Money), Quoted("{\"amount\": 5}"), "5 JPY"),
            (typeof(Money), "7", "7 EUR"), (typeof(Money), Quoted("7"), "7 EUR"), (typeof(Money), Quoted("5 USD"), "5 USD"), (typeof(Money), Quoted("\"5 USD\""), "5 USD"), (typeof(Money), Quoted("'5 USD'"), "5 USD"), (typeof(Money), Quoted("3 + 4"), "7 EUR"),
            (typeof(Money?), "null", "null"), (typeof(Money?), Quoted("null"), "null"), (typeof(Money?), "7", "7 EUR"),
            (typeof(Money), Quoted("x"), "!'value': MoneyConverter (JSON converter of Money) does not read it: FormatException: give it as \"5 USD\"." + MoneyExpected),
            (typeof(Money), "{\"Amount\": 5}", "!'value': MoneyConverter (JSON converter of Money) does not read it: KeyNotFoundException: The given key was not present in the dictionary." + MoneyExpected),
            (typeof(Money), Quoted("ref(\"FakeNode#1\")"), "!'value': a FakeNode is no JSON value." + MoneyExpected),
            (typeof(Money), Quoted("ref(\"FakeNode#9\")"), "!'value': reference 'FakeNode#9' does not resolve to a live object." + MoneyExpected),
            (typeof(Temp), "36.5", "{C:36.5,Host:true}"), (typeof(Temp), Quoted("36.5"), "{C:36.5,Host:true}"), (typeof(Temp), Quoted("1 + 2"), "{C:3,Host:true}"), (typeof(Temp), Quoted("fake.find(\"Lamp\").Id"), "{C:1,Host:true}"),
            (typeof(Tag), Quoted("2020-01-02"), "tag:2020-01-02"), (typeof(Tag), Quoted("1 + 2"), "tag:1 + 2"), (typeof(Tag), Quoted("Root/Lamp"), "tag:Root/Lamp"), (typeof(Tag), Quoted("5"), "tag:5"), (typeof(Tag), "5", "tag:number 5"), (typeof(Tag), Quoted("[a] b"), "tag:[a] b"), (typeof(Tag), Quoted("null"), "null"),
            (typeof(List<Money>), "[\"5 USD\", 7, {\"amount\": 1}]", "3 results\n5 USD\n7 EUR\n1 JPY"), (typeof(Money[]), Quoted("[\"5 USD\", 7]"), "2 results\n5 USD\n7 EUR"), (typeof(Dictionary<string, Money>), "{\"a\": \"5 USD\"}", "{a:\"5 USD\"}"), (typeof(List<Money?>), "[null, 1]", "2 results\nnull\n1 EUR"),
            (typeof(List<Money>), "[\"x\"]", "!'value': [0]: MoneyConverter (JSON converter of Money) does not read it: FormatException: give it as \"5 USD\". Expected [Money]"),
            (typeof(Code), Quoted("code-blue"), "code-blue"), (typeof(Code), Quoted("Blue"), "code-blue"), (typeof(Code), Quoted("x"), "!'value': expected one of code-red, code-blue. Expected code-red|code-blue"), (typeof(List<Code>), "[\"code-blue\"]", "1 result\ncode-blue"),
            (typeof(Plain), Quoted("slow"), "Slow"), (typeof(Plain), Quoted("Plain.Slow"), "Slow"), (typeof(Plain?), "null", "null"), (typeof(Numbered), "10", "10"), (typeof(Numbered), Quoted("B"), "10"), (typeof(Numbered), Quoted("10"), "10"),
            (typeof(PathList), Quoted("a/b"), "a/b"), (typeof(Box<Money>), "{\"Value\": \"5 USD\"}", "{Value:\"5 USD\"}"), (typeof(Priced), "{\"price\": \"5 USD\"}", "{Price:\"5 USD\",Count:1}"),
            (typeof(Order), "{\"Price\": \"5 USD\", \"Parts\": [1], \"Color\": \"ff\", \"Mode\": \"slow\", \"klass\": \"a\"}", "{Price:\"5 USD\",Parts:[\"1 EUR\"],Color:ff,Mode:Slow,Class:a}"),
            (typeof(Order), "{\"Color\": 255}", "!'value': 'Color': HexConverter (JSON converter of int) does not read it: InvalidOperationException: Cannot get the value of a token type 'Number' as a string.~"),
            (typeof(Order), "{\"Secret\": \"a\"}", "!'value': member 'Secret' of Order is marked [JsonIgnore]: a literal cannot set it.~"), (typeof(Order), "{\"Cache\": 1}", "!'value': no member 'Cache' on Order.~"),
            // engine types keep the engine's rules
            (typeof(OwnNode), Quoted("Lamp"), "!'value': no object named 'Lamp'. Expected OwnNode — ref(\"OwnNode#12\") from a query"),
            // JSON, text buffers, memory, wide numbers
            (typeof(JsonDocument), "{\"a\": [1, \"x\"]}", "{a:[1,x]}"), (typeof(JsonDocument), Quoted("a b"), "a b"), (typeof(Box<JsonElement>), "{\"Value\": {\"a\": 1}}", "{Value:{a:1}}"), (typeof(Box<JsonNode>), "{\"Value\": [1]}", "{Value:[1]}"), (typeof(List<JsonElement>), "[{\"a\": 1}, 2]", "2 results\n{a:1}\n2"), (typeof(Box<JsonObject>), "{\"Value\": [1]}", "!'value': 'Value': expected JsonObject.~"),
            (typeof(StringBuilder), Quoted("1 + 2"), "1 + 2"), (typeof(StringBuilder), Quoted("{a: 1}"), "{a: 1}"), (typeof(StringBuilder), "{\"a\": 1}", "{\"a\": 1}"), (typeof(StringBuilder), "null", "null"), (typeof(ReadOnlyMemory<char>), Quoted("'a'"), "'a'"), (typeof(List<StringBuilder>), "[\"a\", \"b\"]", "2 results\na\nb"),
            (typeof(Memory<int>), "[1, 2]", "2 results\n1\n2"), (typeof(ReadOnlyMemory<Money>), "[1]", "1 result\n1 EUR"), (typeof(Memory<int>), Quoted("x"), "!'value': expected int[]. Expected [int]"),
            (typeof(BigInteger), "100000000000000000000001", "100000000000000000000001"), (typeof(BigInteger), Quoted("100000000000000000000001"), "100000000000000000000001"), (typeof(BigInteger), Quoted("2 + 3"), "5"), (typeof(Int128), "100000000000000000000001", "100000000000000000000001"), (typeof(Half), "1.5", "1.5"),
            (typeof(DateTime), Quoted("2020-01-02"), "2020-01-02T00:00:00.0000000"), (typeof(Guid), Quoted("00000000-0000-0000-0000-000000000001"), "00000000-0000-0000-0000-000000000001"), (typeof(DateTime), Quoted("soon"), "!'value': expected DateTime as text, e.g. \"2026-01-31T12:30:00Z\". Expected DateTime — text, e.g. \"2026-01-31T12:30:00Z\""),
        }.SelectMany(c => Modes.Select(m => new object[] { m, c.type, c.json, c.expected }));

        sealed class OptionsHost : FakeHost
        {
            public OptionsHost(AccessorMode mode = AccessorMode.Compiled) : base(mode) { }
            public readonly Reflector Reflector = new();
            public ILogger? Log;
            protected internal override JsonSerializerOptions? JsonOptions => Reflector.JsonSerializerOptions;
            protected internal override ILogger? Logger => Log;
        }

        static string Answer(RqlToolBinding binding, Type type, string json)
        {
            object? value;
            try { if (!Calls.TryConvert(binding, type, json, out value)) return "declined"; }
            catch (ArgumentException e) { return "!" + e.Message; }
            binding.TryPresent(value, out var text).ShouldBeTrue();
            return text;
        }

        [Theory]
        [MemberData(nameof(Arguments))]
        public void AnArgumentIsReadAndAResultWrittenByTheTypesOwnRules(AccessorMode mode, Type type, string json, string expected)
        {
            var answer = Answer(new RqlToolBinding(new OptionsHost(mode)), type, json);
            if (expected.EndsWith("~")) answer.ShouldStartWith(expected.TrimEnd('~'));
            else answer.ShouldBe(expected);
        }

        // ------------------------------------------------------------ descriptions

        public static IEnumerable<object[]> Described => new (Type type, string expected)[]
        {
            (typeof(Money), "RQL: Money|Money — JSON that its converter MoneyConverter reads (text, a number, a list or an object: not known here); an amount and a currency: \"5 USD\""),
            (typeof(Temp), "RQL: Temp|Temp — JSON that its converter TempConverter reads (text, a number, a list or an object: not known here)"),
            (typeof(List<Temp>), "RQL: [Temp]|Temp — JSON that its converter TempConverter reads (text, a number, a list or an object: not known here)"),
            (typeof(PathList), "RQL: PathList|PathList — JSON that its converter PathConverter reads (text, a number, a list or an object: not known here)"),
            (typeof(Priced), "RQL: Priced|Priced {Price Money, Count int (how many)}|Money — JSON that its converter MoneyConverter reads (text, a number, a list or an object: not known here); an amount and a currency: \"5 USD\""),
            (typeof(Order), "RQL: Order|Order {Price Money, Parts [Money], Color any (JSON that its converter HexConverter reads; the colour), Mode Fast|Slow, Class string, Password string (write-only; the pass)}|Money — JSON that its converter MoneyConverter reads (text, a number, a list or an object: not known here); an amount and a currency: \"5 USD\""),
            (typeof(Code), "{\"type\":\"string\",\"enum\":[\"code-red\",\"code-blue\"]}"), (typeof(Plain), "{\"type\":\"string\",\"enum\":[\"Fast\",\"Slow\"]}"), (typeof(Numbered), "{\"type\":\"string\",\"enum\":[\"A\",\"B\"]}"),
            (typeof(Dictionary<Code, int>), "RQL: {code-red|code-blue: int}"), (typeof(OwnNode), "RQL: OwnNode|OwnNode — ref(\"OwnNode#12\") from a query"),
            (typeof(JsonDocument), "RQL: any"), (typeof(JsonValue), "RQL: any"), (typeof(JsonObject), "RQL: {string: any}"), (typeof(JsonArray), "RQL: [any]"), (typeof(Box<JsonElement>), "RQL: Box<JsonElement>|Box<JsonElement> {Value any}"),
            (typeof(StringBuilder), "{\"type\":\"string\"}"), (typeof(List<StringBuilder>), "{\"type\":\"array\",\"items\":{\"type\":\"string\"}}"), (typeof(Memory<int>), "RQL: [int]"), (typeof(ReadOnlyMemory<char>), "{\"type\":\"string\"}"), (typeof(Memory<Money>), "RQL: [Money]|Money — JSON that its converter MoneyConverter reads (text, a number, a list or an object: not known here); an amount and a currency: \"5 USD\""),
            (typeof(BigInteger), "RQL: int"), (typeof(Half), "RQL: float"), (typeof(Int128), "RQL: int"), (typeof(DateTime), "RQL: DateTime|DateTime — text, e.g. \"2026-01-31T12:30:00Z\""), (typeof(Guid?), "RQL: Guid|Guid — text, e.g. \"00000000-0000-0000-0000-000000000000\""),
        }.SelectMany(c => Modes.Select(m => new object[] { m, c.type, c.expected }));

        [Theory]
        [MemberData(nameof(Described))]
        public void ADescriptionSaysWhatCanBeGiven(AccessorMode mode, Type type, string expected)
        {
            var signature = new RqlToolBinding(new FakeHost(mode)).Describe("tool", Calls.Taking(type), null)!;
            var schema = signature.InputSchema["properties"]!["value"]!.AsObject();
            (schema.ContainsKey("description") ? string.Join("|", new[] { (string?)schema["description"] }.Concat((signature.Description ?? "").Split('\n').Skip(1))) : schema.ToJsonString()).ShouldBe(expected);
        }

        // ------------------------------------------------------------ results, options, logger, switch

        [Fact]
        public void AConverterThatFailsIsTheToolsError()
        {
            var binding = new RqlToolBinding(new FakeHost());
            binding.TryPresent(new Money { Amount = -1 }, out var text).ShouldBeFalse();
            text.ShouldBe("error getter-threw: MoneyConverter (JSON converter of Money) does not write it: InvalidOperationException: no negative money");
            binding.TryPresent(new Order { Price = new Money { Amount = -1 }, Secret = "s", Password = "p" }, out text).ShouldBeTrue();
            text.ShouldBe("{Price:error(getter-threw),Parts:null,Color:\"0\",Mode:Fast,Class:null}\nnote: error cell getter-threw: MoneyConverter (JSON converter of Money) does not write it: InvalidOperationException: no negative money");
        }

        [Fact]
        public void TheConverterGetsTheHostsOptionsUnlessTheEngineHasItsOwn()
        {
            Answer(new RqlToolBinding(new FakeHost()), typeof(Temp), "1").ShouldBe("{C:1,Host:false}");
            Answer(new RqlToolBinding(new OptionsHost()), typeof(Temp), "1").ShouldBe("{C:1,Host:true}");
            var host = new OptionsHost();
            host.Rql!.JsonOptions = () => new JsonSerializerOptions();
            Answer(new RqlToolBinding(host), typeof(Temp), "1").ShouldBe("{C:1,Host:false}");
            host.Rql = FakeHost.NewEngine(); // another engine, the same host
            Answer(new RqlToolBinding(host), typeof(Temp), "1").ShouldBe("{C:1,Host:true}");
        }

        [Fact]
        public void AHostSwitchesSerializerAttributesOff()
        {
            var host = new FakeHost();
            host.Rql!.SerializerAttributes = false;
            Answer(new RqlToolBinding(host), typeof(Money), "{\"Amount\": 5}").ShouldBe("{Amount:5,Currency:null}");
            new RqlToolBinding(host).Describe("tool", Calls.Taking(typeof(Temp)), null)!.Description!.ShouldEndWith("\nTemp {C float, Host bool}");
        }

        sealed class Log : ILogger
        {
            public readonly List<string> Lines = new();
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel level) => true;
            void ILogger.Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Add(level + ": " + formatter(state, exception));
        }

        [Newtonsoft.Json.JsonConverter(typeof(Newtonsoft.Json.IsoDateTimeConverter))] public class Dated { public int X { get; set; } }

        [Fact]
        public void ANewtonsoftConverterIsLoggedOnce()
        {
            var log = new Log();
            var host = new OptionsHost { Log = log };
            for (var i = 0; i < 2; i++)
            {
                var binding = new RqlToolBinding(host);
                binding.Describe("tool", Calls.Taking(typeof(Dated)), null)!.Description!.ShouldEndWith("\nDated {X int}");
                Answer(binding, typeof(Dated), "{\"X\": 1}").ShouldBe("{X:1}");
            }
            log.Lines.ShouldBe(new[] { "Warning: Dated has the Newtonsoft.Json converter IsoDateTimeConverter, which is not run: its values are read and shown by their members. Add an RQL adapter for the type, or a System.Text.Json converter, to read and show it another way." });
        }

        // ------------------------------------------------------------ through the plugin: tools with and without the binding, engine values in JSON

        public static Order Reprice(Order order, Money price) { order.Price = price; return order; }

        [Fact]
        public async Task AToolCallUsesTheConverterWithAndWithoutTheBinding()
        {
            var host = new OptionsHost();
            var method = typeof(SerializerTests).GetMethod(nameof(Reprice))!;
            const string args = "{\"order\": {\"Price\": \"1 USD\", \"Color\": \"ff\", \"klass\": \"a\"}, \"price\": \"2 USD\"}";
            var without = await Calls.Call(Calls.Manager(host.Reflector, ("reprice", method)), "reprice", args);
            without.ShouldContain("\"Price\":\"2 USD\",\"Color\":\"ff\"");
            var manager = Calls.Manager(host.Reflector, ("reprice", method));
            new RqlToolBinding(host).Install(manager, ToolTextEscaping.Minimal);
            (await Calls.Call(manager, "reprice", args)).ShouldBe("Success: {Price:\"2 USD\",Parts:null,Color:ff,Mode:Fast,Class:a}");
            (await Calls.Call(manager, "reprice", "{\"order\": {}, \"price\": \"x\"}")).ShouldContain("'price': MoneyConverter (JSON converter of Money) does not read it: FormatException: give it as \"5 USD\"");
        }

        public static string Pay(Money value) => value.Amount + value.Currency;

        [Theory]
        [InlineData("5 USD", "Success: 5USD")]
        [InlineData("x", "Error: ")]
        public async Task APromptUsesTheConverter(string text, string expected)
        {
            var prompt = new RunPrompt(new OptionsHost().Reflector, "p", null, typeof(SerializerTests).GetMethod(nameof(Pay))!);
            var response = await prompt.Run("1", new Dictionary<string, JsonElement> { ["value"] = JsonSerializer.SerializeToElement(text) });
            (response.Status + ": " + string.Join("|", response.Messages.Select(m => m.Content.Text))).ShouldStartWith(expected);
        }

        public struct Tagged { public Money Price { get; set; } public FakeNode? Node { get; set; } }
        sealed class TaggedHost : FakeHost { protected internal override bool IsEngineType(Type type) => type == typeof(Tagged) || base.IsEngineType(type); }

        [Fact]
        public void AnEngineValuesMembersInJsonUseTheConverter()
        {
            var reflector = new Reflector();
            reflector.JsonSerializer.AddConverter(new RqlJsonConverter(new TaggedHost()));
            JsonSerializer.SerializeToNode(new Tagged { Price = new Money { Amount = 5, Currency = "USD" } }, reflector.JsonSerializerOptions)!.ToJsonString().ShouldBe("{\"Price\":\"5 USD\",\"Node\":null}");
            JsonSerializer.Deserialize<Tagged>("{\"Price\": \"5 USD\"}", reflector.JsonSerializerOptions).Price.Amount.ShouldBe(5);
            Should.Throw<JsonException>(() => JsonSerializer.Deserialize<Tagged>("{\"Price\": \"x\"}", reflector.JsonSerializerOptions)).Message.ShouldContain("'Price': MoneyConverter (JSON converter of Money) does not read it");
        }
    }
}
