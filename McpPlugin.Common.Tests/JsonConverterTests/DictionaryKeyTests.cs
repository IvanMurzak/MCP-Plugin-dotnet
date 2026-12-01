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
using System.Text.Json;
using System.Text.Json.Serialization;
using com.IvanMurzak.ReflectorNet.Json;
using JsonSerializer = System.Text.Json.JsonSerializer;
using Xunit;
using Xunit.Abstractions;

namespace com.IvanMurzak.ReflectorNet.Tests.JsonConverterTests
{
    /// <summary>Numbers, enums, dates … as the keys of a JSON object, and that a value which is written is read.</summary>
    public class DictionaryKeyTests : BaseTest
    {
        public DictionaryKeyTests(ITestOutputHelper output) : base(output) { }

        [Flags] public enum Flags { A = 1, B = 2, C = 4 }
        public enum Small : byte { None, One }
        public enum Huge : ulong { Zero, Max = ulong.MaxValue }
        [Flags] public enum HugeFlags : ulong { Low = 1, High = 1ul << 63 }

        static readonly Guid Id = new Guid("11111111-2222-3333-4444-555555555555");

        public static IEnumerable<object[]> Keys()
        {
            var values = new List<object>
            {
                (byte)1, (sbyte)-1, (short)-2, (ushort)2, -3, 3u, long.MinValue, ulong.MaxValue, 1.5f, -0.25d, 1.25m, true, 'x', (IntPtr)5, (UIntPtr)5,
                DayOfWeek.Monday, Flags.A | Flags.B, Small.One, Huge.Max, Id, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc),
                new DateTimeOffset(2020, 1, 2, 3, 4, 5, TimeSpan.FromHours(2)), new TimeSpan(1, 2, 3), new Version(1, 2), new Uri("http://a/b"),
#if NET
                (Half)1.5f,
#endif
            };
            foreach (var value in values) yield return new[] { value };
        }

        // The object converter of System.Text.Json asks for the converter of the key's type, this one, until the stack ends.
        [Theory, MemberData(nameof(Keys))]
        public void AKey_IsWrittenAndRead(object key)
        {
            typeof(DictionaryKeyTests).GetMethod(nameof(RoundTrip))!.MakeGenericMethod(key.GetType()).Invoke(null, new[] { key });
        }

        public static void RoundTrip<T>(T key) where T : notnull
        {
            var options = new Reflector().JsonSerializerOptions;
            var json = JsonSerializer.Serialize(new Dictionary<T, string> { [key] = "v" }, options);
            var back = JsonSerializer.Deserialize<Dictionary<T, string>>(json, options)!;
            Assert.True(back.ContainsKey(key), json);
            Assert.Contains("\"v\"", JsonSerializer.Serialize(new Dictionary<object, string> { [key] = "v" }, options));
        }

        // .NET 11 asks a converter over object for no key; that runtime runs what was built for net8.0 too.
        [Theory, MemberData(nameof(Keys))]
        public void TheConverterOfAKey_IsOneOfItsType(object key)
        {
            var type = key.GetType();
            var options = new Reflector().JsonSerializerOptions;
            Assert.IsAssignableFrom(typeof(JsonConverter<>).MakeGenericType(type), options.GetConverter(type));
            if (!type.IsValueType) return;
            var nullable = typeof(Nullable<>).MakeGenericType(type);
            Assert.IsAssignableFrom(typeof(JsonConverter<>).MakeGenericType(nullable), options.GetConverter(nullable));
        }

        public record Count(int V);

