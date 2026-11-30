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

        static void IsTextOf(float value)
        {
            var text = RoundTripNumber.Text(value);
            Assert.Equal(value, float.Parse(text, CultureInfo.InvariantCulture));
            Assert.Equal(JsonSerializer.Serialize(value), text);
        }

        static void IsTextOf(double value)
        {
            var text = RoundTripNumber.Text(value);
            Assert.Equal(value, double.Parse(text, CultureInfo.InvariantCulture));
            var dotNet = JsonSerializer.Serialize(value);
            if (value.Equals(double.Parse(dotNet, CultureInfo.InvariantCulture))) // .NET 9 writes 2^-25 as another number
                Assert.Equal(dotNet, text);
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
                    IsTextOf(single);
                var number = BitConverter.ToDouble(bytes, 0);
                if (!double.IsNaN(number) && !double.IsInfinity(number))
                    IsTextOf(number);
                var near = (float)Math.Round((random.NextDouble() - 0.5) * Math.Pow(10, random.Next(12)), random.Next(8));
                IsTextOf(near);
            }
            for (var exponent = 0; exponent < 255; exponent++)
                foreach (var bits in new[] { 0, 1, 0x7FFFFF })
                    if ((exponent | bits) != 0)
                        IsTextOf(Float(exponent << 23 | bits));
            for (var exponent = 0L; exponent < 2047; exponent++)
                foreach (var bits in new[] { 0, 1, 0xFFFFFFFFFFFFF })
                    if ((exponent | bits) != 0)
                        IsTextOf(BitConverter.Int64BitsToDouble(exponent << 52 | bits));
        }

        [Theory]
        [InlineData("3.4028236E+38")]
        [InlineData("-1e39")]
        public void BeyondTheLargestFloatIsRefused(string json)
            => Assert.Contains("is out of range for", Assert.ThrowsAny<Exception>(() => Json.Deserialize<float>(json)).Message);

        // What a runtime without exact formatting writes with: the layout is that of any number.
        [Theory]
        [InlineData(false), InlineData(true)]
        public void NumbersAreLaidOutAsOthers(bool indented)
        {
            string Written(Action<Utf8JsonWriter, double> write)
            {
                using var stream = new System.IO.MemoryStream();
                using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = indented }))
                {
                    writer.WriteStartObject();
                    writer.WritePropertyName("a");
                    write(writer, 1.5);
                    writer.WriteStartArray("b");
                    write(writer, -0d);
                    write(writer, 1e-5);
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                return System.Text.Encoding.UTF8.GetString(stream.ToArray());
            }
            var expected = Written((writer, value) => writer.WriteNumberValue(value));
            Assert.Equal(expected, Written((writer, value) => RoundTripNumber.WriteText(writer, RoundTripNumber.Text(value))));
            Assert.Equal(expected, Written(RoundTripNumber.Write));
        }

        [Fact]
        public void TheSignOfZeroIsKept()
        {
            Assert.True(float.IsNegative(Json.Deserialize<float>("-0.0")));
            Assert.True(double.IsNegative(Json.Deserialize<double>("\"-0\"")));
            Assert.False(double.IsNegative(Json.Deserialize<double>("0")));
            var complex = Json.Deserialize<System.Numerics.Complex>(Json.Serialize(new System.Numerics.Complex(-0d, 0.1)));
            Assert.True(double.IsNegative(complex.Real));
            Assert.Equal(0.1, complex.Imaginary);
        }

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
