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
using System.Text.Json.Serialization;

namespace com.IvanMurzak.ReflectorNet.Json
{
    /// <summary>
    /// JsonConverter that handles conversion from JSON string and number values to ulong (UInt64) types.
    /// Supports nullable ulong types and provides comprehensive range validation.
    /// </summary>
    public class UInt64JsonConverter : JsonConverter<object>
    {
        public override bool CanConvert(Type typeToConvert)
        {
            var underlyingType = Nullable.GetUnderlyingType(typeToConvert) ?? typeToConvert;
            return underlyingType == typeof(ulong);
        }

        public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            // Handle null values for nullable types
            if (reader.TokenType == JsonTokenType.Null)
            {
                if (Nullable.GetUnderlyingType(typeToConvert) != null)
                    return null;

                throw new JsonException($"Cannot convert null to non-nullable type '{typeToConvert.GetTypeId()}'.");
            }

            // Handle direct number tokens
            if (reader.TokenType == JsonTokenType.Number)
            {
                return ReadNumber(ref reader);
            }

            // Handle string tokens
            if (reader.TokenType == JsonTokenType.String)
            {
                var stringValue = reader.GetString();
                if (stringValue == null)
                {
                    if (Nullable.GetUnderlyingType(typeToConvert) != null)
                        return null;

                    throw new JsonException($"Cannot convert null string to non-nullable type '{typeToConvert.GetTypeId()}'.");
                }

                return ParseUInt64(stringValue);
            }

            throw new JsonException($"Expected string or number token but got {reader.TokenType} for type '{typeToConvert.GetTypeId()}'");
        }

        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }
            writer.WriteNumberValue((ulong)value);
        }

        private static ulong ParseUInt64(string stringValue)
        {
            if (ulong.TryParse(stringValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result))
                return result;
            throw new JsonException($"Unable to convert '{stringValue}' to {typeof(ulong).GetTypeId()}.");
        }

        // A whole number in any JSON form (5, 5.0, 5e0), exactly: a double has only 53 bits. The double only says whether the number
        // is whole (a decimal drops a fraction past its 28 digits), and stands for a number beyond decimal, which is out of range.
        private static ulong ReadNumber(ref Utf8JsonReader reader)
        {
            if (reader.TryGetUInt64(out var integer))
                return integer;

            var value = reader.GetDouble();
            var isDecimal = reader.TryGetDecimal(out var exact);
            if (isDecimal && exact >= ulong.MinValue && exact <= ulong.MaxValue && exact == Math.Floor(exact) && value == Math.Floor(value))
                return (ulong)exact;

            var number = isDecimal ? exact.ToString(CultureInfo.InvariantCulture) : value.ToString(CultureInfo.InvariantCulture);
            throw new JsonException($"Value {number} is out of range for {typeof(ulong).GetTypeId()}.");
        }
    }
}
