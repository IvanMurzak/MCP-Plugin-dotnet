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
using System.Linq;
using com.IvanMurzak.ReflectorNet.Utils;

namespace com.IvanMurzak.ReflectorNet
{
    public partial class Reflector
    {
        /// <inheritdoc cref="CreateInstance(Type)"/>
        public T? CreateInstance<T>() => (T?)CreateInstance(typeof(T));

        /// <summary>
        /// A new instance: an enum's first value, an empty string or array, otherwise the parameterless constructor or the first
        /// public one, with new instances as its arguments. <c>T?</c> is its <c>T</c>.
        /// </summary>
        /// <exception cref="ArgumentException">An interface, or a class without a public constructor.</exception>
        /// <exception cref="InvalidOperationException">An abstract class or a collection interface.</exception>
        public object? CreateInstance(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;

            if (!IsSupported(type))
                throw new ArgumentException($"[Error] Type '{type.GetTypeId().ValueOrNull()}' not supported for creating instance.");

            if (type.IsEnum)
            {
                var enumValues = Enum.GetValues(type);
                return enumValues.Length > 0
                    ? enumValues.GetValue(0)
                    : Activator.CreateInstance(type);
            }

            if (type == typeof(string))
                return string.Empty;

            if (type.IsValueType)
                return Activator.CreateInstance(type);

            if (type.IsArray)
                return Array.CreateInstance(type.GetElementType()!, 0);

            if (type.IsInterface || type.IsAbstract)
                throw new InvalidOperationException($"Cannot create instance of type '{type.GetTypeId()}' because it is an interface or abstract class.");

            if (type.GetConstructor(Type.EmptyTypes) != null)
                return Activator.CreateInstance(type);

            // No parameterless constructor: the first one, with new instances as its arguments
            var constructor = type.GetConstructors().FirstOrDefault();
            if (constructor != null)
                return constructor.Invoke(constructor.GetParameters().Select(p => CreateInstance(p.ParameterType)).ToArray());

            throw new ArgumentException($"Type '{type.GetTypeId()}' does not have a constructor or is not a value type or primitive type.");
        }

        /// <inheritdoc cref="GetDefaultValue(Type)"/>
        public T? GetDefaultValue<T>() => (T?)GetDefaultValue(typeof(T));

        /// <summary>The zero of a value type (<c>T?</c> is its <c>T</c>); null otherwise.</summary>
        /// <exception cref="ArgumentException">An interface that is no collection.</exception>
        public object? GetDefaultValue(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;

            if (!IsSupported(type))
                throw new ArgumentException($"[Error] Type '{type.GetTypeId().ValueOrNull()}' not supported for default value.");

            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }
    }
}
