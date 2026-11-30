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
using System.Globalization;
using System.Text.Json;
using com.IvanMurzak.ReflectorNet.Json;
using Xunit;

namespace com.IvanMurzak.ReflectorNet.Tests.JsonConverterTests
{
    /// <summary>The shortest text that reads back as the same number, on every runtime the one .NET writes.</summary>
    public class RoundTripNumberTests
    {
        static readonly com.IvanMurzak.ReflectorNet.Utils.JsonSerializer Json = new Reflector().JsonSerializer;

        static float Float(int bits) => BitConverter.Int32BitsToSingle(bits);

        [Theory]
        [InlineData(1.23456f, "1.23456")]
        [InlineData(-0f, "-0")]
        [InlineData(0f, "0")]
        [InlineData(float.MaxValue, "3.4028235E+38")]
        [InlineData(float.MinValue, "-3.4028235E+38")]
        [InlineData(float.Epsilon, "1E-45")]
        [InlineData(0.1f, "0.1")]
        [InlineData(100f, "100")]
        [InlineData(1e6f, "1000000")]
        [InlineData(123456789f, "123456790")]
        [InlineData(1e9f, "1E+09")]
        [InlineData(0.00012345f, "0.00012345")]
        [InlineData(-1e-5f, "-1E-05")]
        public void Floats(float value, string text)
        {
            Assert.Equal(text, RoundTripNumber.Text(value));
            Assert.Equal(text, Json.Serialize(value));
            foreach (var json in new[] { text, "\"" + text + "\"" })
            {
                Assert.Equal(BitConverter.SingleToInt32Bits(value), BitConverter.SingleToInt32Bits(Json.Deserialize<float>(json)));
                Assert.Equal(value, Json.Deserialize<float?>(json));
            }
        }

        [Theory]
        [InlineData(1.23456, "1.23456")]
        [InlineData(0.1 + 0.2, "0.30000000000000004")]
        [InlineData(-0d, "-0")]
        [InlineData(double.MaxValue, "1.7976931348623157E+308")]
        [InlineData(double.Epsilon, "5E-324")]
        [InlineData(1e16, "10000000000000000")]
        [InlineData(1e17, "1E+17")]
        public void Doubles(double value, string text)
        {
            Assert.Equal(text, RoundTripNumber.Text(value));
            Assert.Equal(text, Json.Serialize(value));
            Assert.Equal(BitConverter.DoubleToInt64Bits(value), BitConverter.DoubleToInt64Bits(Json.Deserialize<double>(text)));
        }

        [Fact]
        public void AnyNumberIsTheTextOfDotNet()
        {
            var random = new Random(1);
            var bytes = new byte[8];
            for (var i = 0; i < 100_000; i++)
            {
                random.NextBytes(bytes);
                var single = BitConverter.ToSingle(bytes, 0);
                if (!float.IsNaN(single) && !float.IsInfinity(single))
                    Assert.Equal(JsonSerializer.Serialize(single), RoundTripNumber.Text(single));
                var number = BitConverter.ToDouble(bytes, 0);
                if (!double.IsNaN(number) && !double.IsInfinity(number))
                    Assert.Equal(JsonSerializer.Serialize(number), RoundTripNumber.Text(number));
                var near = (float)Math.Round((random.NextDouble() - 0.5) * Math.Pow(10, random.Next(12)), random.Next(8));
                Assert.Equal(JsonSerializer.Serialize(near), RoundTripNumber.Text(near));
            }
            for (var exponent = 0; exponent < 255; exponent++)
                foreach (var bits in new[] { 0, 1, 0x7FFFFF })
                    if ((exponent | bits) != 0)
                        Assert.Equal(JsonSerializer.Serialize(Float(exponent << 23 | bits)), RoundTripNumber.Text(Float(exponent << 23 | bits)));
            for (var exponent = 0L; exponent < 2047; exponent++)
                foreach (var bits in new[] { 0, 1, 0xFFFFFFFFFFFFF })
                    if ((exponent | bits) != 0)
                        Assert.Equal(JsonSerializer.Serialize(BitConverter.Int64BitsToDouble(exponent << 52 | bits)), RoundTripNumber.Text(BitConverter.Int64BitsToDouble(exponent << 52 | bits)));
        }

        [Theory]
        [InlineData("3.4028236E+38")]
        [InlineData("-1e39")]
        public void BeyondTheLargestFloatIsRefused(string json)
            => Assert.Contains("is out of range for", Assert.ThrowsAny<Exception>(() => Json.Deserialize<float>(json)).Message);

        [Fact]
        public void TextOfNoCulture()
        {
            var before = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("sv-SE"); // "−" and ","
                Assert.Equal("-1.5E-05", RoundTripNumber.Text(-1.5e-5f));
                Assert.Equal("-1.5", RoundTripNumber.Text(-1.5));
            }
            finally { CultureInfo.CurrentCulture = before; }
        }
    }
}
