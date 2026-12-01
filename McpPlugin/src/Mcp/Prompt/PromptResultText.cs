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
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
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
            try
            {
                if (ReadsWell(result, reflector))
                    return Text(result);

                var json = reflector.JsonSerializer.Serialize(result, result.GetType());
                return json.StartsWith("\"", StringComparison.Ordinal)
                    ? System.Text.Json.JsonSerializer.Deserialize<string>(json)!
                    : json;
            }
            catch (Exception ex)
            {
                // The prompt succeeded: a value JSON cannot hold is no reason to fail it.
                logger?.LogWarning(ex, "Prompt result of type '{type}' cannot be serialized, using its ToString().", result.GetType());
                return Text(result);
            }
        }

        /// <summary>The value's ToString, also that of its members, without the machine's culture.</summary>
        private static string Text(object value)
        {
            var culture = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            try
            {
                return value is Enum ? EnumUtils.Text(value) : value.ToString()!;
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }

        /// <summary>
        /// A string or a primitive does. A type the host registered a converter for (engine types) does not: its ToString may
        /// lose precision. A type that writes its own ToString does, unless that text only lists the members (records, tuples,
        /// key-value pairs, anonymous types) and one of them does not read well. Anything else has just its type name.
        /// </summary>
        private static bool ReadsWell(object? value, Reflector reflector)
        {
            if (value == null)
                return true;

            RuntimeHelpers.EnsureSufficientExecutionStack(); // members of members

            var type = value.GetType();
            if (TypeUtils.IsPrimitive(type))
                return true;

            var converter = reflector.JsonSerializer.GetJsonConverter(type);
            if (converter != null && converter.GetType().Assembly != typeof(Reflector).Assembly)
                return false;

            var toString = ((Func<string?>)value.ToString).Method; // the override
            if (toString.DeclaringType == typeof(object) || toString.DeclaringType == typeof(ValueType))
                return false;

            return !ListsMembers(type, toString) || Members(value, type).All(member => ReadsWell(member, reflector));
        }

        private static bool ListsMembers(Type type, MethodInfo toString)
            => IsTuple(type)
            || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
            || LoadedAttributes.Has<CompilerGeneratedAttribute>(type, inherit: false)      // an anonymous type
            || (LoadedAttributes.Has<CompilerGeneratedAttribute>(toString, inherit: false) && !PrintsItself(type)); // a record

        private static bool IsTuple(Type type)
            => typeof(ITuple).IsAssignableFrom(type) && type.IsGenericType && type.Namespace == nameof(System);

        // A record that chooses what its ToString lists.
        private static bool PrintsItself(Type type)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                var print = t.GetMethod("PrintMembers", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                    binder: null, new[] { typeof(StringBuilder) }, modifiers: null);
                if (print != null && !LoadedAttributes.Has<CompilerGeneratedAttribute>(print, inherit: false))
                    return true;
            }
            return false;
        }

        private static IEnumerable<object?> Members(object value, Type type)
        {
            if (IsTuple(type) && value is ITuple tuple)
                return Enumerable.Range(0, tuple.Length).Select(i => tuple[i]);

            return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                .Select(p => p.GetValue(value))
                .Concat(type.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => f.GetValue(value)));
        }
    }
}