        [Fact]
        public void WhatIsSaidOfNull_IsOfTheValuesType()
        {
            var refusal = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Count>("{\"V\":null}", new Reflector().JsonSerializerOptions));
            Assert.Contains("could not be converted to System.Int32", refusal.Message);
            Assert.IsType<EnumJsonConverter>(new Reflector().JsonSerializer.GetJsonConverter(typeof(DayOfWeek)));
        }

        [Fact]
        public void ANullableKey_IsWrittenAndRead()
        {
            var options = new JsonSerializerOptions(new Reflector().JsonSerializerOptions) { WriteIndented = false };
            Assert.Equal("{\"Monday\":1}", JsonSerializer.Serialize(new Dictionary<DayOfWeek?, int> { [DayOfWeek.Monday] = 1 }, options));
            Assert.Equal(1, JsonSerializer.Deserialize<Dictionary<DayOfWeek?, int>>("{\"monday\":1}", options)![DayOfWeek.Monday]);
            Assert.Equal(1, JsonSerializer.Deserialize<Dictionary<IntPtr?, int>>("{\"5\":1}", options)![(IntPtr)5]);
            Assert.Equal("{\"5\":1}", JsonSerializer.Serialize(new Dictionary<int?, int> { [5] = 1 }, options));
        }

        [Fact]
        public void KeysAreTheInvariantText()
        {
            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                var options = new JsonSerializerOptions(new Reflector().JsonSerializerOptions) { WriteIndented = false };
                Assert.Equal("{\"1.5\":1}", JsonSerializer.Serialize(new Dictionary<double, int> { [1.5] = 1 }, options));
                Assert.Equal("{\"true\":1}", JsonSerializer.Serialize(new Dictionary<bool, int> { [true] = 1 }, options));
                Assert.Equal("{\"A, B\":1}", JsonSerializer.Serialize(new Dictionary<Flags, int> { [Flags.A | Flags.B] = 1 }, options));
            }
            finally { CultureInfo.CurrentCulture = culture; }
        }

        [Fact]
        public void AKeyThatIsNoValue_IsRefused()
        {
            var options = new Reflector().JsonSerializerOptions;
            Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<Dictionary<int, string>>("{\"a\":\"v\"}", options));
            Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<Dictionary<DayOfWeek, string>>("{\"Someday\":\"v\"}", options));
        }

        [Theory]
        [InlineData("\"A, B\"", Flags.A | Flags.B)]
        [InlineData("\"a,b\"", Flags.A | Flags.B)]
        [InlineData("\"3\"", Flags.A | Flags.B)]
        [InlineData("3", Flags.A | Flags.B)]
        [InlineData("3.0", Flags.A | Flags.B)]
        [InlineData("1e0", Flags.A)]
        [InlineData("18446744073709551615", Huge.Max)]
        [InlineData("9223372036854775809", HugeFlags.Low | HugeFlags.High)]
        [InlineData("\"Low, High\"", HugeFlags.Low | HugeFlags.High)]
        public void EnumsAreReadAsTheyAreWritten(string json, object expected)
        {
            Assert.Equal(expected, JsonSerializer.Deserialize(json, expected.GetType(), new Reflector().JsonSerializerOptions));
        }

        [Theory]
        [InlineData("8", typeof(Flags))]
        [InlineData("\"8\"", typeof(Flags))]
        [InlineData("\"A, D\"", typeof(Flags))]
        [InlineData("1.5", typeof(Flags))]
        [InlineData("300", typeof(Small))]
        [InlineData("-1", typeof(Small))]
        [InlineData("\"300\"", typeof(Small))]
        [InlineData("-1", typeof(Huge))]
        [InlineData("1e30", typeof(Huge))]
        public void WhatIsNoValueOfAnEnum_NamesItsValues(string json, Type type)
        {
            var refusal = Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize(json, type, new Reflector().JsonSerializerOptions));
            Assert.Contains(Enum.GetNames(type)[0], refusal.Message);
        }

        [Theory]
        [InlineData(double.NaN, "\"NaN\"")]
        [InlineData(double.PositiveInfinity, "\"Infinity\"")]
        [InlineData(double.NegativeInfinity, "\"-Infinity\"")]
        public void WhatIsNoNumber_IsWrittenAsItIsRead(double value, string expected)
        {
            var options = new Reflector().JsonSerializerOptions;
            Assert.Equal(expected, JsonSerializer.Serialize(value, options));
            Assert.Equal(value, JsonSerializer.Deserialize<double>(expected, options));
            Assert.Equal(expected, JsonSerializer.Serialize((float)value, options));
            Assert.Equal((float)value, JsonSerializer.Deserialize<float>(expected, options));
#if NET
            Assert.Equal(expected, JsonSerializer.Serialize((Half)value, options));
            Assert.Equal((Half)value, JsonSerializer.Deserialize<Half>(expected, options));
#endif
        }

        // A value that another one stands for would be given to the tool without a word.
        [Theory]
        [InlineData("1e400", typeof(double))]
        [InlineData("-1e400", typeof(double))]
        [InlineData("1e39", typeof(float))]
        [InlineData("70000", typeof(char))]
        [InlineData("-1", typeof(char))]
#if NET
        [InlineData("1e6", typeof(Half))]
#endif
        public void WhatIsOutOfRange_IsRefused(string json, Type type)
        {
            Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize(json, type, new Reflector().JsonSerializerOptions));
        }
    }
}
