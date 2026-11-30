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
using System.Numerics;
using System.Text.Json;
using Xunit;

namespace com.IvanMurzak.ReflectorNet.Tests.JsonConverterTests
{
    /// <summary>JSON is the same on every machine: the current culture (decimal comma, other minus sign, other calendar) has no say.</summary>
    public class CultureTests
    {
        public enum Level { Low = 1, High = 2 }

        static readonly (string Json, object Value)[] Values =
        {
            ("-1.5", (Half)(-1.5f)), ("-1.5", -1.5f), ("-1.5", -1.5), ("-1.5", -1.5m),
            ("-5", (sbyte)-5), ("-5", (short)-5), ("-5", -5), ("-5", -5L), ("5", (byte)5), ("5", (ushort)5), ("5", 5u), ("5", 5UL),
            ("-5", (IntPtr)(-5)), ("5", (UIntPtr)5),
            ("\"-123456789012345678901234567890\"", -BigInteger.Parse("123456789012345678901234567890", CultureInfo.InvariantCulture)),
            ("\"2026-03-04\"", new DateOnly(2026, 3, 4)),
            ("\"13:14:15.0000000\"", new TimeOnly(13, 14, 15)),
            ("\"2026-03-04T13:14:15.0000000Z\"", new DateTime(2026, 3, 4, 13, 14, 15, DateTimeKind.Utc)),
            ("\"2026-03-04T13:14:15.0000000-03:00\"", new DateTimeOffset(2026, 3, 4, 13, 14, 15, TimeSpan.FromHours(-3))),
            ("\"-1.02:03:04.5000000\"", -new TimeSpan(1, 2, 3, 4, 500)),
            ("\"High\"", Level.High),
        };

        // Real cultures, and one whose every sign differs even where the machine has no culture data.
        public static IEnumerable<object[]> Cultures => new[] { "de-DE", "tr-TR", "fa-IR", "ar-SA", "fi-FI", "sv-SE", "odd" }.Select(x => new object[] { x });

        static CultureInfo Culture(string name)
        {
            try
            {
                if (name != "odd")
                    return CultureInfo.GetCultureInfo(name);
            }
            catch (CultureNotFoundException)
            {
                // globalization-invariant mode
            }

            var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NegativeSign = "~";
            culture.NumberFormat.NumberDecimalSeparator = ",";
            culture.NumberFormat.NumberGroupSeparator = ".";
            culture.DateTimeFormat.DateSeparator = "_";
            culture.DateTimeFormat.TimeSeparator = "_";
            culture.DateTimeFormat.Calendar = new GregorianCalendar();
            return culture;
        }

        static T In<T>(string culture, Func<T> action)
        {
            var before = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = Culture(culture);
            try { return action(); }
            finally { CultureInfo.CurrentCulture = before; }
        }

        [Theory]
        [MemberData(nameof(Cultures))]
        public void AValue_IsWrittenAndReadTheSame(string culture)
        {
            var json = new Reflector().JsonSerializer;
            foreach (var (expected, value) in Values)
            {
                Assert.Equal(expected, In(culture, () => json.Serialize(value, value.GetType())));
                Assert.Equal(value, In(culture, () => json.Deserialize(expected, value.GetType())));

                var text = expected.StartsWith('"') ? expected : $"\"{expected}\"";
                Assert.Equal(value, In(culture, () => json.Deserialize(text, value.GetType())));
            }
        }

        [Theory]
        [MemberData(nameof(Cultures))]
        public void AnEnumValueWithoutName_IsItsNumber(string culture)
        {
            var json = new Reflector().JsonSerializer;
            Assert.Equal("\"-1\"", In(culture, () => json.Serialize((Level)(-1))));
            Assert.Equal("\"7\"", In(culture, () => json.Serialize((Level)7)));
        }

        [Theory]
        [MemberData(nameof(Cultures))]
        public void ABigIntegerAsANumber_IsReadTheSame(string culture)
            => Assert.Equal(new BigInteger(-5), In(culture, () => new Reflector().JsonSerializer.Deserialize<BigInteger>("-5")));

        [Theory]
        [MemberData(nameof(Cultures))]
        public void AnError_IsTheSame(string culture)
        {
            var json = new Reflector().JsonSerializer;
            foreach (var type in new[] { typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong) })
            {
                var error = In(culture, () => Assert.Throws<JsonException>(() => json.Deserialize("-1.5", type)).Message);
                Assert.StartsWith("Value -1.5 is out of range for", error);
            }
        }

        [Theory]
        [MemberData(nameof(Cultures))]
        public void TheTestedCultures_AreNotTheInvariantOne(string culture)
        {
            var text = In(culture, () => (-1.5).ToString() + "i".ToUpper() + new DateTime(2026, 3, 4, 1, 2, 3).ToString("yyyy HH:mm"));
            Assert.NotEqual("-1.5I2026 01:02", text);
        }

        [Theory]
        [MemberData(nameof(Cultures))]
        public void AnEnumError_IsTheSame(string culture)
            => Assert.StartsWith("Value '-5' is not defined", In(culture, () => Assert.Throws<JsonException>(() => new Reflector().JsonSerializer.Deserialize<Level>("-5")).Message));

        [Fact]
        public void HalfText_ReadsAsBefore()
        {
            var json = new Reflector().JsonSerializer;
            Assert.Equal((Half)1.5, json.Deserialize<Half>("\" 1.5 \""));
            Assert.Equal((Half)150, json.Deserialize<Half>("\"1.5e2\""));
            Assert.Equal((Half)1500, json.Deserialize<Half>("\"1,500\""));
        }
    }
}
