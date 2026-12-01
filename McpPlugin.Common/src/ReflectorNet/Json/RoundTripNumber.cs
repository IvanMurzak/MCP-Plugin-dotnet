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
    /// A float or double as the shortest JSON number that reads back as the same value, -0 included. System.Text.Json for .NET Standard
    /// (Unity's Mono and IL2CPP) writes 17 or 9 digits (1.23456f as 1.23456001) and loses the sign of -0.
    /// </summary>
    internal static class RoundTripNumber
    {
        public static void Write(Utf8JsonWriter writer, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture)); // JSON has no number for it; read back from that text
            else
#if NET
                writer.WriteNumberValue(value);
#else
                WriteText(writer, Text(value));
#endif
        }

        public static void Write(Utf8JsonWriter writer, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
            else
#if NET
                writer.WriteNumberValue(value);
#else
                WriteText(writer, Text(value));
#endif
        }

        internal static void WriteText(Utf8JsonWriter writer, string number)
        {
            if (!writer.Options.Indented)
            {
                writer.WriteRawValue(number, skipInputValidation: true);
                return;
            }
            // Raw JSON gets no line of its own; an element is written with the text it has.
            using var json = JsonDocument.Parse(number);
            json.RootElement.WriteTo(writer);
        }

        /// <summary>The number the reader is at; a .NET Standard parser reads -0 as 0.</summary>
        public static double ReadDouble(ref Utf8JsonReader reader)
        {
            var value = reader.GetDouble();
            return value == 0 && IsNegative(ref reader) ? -0d : value;
        }

        /// <summary>The number the reader is at, as a float: 3.4028235E+38, the shortest text of the largest float, is more than it as a double.</summary>
        public static float ReadSingle(ref Utf8JsonReader reader)
        {
            var value = reader.TryGetSingle(out var single) ? single : (float)reader.GetDouble();
            return value == 0 && IsNegative(ref reader) ? -0f : value;
        }

        static bool IsNegative(ref Utf8JsonReader reader)
            => (reader.HasValueSequence ? reader.ValueSequence.First.Span[0] : reader.ValueSpan[0]) == (byte)'-';

        public static bool IsNegative(string text) => text.TrimStart().StartsWith("-", StringComparison.Ordinal);

        /// <summary>A finite value as .NET writes it.</summary>
        internal static string Text(float value)
        {
            if (value == 0)
                return float.IsNegative(value) ? "-0" : "0";

            // As a double, which a runtime without exact formatting gives 15 digits of, a float 7.
            return Shortest(value, Math.Abs(value) < 1.17549435E-38f ? 1 : 6, 9, (BitConverter.SingleToInt32Bits(value) & 0x7FFFFF) == 0,
                text => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var back) && back == value);
        }

        internal static string Text(double value)
        {
            if (value == 0)
                return double.IsNegative(value) ? "-0" : "0";

            return Shortest(value, Math.Abs(value) < 2.2250738585072014E-308 ? 1 : 15, 17, (BitConverter.DoubleToInt64Bits(value) & 0xFFFFFFFFFFFFF) == 0,
                text => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var back) && back == value);
        }

        /// <param name="min">Every number of so many digits has a value of its own (not below the normal numbers).</param>
        /// <param name="max">So many digits always tell the value.</param>
        static string Shortest(double value, int min, int max, bool isPowerOfTwo, Func<string, bool> isValue)
        {
            for (var digits = min; digits < max; digits++)
            {
                var text = value.ToString("E" + (digits - 1), CultureInfo.InvariantCulture);
                if (isValue(text) || (isPowerOfTwo && isValue(text = Next(text))))
                    return Plain(text, max);
            }
            return Plain(value.ToString("E" + (max - 1), CultureInfo.InvariantCulture), max);
        }

        static void Split(string scientific, out string sign, out string digits, out int exponent)
        {
            var e = scientific.IndexOf('E');
            sign = scientific[0] == '-' ? "-" : string.Empty;
            digits = scientific.Substring(sign.Length, e - sign.Length).Replace(".", string.Empty);
            exponent = int.Parse(scientific.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }

        /// <summary>The next decimal of as many digits, further from 0: what reads back as a power of two reaches further up than down, so the nearest decimal may not.</summary>
        static string Next(string scientific)
        {
            Split(scientific, out var sign, out var digits, out var exponent);
            var next = (long.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture);
            return sign + next[0] + "." + next.Substring(1) + "0E" + (exponent + next.Length - digits.Length).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>"-1.234500E+003" as .NET writes the number: "-1234.5", with an exponent below 0.0001 and above <paramref name="maxDigits"/> digits.</summary>
        static string Plain(string scientific, int maxDigits)
        {
            Split(scientific, out var sign, out var digits, out var exponent);
            digits = digits.TrimEnd('0');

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
