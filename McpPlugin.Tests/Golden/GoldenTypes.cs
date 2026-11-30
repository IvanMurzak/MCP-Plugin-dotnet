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
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using com.IvanMurzak.ReflectorNet.Json;
using com.IvanMurzak.ReflectorNet.Model;
using com.IvanMurzak.ReflectorNet.Utils;

namespace com.IvanMurzak.McpPlugin.Tests.Golden
{
    public enum Color { Red, Green = 5, Blue = -1 }

    [Flags, Description("Which sides")]
    public enum Sides : byte { None = 0, Left = 1, Right = 2, Both = 3 }

    public enum Big : ulong { Zero = 0, Max = ulong.MaxValue }

    public struct Vec3 { public float x; public float y; public float z; public float Length => MathF.Sqrt(x * x + y * y + z * z); }

    public readonly struct Frozen { public Frozen(int a, string? b) { A = a; B = b; } public int A { get; } public string? B { get; } }

    public readonly struct Wrapped { [JsonConstructor] public Wrapped(int value) { Value = value; } public int Value { get; } }

    [Description("A person")]
    public class Person
    {
        [Description("Given name")] public string Name { get; set; } = "none";
        [Description("Age in years")] public int Age { get; set; } = 18;
        public string? Nick;
        public Color Favorite { get; set; }
        public Address? Home { get; set; }
        public List<string> Tags { get; set; } = new List<string>();
        [JsonIgnore] public string Hidden { get; set; } = "h";
        [JsonPropertyName("renamed_member")] public bool Renamed { get; set; }
        [Obsolete] public string? Old { get; set; }
        [NonSerialized] public int Skipped;
        public string ReadOnly => Name + "!";
        public int this[int i] => i;
        internal int Internal { get; set; }
        static public int Static { get; set; }
        private int Private { get; set; }
    }

    public class Address { [Required] public string? Street { get; set; } public int? Number { get; set; } [JsonRequired] public string City { get; set; } = ""; }

    public class Node { public string? Id { get; set; } public Node? Next { get; set; } public List<Node>? Children { get; set; } public Dictionary<string, Node>? Named { get; set; } }

    public class Required2 { public required string Must { get; set; } public required int? MustNullable { get; init; } public int May { get; init; } }

    public abstract class Shape { public string Kind { get; set; } = "shape"; }
    public sealed class Circle : Shape { public double Radius { get; set; } }
    public interface IShape { double Area { get; } }
    public interface INamedShape : IShape { string Name { get; } }
    public record Point(int X, int Y = 3);
    public record struct Pair(string Key, int? Value);
    public class NoDefaultCtor { public NoDefaultCtor(int count, string label) { Count = count; Label = label; } public int Count { get; } public string Label { get; } }
    public class Generic<T> { public T? Value { get; set; } public List<T>? Items { get; set; } }
    public class Outer { public class Inner { public int Deep { get; set; } } public Inner? In { get; set; } }
    public class Extra { public int Known { get; set; } [JsonExtensionData] public Dictionary<string, JsonElement>? Rest { get; set; } }
    public class ThrowingSetter { public int Value { get => 1; set { if (value < 0) throw new InvalidOperationException("negative"); } } }
    public class StringList : List<string> { public int Extra { get; set; } }
    public class Bag : Dictionary<string, int> { }
    public class CustomEnumerable : IEnumerable<int> { public int Seen { get; set; } public IEnumerator<int> GetEnumerator() { yield return 1; } System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator(); }
    public class WithObject { public object? Any { get; set; } public JsonElement Json { get; set; } public JsonNode? Node { get; set; } public Type? Type { get; set; } }
    public class AllScalars
    {
        public byte U8; public sbyte I8; public short I16; public ushort U16; public int I32; public uint U32; public long I64; public ulong U64;
        public float F32; public double F64; public decimal Dec; public bool Flag; public char Letter; public string? Text;
        public DateTime When; public DateTimeOffset Offset; public TimeSpan Span; public Guid Id; public Uri? Link; public Version? Ver;
    }

    [JsonConverter(typeof(TemperatureConverter))]
    public struct Temperature { public double Celsius; }
    public sealed class TemperatureConverter : JsonConverter<Temperature>
    {
        public override Temperature Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new Temperature { Celsius = double.Parse(reader.GetString()!.TrimEnd('C'), System.Globalization.CultureInfo.InvariantCulture) };
        public override void Write(Utf8JsonWriter writer, Temperature value, JsonSerializerOptions options) => writer.WriteStringValue(value.Celsius.ToString(System.Globalization.CultureInfo.InvariantCulture) + "C");
    }

