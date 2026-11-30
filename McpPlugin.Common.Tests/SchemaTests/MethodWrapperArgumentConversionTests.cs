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
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using com.IvanMurzak.ReflectorNet.Model;
using Xunit;
using Xunit.Abstractions;

namespace com.IvanMurzak.ReflectorNet.Tests.SchemaTests
{
    /// <summary>
    /// How <see cref="MethodWrapper"/> converts an argument: raw (not JSON) values, and refused JSON values. Every case runs through both overloads (named and positional).
    /// </summary>
    public class MethodWrapperArgumentConversionTests : BaseTest
    {
        public MethodWrapperArgumentConversionTests(ITestOutputHelper output) : base(output) { }

        public enum Mode { Off, On }

        // An engine type: the host registered a converter for it. Forms: "(1, 2, 3)", [1,2,3], {x,y,z} with zeros for missing members.
        public struct Vec
        {
            public float x, y, z;
            public Vec(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
            public override string ToString() => FormattableString.Invariant($"{x}|{y}|{z}");
        }

        public sealed class VecConverter : JsonConverter<Vec>
        {
            public override Vec Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                using var doc = JsonDocument.ParseValue(ref reader);
                var json = doc.RootElement;
                switch (json.ValueKind)
                {
                    case JsonValueKind.String:
                        var parts = json.GetString()!.Trim('(', ')').Split(',');
                        if (parts.Length != 3) throw new JsonException($"'{json.GetString()}' is not a Vec");
                        return FromList(parts.Select(p => float.Parse(p, CultureInfo.InvariantCulture)).ToArray());
                    case JsonValueKind.Array:
                        return FromList(json.EnumerateArray().Select(e => e.GetSingle()).ToArray());
                    case JsonValueKind.Object:
                        var result = new Vec();
                        foreach (var p in json.EnumerateObject())
                        {
                            if (p.Name == "x") result.x = p.Value.GetSingle();
                            else if (p.Name == "y") result.y = p.Value.GetSingle();
                            else if (p.Name == "z") result.z = p.Value.GetSingle();
                            else throw new JsonException($"a Vec has no member '{p.Name}'");
                        }
                        return result;
                    default:
                        throw new JsonException($"a Vec cannot be {json.ValueKind}");
                }
            }

            static Vec FromList(float[] v) => v.Length == 3 ? new Vec(v[0], v[1], v[2]) : throw new JsonException("a Vec has 3 numbers");

            public override void Write(Utf8JsonWriter writer, Vec value, JsonSerializerOptions options)
                => JsonSerializer.Serialize(writer, new[] { value.x, value.y, value.z });
        }

        public sealed class Poco { public int A { get; set; } public string? B { get; set; } }
        public interface IThing { }
        public sealed class OtherPoco { public int A { get; set; } = 1; }

        public static class Methods
        {
            public static Vec OfVec(Vec v) => v;
            public static Vec? OfNullableVec(Vec? v) => v;
            public static Vec[] OfVecs(Vec[] v) => v;
            public static List<Vec> OfVecList(List<Vec> v) => v;
            public static int OfInt(int v) => v;
            public static int? OfNullableInt(int? v) => v;
            public static long OfLong(long v) => v;
            public static double OfDouble(double v) => v;
            public static bool OfBool(bool v) => v;
            public static bool? OfNullableBool(bool? v) => v;
            public static Mode OfEnum(Mode v) => v;
            public static Mode? OfNullableEnum(Mode? v) => v;
            public static Guid OfGuid(Guid v) => v;
            public static Guid? OfNullableGuid(Guid? v) => v;
            public static TimeSpan OfTimeSpan(TimeSpan v) => v;
            public static Uri OfUri(Uri v) => v;
            public static string OfString(string v) => v;
            public static string? OfNullableString(string? v) => v;
            public static object? OfObject(object? v) => v;
            public static int[] OfInts(int[] v) => v;
            public static Poco? OfPoco(Poco? v) => v;
            public static IThing? OfThing(IThing? v) => v;
            public static int OfDefault(int v = 7) => v;
            public static int OfRef(ref int v) => v;
        }

