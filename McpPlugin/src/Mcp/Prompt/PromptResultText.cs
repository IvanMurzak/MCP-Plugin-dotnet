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
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using com.IvanMurzak.ReflectorNet;
using com.IvanMurzak.ReflectorNet.Utils;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.McpPlugin
{
    /// <summary>
    /// The text of a prompt's message for the value its method returned: the value's own <see cref="object.ToString"/> when
    /// that reads well, otherwise the value in the reflector's JSON (a JSON string without its quotes).
    /// </summary>
    internal static class PromptResultText
    {
        public static string From(object result, Reflector reflector, ILogger? logger)
        {
            if (ReadsWell(result, reflector.JsonSerializerOptions))
                return result.ToString()!;

            try
            {
                var json = System.Text.Json.JsonSerializer.Serialize(result, result.GetType(), reflector.JsonSerializerOptions);
                return json.StartsWith("\"", StringComparison.Ordinal)
                    ? System.Text.Json.JsonSerializer.Deserialize<string>(json)!
                    : json;
            }
            catch (Exception ex)
            {
                // The prompt succeeded: a value JSON cannot hold is no reason to fail it.
                logger?.LogWarning(ex, "Prompt result of type '{type}' cannot be serialized, using its ToString().", result.GetType());
                return result.ToString()!;
            }
        }

        /// <summary>
        /// A string or a primitive does. A type the host registered a converter for (engine types) does not: its ToString may
        /// lose precision. A type that writes its own ToString does, unless that text only lists the members (records, tuples,
        /// key-value pairs, anonymous types) and one of them does not read well. Anything else has just its type name.
        /// </summary>
        private static bool ReadsWell(object? value, JsonSerializerOptions options)
        {
            if (value == null)
                return true;

            var type = value.GetType();
            if (TypeUtils.IsPrimitive(type))
                return true;

            var converter = options.Converters.FirstOrDefault(c => c.CanConvert(type));
            if (converter != null && converter.GetType().Assembly != typeof(Reflector).Assembly)
                return false;

            var toString = type.GetMethod(nameof(ToString), Type.EmptyTypes)!;
            if (toString.DeclaringType == typeof(object) || toString.DeclaringType == typeof(ValueType))
                return false;

            return !ListsMembers(type, toString) || Members(value, type).All(member => ReadsWell(member, options));
        }

        private static bool ListsMembers(Type type, MethodInfo toString)
            => typeof(ITuple).IsAssignableFrom(type)
            || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
            || type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)      // an anonymous type
            || toString.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false); // a record

        private static IEnumerable<object?> Members(object value, Type type)
        {
            if (value is ITuple tuple)
                return Enumerable.Range(0, tuple.Length).Select(i => tuple[i]);

            return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                .Select(p => p.GetValue(value))
                .Concat(type.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => f.GetValue(value)));
        }
    }
}
