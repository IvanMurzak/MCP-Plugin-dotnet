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

namespace com.IvanMurzak.ReflectorNet.Json
{
    internal static class WholeNumber
    {
        /// <summary>
        /// The whole number that the reader is at, in any JSON form (5, 5.0, 5e0), exactly: a double has only 53 bits. The double
        /// says whether the number is whole (a decimal drops a fraction past its 28 digits) and stands for one beyond decimal.
        /// </summary>
        public static decimal Read(ref Utf8JsonReader reader, decimal min, decimal max, Type type)
        {
            var value = reader.GetDouble();
            var isDecimal = reader.TryGetDecimal(out var exact);
            if (isDecimal && exact >= min && exact <= max && exact == Math.Floor(exact) && value == Math.Floor(value))
                return exact;

            var number = isDecimal ? (IFormattable)exact : value;
            throw new JsonException(FormattableString.Invariant($"Value {number} is out of range for {type.GetTypeId()}."));
        }
    }
}