        static Reflector CreateReflector()
        {
            var reflector = new Reflector();
            reflector.JsonSerializer.AddConverter(new VecConverter());
            return reflector;
        }

        static MethodWrapper Wrap(string method)
            => MethodWrapper.Create(CreateReflector(), null, typeof(Methods).GetMethod(method)!);

        // Both overloads: they must give the same value.
        static async Task<object?> Call(string method, object? value)
        {
            var named = await Wrap(method).InvokeDict(new Dictionary<string, object?> { ["v"] = value });
            var positional = await Wrap(method).Invoke(new object?[] { value });
            Assert.Equal(named, positional);
            return named;
        }

        // Both overloads: they must fail the same way.
        static async Task<string> Refused(string method, object? value)
        {
            var named = await Assert.ThrowsAsync<ArgumentException>(() => Wrap(method).InvokeDict(new Dictionary<string, object?> { ["v"] = value }));
            var positional = await Assert.ThrowsAsync<ArgumentException>(() => Wrap(method).Invoke(new object?[] { value }));
            Assert.Equal(named.Message, positional.Message);
            return named.Message;
        }

        static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

        #region Raw values

        public static IEnumerable<object?[]> RawValues()
        {
            var guid = Guid.NewGuid();
            yield return new object?[] { nameof(Methods.OfVec), "(1, 2, 3)", new Vec(1, 2, 3) };
            yield return new object?[] { nameof(Methods.OfVec), "[1, 2, 3]", new Vec(1, 2, 3) };
            yield return new object?[] { nameof(Methods.OfVec), "{\"x\":1,\"y\":2,\"z\":3}", new Vec(1, 2, 3) };
            yield return new object?[] { nameof(Methods.OfVec), new[] { 1f, 2f, 3f }, new Vec(1, 2, 3) };
            yield return new object?[] { nameof(Methods.OfVec), new List<object> { 1, 2.5, 3f }, new Vec(1, 2.5f, 3) };
            yield return new object?[] { nameof(Methods.OfVec), new Dictionary<string, object> { ["x"] = 1, ["y"] = 2 }, new Vec(1, 2, 0) };
            yield return new object?[] { nameof(Methods.OfNullableVec), "(1, 2, 3)", new Vec(1, 2, 3) };
            yield return new object?[] { nameof(Methods.OfVecs), new List<string> { "(1, 2, 3)" }, new[] { new Vec(1, 2, 3) } };
            yield return new object?[] { nameof(Methods.OfVecList), new[] { new[] { 1f, 2f, 3f } }, new List<Vec> { new Vec(1, 2, 3) } };
            yield return new object?[] { nameof(Methods.OfInt), "42", 42 };
            yield return new object?[] { nameof(Methods.OfInt), 42L, 42 };
            yield return new object?[] { nameof(Methods.OfNullableInt), "42", 42 };
            yield return new object?[] { nameof(Methods.OfLong), 42, 42L };
            yield return new object?[] { nameof(Methods.OfDouble), "1.5", 1.5 };
            yield return new object?[] { nameof(Methods.OfDouble), 1.5f, 1.5 };
            yield return new object?[] { nameof(Methods.OfBool), "true", true };
            yield return new object?[] { nameof(Methods.OfNullableBool), "False", false };
            yield return new object?[] { nameof(Methods.OfEnum), "on", Mode.On };
            yield return new object?[] { nameof(Methods.OfEnum), 1, Mode.On };
            yield return new object?[] { nameof(Methods.OfNullableEnum), "On", Mode.On };
            yield return new object?[] { nameof(Methods.OfGuid), guid.ToString(), guid };
            yield return new object?[] { nameof(Methods.OfNullableGuid), guid.ToString(), guid };
            yield return new object?[] { nameof(Methods.OfTimeSpan), "01:02:03", new TimeSpan(1, 2, 3) };
            yield return new object?[] { nameof(Methods.OfUri), "https://ai-game.dev/", new Uri("https://ai-game.dev/") };
            yield return new object?[] { nameof(Methods.OfInts), "[1,2]", new[] { 1, 2 } };
            yield return new object?[] { nameof(Methods.OfInts), new List<long> { 1, 2 }, new[] { 1, 2 } };
        }

