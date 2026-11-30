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

namespace com.IvanMurzak.ReflectorNet.Json
{
    /// <summary>
    /// A float or double as the shortest JSON number that reads back as the same value, the same text on every runtime. System.Text.Json
    /// for .NET Standard (Unity's Mono and IL2CPP) writes 17 or 9 digits (1.23456f as 1.23456001) and loses the sign of -0.
    /// </summary>
    internal static class RoundTripNumber
    {
        public static void Write(Utf8JsonWriter writer, float value)
        {
#if !NET
            if (!float.IsNaN(value) && !float.IsInfinity(value))
            {
                writer.WriteRawValue(Text(value), skipInputValidation: true);
                return;
            }
#endif
            writer.WriteNumberValue(value); // refuses what is no number
        }

        public static void Write(Utf8JsonWriter writer, double value)
        {
#if !NET
            if (!double.IsNaN(value) && !double.IsInfinity(value))
            {
                writer.WriteRawValue(Text(value), skipInputValidation: true);
                return;
            }
#endif
            writer.WriteNumberValue(value);
        }

        /// <summary>The text .NET has for a finite value, made with what every runtime formats and parses right.</summary>
        internal static string Text(float value)
        {
            if (value == 0)
                return float.IsNegative(value) ? "-0" : "0";

            var isPowerOfTwo = (BitConverter.SingleToInt32Bits(value) & 0x7FFFFF) == 0;
            // Every number of 6 digits is told apart by a float, except among those below the normal ones.
            for (var digits = Math.Abs(value) < 1.17549435E-38f ? 1 : 6; digits < 9; digits++)
            {
                var text = value.ToString("E" + (digits - 1), CultureInfo.InvariantCulture);
                if (Is(text, value))
                    return Plain(text, 9);
                if (isPowerOfTwo && Is(text = Next(text), value))
                    return Plain(text, 9);
            }
            return Plain(value.ToString("E8", CultureInfo.InvariantCulture), 9);
        }

        internal static string Text(double value)
        {
            if (value == 0)
                return double.IsNegative(value) ? "-0" : "0";

            var isPowerOfTwo = (BitConverter.DoubleToInt64Bits(value) & 0xFFFFFFFFFFFFF) == 0;
            for (var digits = Math.Abs(value) < 2.2250738585072014E-308 ? 1 : 15; digits < 17; digits++)
            {
                var text = value.ToString("E" + (digits - 1), CultureInfo.InvariantCulture);
                if (Is(text, value))
                    return Plain(text, 17);
                if (isPowerOfTwo && Is(text = Next(text), value))
                    return Plain(text, 17);
            }
            return Plain(value.ToString("E16", CultureInfo.InvariantCulture), 17);
        }

        static bool Is(string text, float value) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var back) && back == value;

        static bool Is(string text, double value) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var back) && back == value;

        /// <summary>The next decimal of as many digits, further from 0: what reads back as a power of two reaches further up than down, so the nearest decimal may not.</summary>
        static string Next(string scientific)
        {
            var e = scientific.IndexOf('E');
            var sign = scientific[0] == '-' ? "-" : string.Empty;
            var digits = scientific.Substring(sign.Length, e - sign.Length).Replace(".", string.Empty);
            var next = (long.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture);
            var exponent = int.Parse(scientific.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) + next.Length - digits.Length;
            return sign + next[0] + "." + next.Substring(1) + "0E" + exponent.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>"-1.234500E+003" as .NET writes the number: "-1234.5", with an exponent below 0.0001 and above <paramref name="maxDigits"/> digits.</summary>
        static string Plain(string scientific, int maxDigits)
        {
            var e = scientific.IndexOf('E');
            var sign = scientific[0] == '-' ? "-" : string.Empty;
            var digits = scientific.Substring(sign.Length, e - sign.Length).Replace(".", string.Empty).TrimEnd('0');
            var exponent = int.Parse(scientific.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

            if (exponent < -4 || exponent >= maxDigits)
                return sign + digits[0] + (digits.Length > 1 ? "." + digits.Substring(1) : string.Empty)
                    + (exponent < 0 ? "E-" : "E+") + Math.Abs(exponent).ToString("00", CultureInfo.InvariantCulture);
            if (exponent < 0)
                return sign + "0." + new string('0', -exponent - 1) + digits;
            if (digits.Length <= exponent + 1)
                return sign + digits.PadRight(exponent + 1, '0');
            return sign + digits.Substring(0, exponent + 1) + "." + digits.Substring(exponent + 1);
        }
    }
}