    [JsonConverter(typeof(MoneyConverter))]
    public sealed class Money { public decimal Amount; public string Currency = ""; }
    /// <summary>A converter that describes itself (what engine plugins register for their types).</summary>
    public sealed class MoneyConverter : JsonSchemaConverter<Money>
    {
        public override JsonNode GetSchema() => new JsonObject { [JsonSchema.Type] = JsonSchema.String, [JsonSchema.Pattern] = "^[0-9.]+ [A-Z]{3}$" };
        public override JsonNode GetSchemaRef() => new JsonObject { [JsonSchema.Ref] = JsonSchema.RefValue + Id };
        public override IEnumerable<Type> GetDefinedTypes() { yield return typeof(Color); }
        public override Money? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) { var p = (reader.GetString() ?? throw new JsonException("money must be text")).Split(' '); return new Money { Amount = decimal.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture), Currency = p.Length > 1 ? p[1] : "USD" }; }
        public override void Write(Utf8JsonWriter writer, Money value, JsonSerializerOptions options) => writer.WriteStringValue($"{value.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)} {value.Currency}");
    }

    public static class GoldenTypes
    {
        public static readonly Type[] Scalars =
        {
            typeof(string), typeof(bool), typeof(char), typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong),
            typeof(float), typeof(double), typeof(decimal), typeof(Half), typeof(IntPtr), typeof(UIntPtr), typeof(DateTime), typeof(DateTimeOffset), typeof(DateOnly), typeof(TimeOnly),
            typeof(TimeSpan), typeof(Guid), typeof(Uri), typeof(Version), typeof(BigInteger), typeof(Complex), typeof(System.Net.IPAddress), typeof(System.Net.IPEndPoint),
            typeof(Color), typeof(Sides), typeof(Big),
        };
        public static readonly Type[] Nullables = { typeof(bool?), typeof(int?), typeof(long?), typeof(float?), typeof(decimal?), typeof(DateTime?), typeof(Guid?), typeof(TimeSpan?), typeof(Color?), typeof(Vec3?), typeof(char?), typeof(Wrapped?) };
        public static readonly Type[] Objects =
        {
            typeof(Vec3), typeof(Frozen), typeof(Wrapped), typeof(Person), typeof(Address), typeof(Node), typeof(Required2), typeof(Shape), typeof(Circle), typeof(IShape), typeof(INamedShape), typeof(Point), typeof(Pair),
            typeof(NoDefaultCtor), typeof(Generic<int>), typeof(Generic<Person>), typeof(Generic<List<Vec3>>), typeof(Outer), typeof(Outer.Inner), typeof(Extra), typeof(ThrowingSetter), typeof(WithObject), typeof(AllScalars), typeof(Temperature), typeof(Money),
            typeof((int, string)), typeof((int A, string B, bool C)), typeof(Tuple<int, string>), typeof(KeyValuePair<string, int>),
        };
        public static readonly Type[] Collections =
        {
            typeof(int[]), typeof(string[]), typeof(int[][]), typeof(int[,]), typeof(int[,,]), typeof(Vec3[]), typeof(Person[]), typeof(Color[]), typeof(int?[]), typeof(List<int>), typeof(List<string>), typeof(List<Person>), typeof(List<List<int>>),
            typeof(IList<int>), typeof(ICollection<string>), typeof(IReadOnlyList<int>), typeof(IReadOnlyCollection<Person>), typeof(IEnumerable<int>), typeof(IEnumerable<Person>), typeof(HashSet<int>), typeof(Queue<int>), typeof(LinkedList<int>),
            typeof(Dictionary<string, int>), typeof(Dictionary<string, Person>), typeof(Dictionary<int, string>), typeof(Dictionary<string, List<Vec3>>), typeof(IDictionary<string, int>), typeof(IReadOnlyDictionary<string, bool>), typeof(SortedDictionary<string, int>),
            typeof(StringList), typeof(Bag), typeof(CustomEnumerable), typeof(System.Collections.IEnumerable), typeof(System.Collections.ArrayList), typeof(byte[]), typeof(System.Collections.Immutable.ImmutableArray<int>), typeof(System.Collections.Immutable.ImmutableList<string>),
        };
        public static readonly Type[] Special =
        {
            typeof(object), typeof(JsonElement), typeof(JsonElement?), typeof(JsonNode), typeof(JsonObject), typeof(JsonArray), typeof(JsonValue), typeof(JsonDocument), typeof(Type), typeof(Assembly),
            typeof(MethodRef), typeof(MethodData), typeof(LogEntry), typeof(Logs), typeof(Action), typeof(Func<int, string>), typeof(System.Threading.CancellationToken), typeof(Memory<byte>), typeof(StringComparison),
        };

        /// <summary>Every form of an argument: each is read as each type.</summary>
        public static readonly string[] Values =
        {
            "null", "true", "false", "0", "1", "-1", "5", "300", "1.0", "1.5", "1e2", "2147483648", "-9223372036854775808", "18446744073709551615", "1e400",
            "\"\"", "\" \"", "\"null\"", "\"true\"", "\"False\"", "\"1\"", "\" 1 \"", "\"1.5\"", "\"1,5\"", "\"-1\"", "\"NaN\"", "\"Infinity\"", "\"1e2\"", "\"0x10\"", "\"x\"", "\"text\"",
            "\"Green\"", "\"green\"", "\"Purple\"", "\"Left, Right\"", "\"5\"",
            "\"2024-02-03T04:05:06Z\"", "\"2024-02-03T04:05:06.789+02:00\"", "\"2024-02-03\"", "\"04:05:06\"", "\"1.02:03:04\"", "\"3f2504e0-4f89-11d3-9a0c-0305e82c3301\"", "\"https://example.com/a?b=c\"", "\"1.2.3.4\"", "\"127.0.0.1:80\"", "\"System.String\"", "\"System.Collections.Generic.List<System.Int32>\"", "\"12.5C\"", "\"9.99 EUR\"", "\"<1; 2>\"",
            "[]", "[1]", "[1,2,3]", "[\"1\",\"2\"]", "[1,null]", "[1,\"x\"]", "[[1],[2,3]]", "[{}]", "[{\"Name\":\"a\"},null]", "[\"Red\",\"Green\"]", "[1.5]", "\"[1,2]\"", "\"[\\\"a\\\"]\"", "\"AQID\"",
            "{}", "{\"x\":1,\"y\":2}", "{\"X\":\"1\",\"Y\":2,\"z\":3.5}", "{\"unknown\":1}", "{\"Name\":\"Ann\",\"age\":\"7\",\"Nick\":null,\"Favorite\":\"Blue\",\"Home\":{\"Street\":\"s\",\"City\":\"c\",\"Number\":\"4\"},\"Tags\":[\"t\"],\"renamed_member\":1}",
            "{\"Name\":null,\"Age\":null}", "{\"Street\":\"s\"}", "{\"Street\":\"s\",\"City\":\"c\"}", "{\"Id\":\"a\",\"Next\":{\"Id\":\"b\"},\"Children\":[{\"Id\":\"c\"}],\"Named\":{\"k\":{\"Id\":\"d\"}}}", "{\"Must\":\"m\"}", "{\"Must\":\"m\",\"MustNullable\":3}", "{\"a\":1,\"b\":2}", "{\"1\":\"one\"}", "{\"k\":[{\"x\":1}]}", "{\"k\":{\"Name\":\"n\"}}",
            "{\"Value\":1}", "{\"Value\":\"1\",\"Items\":[1,\"2\"]}", "{\"Value\":-1}", "{\"Radius\":2,\"Kind\":\"k\"}", "{\"Key\":\"k\",\"Value\":2}", "{\"Count\":1,\"Label\":\"l\"}", "{\"Item1\":1,\"Item2\":\"two\",\"Item3\":true}", "{\"Known\":1,\"More\":[1]}", "{\"In\":{\"Deep\":3}}", "{\"Any\":{\"a\":1},\"Json\":[1],\"Node\":{\"n\":1},\"Type\":\"System.Int32\"}",
            "{\"U8\":1,\"I8\":\"2\",\"F32\":\"NaN\",\"F64\":1e2,\"Flag\":\"true\",\"Letter\":\"c\",\"Text\":\"t\",\"Span\":\"00:00:01\",\"Id\":\"3f2504e0-4f89-11d3-9a0c-0305e82c3301\",\"Link\":\"https://e.com\",\"Ver\":\"1.2\"}",
            "\"{\\\"x\\\":1}\"", "\"{\\\"Name\\\":\\\"s\\\"}\"", "\"\\\"{}\\\"\"", "{\"x\":\"bad\"}", "{\"Age\":\"many\"}", "{\"typeName\":\"System.Int32\",\"methodName\":\"Parse\",\"inputParameters\":[{\"typeName\":\"System.String\",\"name\":\"s\"}]}", "{\"Message\":\"m\",\"Depth\":2,\"Type\":\"Error\"}",
        };

        static readonly Type[] Dates = { typeof(DateTime), typeof(DateTime?), typeof(DateTimeOffset) };

        /// <summary>False for a text that becomes a date of today or of this machine's time zone.</summary>
        public static bool SameEverywhere(Type type, string text)
        {
            text = text.Trim('"');
            return Array.IndexOf(Dates, type) < 0
                || text.EndsWith("Z", StringComparison.Ordinal) || text.EndsWith("+02:00", StringComparison.Ordinal)
                || !DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);
        }

        // Their schemas are the framework's own members, different in every .NET version.
        public static readonly Type[] Framework = { typeof(MethodInfo), typeof(PropertyInfo), typeof(FieldInfo), typeof(ParameterInfo), typeof(ConstructorInfo), typeof(Exception), typeof(ArgumentException) };

        public static IEnumerable<Type> Schemas => Scalars.Concat(Nullables).Concat(Objects).Concat(Collections).Concat(Special);
        /// <summary>A smaller set, for prompts and resources.</summary>
        public static IEnumerable<Type> Common => Scalars.Concat(Nullables).Concat(Objects).Concat(Collections.Take(8));
        public static IEnumerable<Type> All => Schemas.Concat(Framework);
    }
}