        [Theory]
        [MemberData(nameof(RawValues))]
        public async Task RawValue_IsConvertedThroughTheReflectorsJson(string method, object? value, object? expected)
            => Assert.Equal(expected, await Call(method, value));

        [Fact]
        public async Task RawValue_OfTheParameterType_IsPassedAsIs()
        {
            var poco = new Poco { A = 1 };
            Assert.Same(poco, await Call(nameof(Methods.OfPoco), poco));
            Assert.Same(poco, await Call(nameof(Methods.OfObject), poco));
            Assert.Equal("[1]", await Call(nameof(Methods.OfString), "[1]"));
            Assert.Equal("[1]", await Call(nameof(Methods.OfObject), "[1]"));
            Assert.Equal(new Vec(1, 2, 3), await Call(nameof(Methods.OfNullableVec), new Vec(1, 2, 3)));
        }

        [Theory]
        [InlineData(nameof(Methods.OfNullableInt))]
        [InlineData(nameof(Methods.OfNullableEnum))]
        [InlineData(nameof(Methods.OfNullableVec))]
        [InlineData(nameof(Methods.OfNullableString))]
        [InlineData(nameof(Methods.OfPoco))]
        public async Task RawNull_IsNullWhereTheTypeAllowsIt(string method)
            => Assert.Null(await Call(method, null));

        [Theory]
        [InlineData(nameof(Methods.OfInt))]
        [InlineData(nameof(Methods.OfEnum))]
        [InlineData(nameof(Methods.OfVec))]
        [InlineData(nameof(Methods.OfRef))]
        public async Task RawNull_IsRefusedForAValueType(string method)
            => Assert.Contains("type mismatch. Expected '", await Refused(method, null));

        [Fact]
        public async Task RawValue_TheConverterRefuses_ReportsItsError()
        {
            Assert.Equal("Invalid value for parameter 'v': 'red' is not a Vec", await Refused(nameof(Methods.OfVec), "red"));
            Assert.Equal("Invalid value for parameter 'v': a Vec has 3 numbers", await Refused(nameof(Methods.OfVec), new[] { 1f }));
            Assert.Contains("'abc'", await Refused(nameof(Methods.OfInt), "abc"));
            Assert.Contains("Valid values are: Off, On", await Refused(nameof(Methods.OfEnum), "Sideways"));
            Assert.Contains("Valid values are: Off, On", await Refused(nameof(Methods.OfEnum), 5));
        }

        [Fact]
        public async Task RawValue_ThatCannotBecomeJson_IsATypeMismatch()
            => Assert.Contains("type mismatch. Expected '", await Refused(nameof(Methods.OfVec), new[] { float.NaN }));

        [Fact]
        public async Task RawObject_OfAnotherClass_IsATypeMismatch()
        {
            // JSON would give it: {"A":1} reads as a Poco
            Assert.Contains("type mismatch. Expected '", await Refused(nameof(Methods.OfPoco), new OtherPoco()));
            Assert.Contains("type mismatch. Expected '", await Refused(nameof(Methods.OfString), new OtherPoco()));
        }

        [Fact]
        public async Task RawJson_IsConverted()
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse("{\"x\":1,\"y\":2,\"z\":3}")!;
            Assert.Equal(new Vec(1, 2, 3), await Call(nameof(Methods.OfVec), node));
            Assert.Equal(new Vec(1, 2, 3), await Call(nameof(Methods.OfVec), JsonDocument.Parse(node.ToJsonString())));
            Assert.Equal(5, await Call(nameof(Methods.OfInt), System.Text.Json.Nodes.JsonValue.Create(5)));
            Assert.Equal(1, Assert.IsType<Poco>(await Wrap(nameof(Methods.OfPoco)).Invoke(new Dictionary<string, int> { ["A"] = 1 })).A);
        }

