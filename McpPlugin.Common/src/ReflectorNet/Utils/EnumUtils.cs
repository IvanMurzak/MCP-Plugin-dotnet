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

namespace com.IvanMurzak.ReflectorNet.Utils
{
    /// <summary>
    /// The functions of <see cref="Enum"/> that ask the enum for its FlagsAttribute and so throw beside an attribute whose type is
    /// missing (<see cref="LoadedAttributes"/>). Then they are answered from its fields.
    /// </summary>
    internal static class EnumUtils
    {
        public static string[] Names(Type type) => Read(type, () => Enum.GetNames(type), () => Fields(type).Select(x => x.name).ToArray());

        public static IReadOnlyList<object> Values(Type type)
            => Read(type, () => Enum.GetValues(type).Cast<object>().ToArray(), () => Fields(type).Select(x => x.value).ToArray());

        public static bool IsDefined(Type type, object value)
            => Read(type, () => Enum.IsDefined(type, value), () => Fields(type).Any(x => x.value.Equals(value)));

        /// <summary>What ToString gives.</summary>
        public static string Text(object value) => Read(value.GetType(), () => value.ToString()!, () => TextOf(value));

        /// <summary>Ignores case.</summary>
        public static bool TryParse(Type type, string text, out object? value)
        {
            var (parsed, result) = Read(type, () => (Enum.TryParse(type, text, ignoreCase: true, out var x), x), () => (Parse(type, text, out var x), x));
            value = result;
            return parsed;
        }

        static readonly ConditionalWeakTable<Type, (string name, object value)[]> _refused = new();

        static T Read<T>(Type type, Func<T> read, Func<T> fromFields)
        {
            if (!_refused.TryGetValue(type, out _))
            {
                try { return read(); }
                catch (Exception ex) when (LoadedAttributes.IsUnreadable(ex)) { }
            }
            return fromFields();
        }

        // In the order of Enum.GetNames.
        static (string name, object value)[] Fields(Type type) => _refused.GetValue(type, key => key.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(x => (name: x.Name, value: Enum.ToObject(key, x.GetRawConstantValue()!)))
            .OrderBy(x => Bits(x.value))
            .ToArray());

        internal static ulong Bits(object value) => Enum.GetUnderlyingType(value.GetType()) == typeof(ulong)
            ? Convert.ToUInt64(value, CultureInfo.InvariantCulture)
            : unchecked((ulong)Convert.ToInt64(value, CultureInfo.InvariantCulture));

        static string TextOf(object value)
        {
            var type = value.GetType();
            var fields = Fields(type);
            foreach (var field in fields)
                if (field.value.Equals(value))
                    return field.name;

            var names = new List<string>();
            var rest = Bits(value);
            if (LoadedAttributes.Has<FlagsAttribute>(type, inherit: false))
                foreach (var (name, flag) in Enumerable.Reverse(fields))
                    if (Bits(flag) is var bits && bits != 0 && (rest & bits) == bits)
                    {
                        rest &= ~bits;
                        names.Insert(0, name);
                    }
            return names.Count > 0 && rest == 0 ? string.Join(", ", names) : Number(value).ToString(null, CultureInfo.CurrentCulture);
        }

        internal static IFormattable Number(object value)
            => (IFormattable)Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType()), CultureInfo.InvariantCulture);

        // "B", "A, B" or "3"
        static bool Parse(Type type, string text, out object? value)
        {
            value = null;
            try
            {
                value = Enum.ToObject(type, Convert.ChangeType(text.Trim(), Enum.GetUnderlyingType(type), CultureInfo.InvariantCulture));
                return true;
            }
            catch (FormatException) { }
            catch (OverflowException) { return false; }

            var fields = Fields(type);
            ulong bits = 0;
            foreach (var name in text.Split(',').Select(x => x.Trim()))
            {
                var field = fields.OrderBy(x => x.name == name ? 0 : 1).FirstOrDefault(x => x.name.Equals(name, StringComparison.OrdinalIgnoreCase)).value;
                if (field == null)
                    return false;
                bits |= Bits(field);
            }
            value = Enum.ToObject(type, bits);
            return true;
        }
    }
}
