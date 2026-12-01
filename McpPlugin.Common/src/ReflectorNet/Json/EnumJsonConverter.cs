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
using com.IvanMurzak.ReflectorNet.Utils;

namespace com.IvanMurzak.ReflectorNet.Json
{
    /// <summary>
    /// JsonConverter that handles conversion from JSON string values to enum types.
    /// Supports case-insensitive string matching and nullable enum types.
    /// </summary>
    public class EnumJsonConverter : ScalarJsonConverter
    {
        public override bool CanConvert(Type typeToConvert)
        {
            var underlyingType = Nullable.GetUnderlyingType(typeToConvert) ?? typeToConvert;
            return underlyingType.IsEnum;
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

            var underlyingType = Nullable.GetUnderlyingType(typeToConvert) ?? typeToConvert;

            // Handle number tokens (enum values as numbers)
            if (reader.TokenType == JsonTokenType.Number)
            {
                var number = reader.GetDouble();
                var isDecimal = reader.TryGetDecimal(out var exact);
                if (isDecimal && number == Math.Floor(number) && exact == Math.Floor(exact) && ToEnum(underlyingType, exact) is object value && IsValid(underlyingType, value))
                    return value;

                var shown = isDecimal ? (IFormattable)exact : number;
                throw new JsonException(FormattableString.Invariant($"Value '{shown}' is not defined for enum {underlyingType.Name}. Valid values are: {string.Join(", ", EnumUtils.Names(underlyingType))}"));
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

                if (!EnumUtils.TryParse(underlyingType, stringValue, out var enumValue))
                    throw new JsonException($"Unable to convert '{stringValue}' to enum {underlyingType.Name}. Valid values are: {string.Join(", ", EnumUtils.Names(underlyingType))}");

                if (IsValid(underlyingType, enumValue!))
                    return enumValue!;

                throw new JsonException($"Unable to convert '{stringValue}' to enum {underlyingType.Name}. Valid values are: {string.Join(", ", EnumUtils.Names(underlyingType))}");
            }

            throw new JsonException($"Expected string or number token but got {reader.TokenType} for enum type '{typeToConvert.GetTypeId()}'");
        }

        // Null: out of the range of the enum's numbers.
        static object? ToEnum(Type enumType, decimal number)
        {
            try { return Enum.ToObject(enumType, Convert.ChangeType(number, Enum.GetUnderlyingType(enumType), CultureInfo.InvariantCulture)); }
            catch (OverflowException) { return null; }
        }

        /// <summary>
        /// A value with a name. A [Flags] enum value such as 3 (A | B) is not itself defined but is valid when every set bit
        /// belongs to a defined member.
        /// </summary>
        internal static bool IsValid(Type enumType, object value)
        {
            if (EnumUtils.IsDefined(enumType, value))
                return true;
            if (!LoadedAttributes.Has<FlagsAttribute>(enumType, inherit: false))
                return false;

            ulong definedBits = 0;
            foreach (var member in EnumUtils.Values(enumType))
                definedBits |= EnumUtils.Bits(member);

            return (EnumUtils.Bits(value) & ~definedBits) == 0;
        }

        public override void Write(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            var text = EnumUtils.Text(value);

            // A value without a name is its number, in which ToString writes the minus sign of the current culture.
            var number = EnumUtils.Number(value);
            writer.WriteStringValue(text == number.ToString() ? number.ToString(null, CultureInfo.InvariantCulture) : text);
        }
    }
}
