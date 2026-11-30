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
using System.Text.Json;
using Xunit;

namespace com.IvanMurzak.ReflectorNet.Tests.JsonConverterTests
{
    /// <summary>A 64-bit integer is exact in every form of JSON number and as text: a double holds only 53 bits.</summary>
    public class ExactInt64Tests
    {
        static readonly com.IvanMurzak.ReflectorNet.Utils.JsonSerializer Json = new Reflector().JsonSerializer;

        [Theory]
        [InlineData("9007199254740993", 9007199254740993L)] // 2^53 + 1
        [InlineData("-9007199254740993", -9007199254740993L)]
        [InlineData("9223372036854775807", long.MaxValue)]
        [InlineData("-9223372036854775808", long.MinValue)]
        [InlineData("\"9007199254740993\"", 9007199254740993L)]
        [InlineData("\"9223372036854775807\"", long.MaxValue)]
        [InlineData("\"-9223372036854775808\"", long.MinValue)]
        [InlineData("9007199254740993.0", 9007199254740993L)]
        [InlineData("900719925474099.3e1", 9007199254740993L)]
        [InlineData("9223372036854775807.0", long.MaxValue)]
        [InlineData("922337203685477580.7e1", long.MaxValue)]
        [InlineData("1e18", 1000000000000000000L)]
        [InlineData("5.0", 5L)]
        [InlineData("5e0", 5L)]
        [InlineData("500E-2", 5L)]
        [InlineData("-0", 0L)]
        [InlineData("-0.0", 0L)]
        [InlineData("0e500", 0L)]
        [InlineData("5.000000000000000000000000000000000000000001", 5L)] // as the double, and as before
        public void Int64_IsExact(string json, long expected)
        {
            Assert.Equal(expected, Json.Deserialize<long>(json));
            Assert.Equal(expected, Json.Deserialize<long?>(json));
        }

        [Theory]
        [InlineData("9007199254740993", 9007199254740993UL)]
        [InlineData("18446744073709551615", ulong.MaxValue)]
        [InlineData("\"18446744073709551615\"", ulong.MaxValue)]
        [InlineData("9007199254740993.0", 9007199254740993UL)]
        [InlineData("18446744073709551615.0", ulong.MaxValue)]
        [InlineData("1844674407370955161.5e1", ulong.MaxValue)]
        [InlineData("1e19", 10000000000000000000UL)]
        [InlineData("5.0", 5UL)]
        [InlineData("-0", 0UL)]
        [InlineData("-0.0", 0UL)]
        public void UInt64_IsExact(string json, ulong expected)
        {
            Assert.Equal(expected, Json.Deserialize<ulong>(json));
            Assert.Equal(expected, Json.Deserialize<ulong?>(json));
        }

        [Theory]
        [InlineData("9223372036854775808", "9223372036854775808")] // became long.MaxValue
        [InlineData("-9223372036854775809", "-9223372036854775809")] // became long.MinValue
        [InlineData("9223372036854775807.5", "9223372036854775807.5")]
        [InlineData("9007199254740993.5", "9007199254740993.5")] // became 9007199254740994
        [InlineData("1.5", "1.5")]
        [InlineData("1e29", "1E+29")]
        [InlineData("-1e300", "-1E+300")]
        public void Int64_OutOfRangeOrNotWhole_IsAnError(string json, string value)
            => Assert.Equal($"Value {value} is out of range for System.Int64.", Message<long>(json));

        [Theory]
        [InlineData("18446744073709551616", "18446744073709551616")]
        [InlineData("-1", "-1")]
        [InlineData("0.5", "0.5")]
        [InlineData("1e29", "1E+29")]
        public void UInt64_OutOfRangeOrNotWhole_IsAnError(string json, string value)
            => Assert.Equal($"Value {value} is out of range for System.UInt64.", Message<ulong>(json));

        [Theory]
        [InlineData("1e-40")] // a decimal makes it 0
        [InlineData("0.00000000000000000000000000000000000001")]
        public void AFractionBeyondDecimal_IsStillNotWhole(string json)
        {
            Message<long>(json);
            Message<ulong>(json);
        }

        [Theory]
        [InlineData("\"5.0\"")]
        [InlineData("\"1e3\"")]
        [InlineData("\"9223372036854775808\"")]
        public void TextThatIsNoInteger_IsStillAnError(string json) => Assert.Contains("Unable to convert", Message<long>(json));

        [Theory]
        [InlineData(long.MaxValue)]
        [InlineData(long.MinValue)]
        [InlineData(9007199254740993L)]
        public void WhatIsWritten_IsReadBack(long value) => Assert.Equal(value, Json.Deserialize<long>(Json.Serialize(value)));

        static string Message<T>(string json) => Assert.Throws<JsonException>(() => Json.Deserialize<T>(json)).Message;
    }
}
