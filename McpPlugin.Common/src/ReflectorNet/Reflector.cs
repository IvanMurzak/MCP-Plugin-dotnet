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
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using com.IvanMurzak.ReflectorNet.Utils;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.ReflectorNet
{
    /// <summary>
    /// The JSON side of .NET types as tools see them: the <see cref="JsonSerializerOptions"/> arguments and results go through,
    /// the JSON Schema of parameters and return values, and new instances and default values.
    /// </summary>
    public partial class Reflector
    {
        const int MemberCacheCapacity = 10000;

        readonly LruCache<(Type, BindingFlags), FieldInfo[]> fields = new(MemberCacheCapacity);
        readonly LruCache<(Type, BindingFlags), PropertyInfo[]> properties = new(MemberCacheCapacity);

        public Reflector()
        {
            jsonSerializer = new(this);
        }

        /// <summary>The fields a schema of <paramref name="type"/> has: public, not obsolete, not <see cref="NonSerializedAttribute"/>; null if none.</summary>
        public IEnumerable<FieldInfo>? GetSerializableFields(
            Type type,
            BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
            ILogger? logger = null)
        {
            if (!HasMembers(type))
                return null;

            var result = fields.GetOrAdd((type, flags), key => key.Item1.GetFields(key.Item2)
                .Where(field => field.IsPublic
                    && ((int)field.Attributes & 0x80) == 0 // NotSerialized, whose name is obsolete
                    && !LoadedAttributes.Has<ObsoleteAttribute>(field))
                .ToArray());
            return result.Length > 0 ? result : null;
        }

        /// <summary>The properties a schema of <paramref name="type"/> has: readable, not obsolete, no indexers; null if none.</summary>
        public IEnumerable<PropertyInfo>? GetSerializableProperties(
            Type type,
            BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
            ILogger? logger = null)
        {
            if (!HasMembers(type))
                return null;

            var result = properties.GetOrAdd((type, flags), key => key.Item1.GetProperties(key.Item2)
                .Where(property => property.CanRead
                    && !LoadedAttributes.Has<ObsoleteAttribute>(property)
                    && property.GetIndexParameters().Length == 0)
                .ToArray());
            return result.Length > 0 ? result : null;
        }

        static bool HasMembers(Type type)
            => IsSupported(type)
            && !TypeUtils.IsPrimitive(type)
            && !typeof(Type).IsAssignableFrom(type)
            && !typeof(Assembly).IsAssignableFrom(type);

        // Not an interface (other than a collection), a pointer or a by-ref type.
        static bool IsSupported(Type type)
            => type.BaseType != null || type == typeof(object) || typeof(IEnumerable).IsAssignableFrom(type);
    }
}