        #endregion

        #region Refused JSON

        [Theory]
        [InlineData(nameof(Methods.OfVec), "{\"q\":1}", "a Vec has no member 'q'")]
        [InlineData(nameof(Methods.OfVec), "\"{\\\"q\\\":1}\"", "a Vec has no member 'q'")]
        [InlineData(nameof(Methods.OfNullableVec), "{\"q\":1}", "a Vec has no member 'q'")]
        // The keys of ReflectorNet's object layer are ordinary words
        [InlineData(nameof(Methods.OfVec), "{\"name\":\"a\",\"x\":1}", "a Vec has no member 'name'")]
        [InlineData(nameof(Methods.OfVec), "{\"typeName\":\"a\",\"x\":1}", "a Vec has no member 'typeName'")]
        [InlineData(nameof(Methods.OfVec), "{\"name\":\"a\"}", "a Vec has no member 'name'")]
        [InlineData(nameof(Methods.OfVec), "{\"typeName\":\"\"}", "a Vec has no member 'typeName'")]
        [InlineData(nameof(Methods.OfVec), "{\"typeName\":null}", "a Vec has no member 'typeName'")]
        // Not an object
        [InlineData(nameof(Methods.OfVec), "true", "a Vec cannot be True")]
        [InlineData(nameof(Methods.OfVec), "[1,2]", "a Vec has 3 numbers")]
        [InlineData(nameof(Methods.OfVec), "\"red\"", "'red' is not a Vec")]
        public async Task RefusedJson_ReportsTheConvertersError(string method, string json, string error)
        {
            var message = await Refused(method, Json(json));
            Assert.StartsWith("Invalid value for parameter 'v': ", message);
            Assert.Contains(error, message);
            Assert.DoesNotContain("Second exception", message);
        }

        [Theory]
        [InlineData(nameof(Methods.OfInt), "{}")]
        [InlineData(nameof(Methods.OfThing), "{}")]
        [InlineData(nameof(Methods.OfThing), "{\"q\":1}")]
        public async Task RefusedJsonObject_IsNotTheDefaultValue(string method, string json)
            => Assert.StartsWith("Invalid value for parameter 'v': ", await Refused(method, Json(json)));

        // ReflectorNet's object layer read a refused argument of these shapes as a SerializedMember.
        [Theory]
        [InlineData(nameof(Methods.OfInt), "{\"typeName\":\"System.Int32\",\"value\":5}")]
        [InlineData(nameof(Methods.OfInt), "{\"value\":5}")]
        [InlineData(nameof(Methods.OfInt), "{\"typeName\":\"System.Int32\",\"fields\":[],\"props\":[]}")]
        [InlineData(nameof(Methods.OfVec), "{\"value\":[1,2,3]}")]
        [InlineData(nameof(Methods.OfVec), "\"{\\\"value\\\":[1,2,3]}\"")]
        public async Task SerializedMember_IsNoLongerRead(string method, string json)
        {
            var message = await Refused(method, Json(json));
            Assert.StartsWith("Invalid value for parameter 'v': ", message);
            Assert.DoesNotContain("Second exception", message);
        }

        #endregion

        #region The owner's decision: what is missing stays zero / default

        [Fact]
        public async Task IncompleteVector_KeepsZeros()
            => Assert.Equal(new Vec(1, 2, 0), await Call(nameof(Methods.OfVec), Json("{\"x\":1,\"y\":2}")));

        [Fact]
        public async Task OmittedNamedArgument_KeepsTheDefault()
        {
            var none = new Dictionary<string, object?>();
            Assert.Equal(new Vec(), await Wrap(nameof(Methods.OfVec)).InvokeDict(none));
            Assert.Equal(0, await Wrap(nameof(Methods.OfInt)).InvokeDict(none));
            Assert.Equal(7, await Wrap(nameof(Methods.OfDefault)).InvokeDict(none));
        }

        #endregion
    }
}
