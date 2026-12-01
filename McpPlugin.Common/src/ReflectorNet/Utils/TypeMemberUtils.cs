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
using System.Reflection;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.ReflectorNet.Utils
{
    /// <summary>
    /// Provides cached access to type member information (fields and properties) for improved performance.
    /// This utility class caches reflection lookups to avoid repeated costly reflection calls when
    /// accessing the same members multiple times.
    /// </summary>
    /// <remarks>
    /// The caches are static and shared across all callers. This is safe because the underlying
    /// reflection operations (<see cref="Type.GetField(string, BindingFlags)"/> and
    /// <see cref="Type.GetProperty(string, BindingFlags)"/>) are deterministic and don't depend
    /// on caller context. Uses LRU eviction to prevent unbounded memory growth.
    /// </remarks>
    public static class TypeMemberUtils
    {
        /// <summary>
        /// Maximum capacity for the field lookup cache.
        /// </summary>
        public const int FieldCacheCapacity = 10000;

        /// <summary>
        /// Maximum capacity for the property lookup cache.
        /// </summary>
        public const int PropertyCacheCapacity = 10000;

        // LRU cache for field lookups: (Type, BindingFlags, fieldName) -> FieldInfo?
        private static readonly LruCache<(Type, BindingFlags, string), FieldInfo?> _fieldCache = new(FieldCacheCapacity);

        // LRU cache for property lookups: (Type, BindingFlags, propertyName) -> PropertyInfo?
        private static readonly LruCache<(Type, BindingFlags, string), PropertyInfo?> _propertyCache = new(PropertyCacheCapacity);

        /// <summary>
        /// Gets a cached <see cref="FieldInfo"/> for the specified type, binding flags, and field name.
        /// </summary>
        /// <param name="type">The type to search for the field.</param>
        /// <param name="flags">The binding flags that control the search.</param>
        /// <param name="fieldName">The name of the field to find.</param>
        /// <returns>The <see cref="FieldInfo"/> for the field, or <c>null</c> if not found.</returns>
        /// <remarks>
        /// Results are cached to improve performance for repeated lookups of the same field.
        /// Use <see cref="ClearFieldCache"/> to clear the cache if needed.
        /// </remarks>
        public static FieldInfo? GetField(Type type, BindingFlags flags, string fieldName)
        {
            var cacheKey = (type, flags, fieldName);
            return _fieldCache.GetOrAdd(cacheKey, key => key.Item1.GetField(key.Item3, key.Item2));
        }

        /// <summary>
        /// Gets a cached <see cref="PropertyInfo"/> for the specified type, binding flags, and property name.
        /// </summary>
        /// <param name="type">The type to search for the property.</param>
        /// <param name="flags">The binding flags that control the search.</param>
        /// <param name="propertyName">The name of the property to find.</param>
        /// <returns>The <see cref="PropertyInfo"/> for the property, or <c>null</c> if not found.</returns>
        /// <remarks>
        /// Results are cached to improve performance for repeated lookups of the same property.
        /// Use <see cref="ClearPropertyCache"/> to clear the cache if needed.
        /// </remarks>
        public static PropertyInfo? GetProperty(Type type, BindingFlags flags, string propertyName)
        {
            var cacheKey = (type, flags, propertyName);
            return _propertyCache.GetOrAdd(cacheKey, key => key.Item1.GetProperty(key.Item3, key.Item2));
        }

        /// <summary>
        /// Clears the field lookup cache.
        /// </summary>
        /// <remarks>
        /// Call this method to release cached field metadata in long-running or memory-sensitive scenarios.
        /// </remarks>
        public static void ClearFieldCache(ILogger? logger = null)
        {
            logger?.LogDebug("Clearing field lookup cache with {_fieldCacheCount} entries (capacity: {_fieldCacheCapacity}).",
                _fieldCache.Count, _fieldCache.Capacity);
            _fieldCache.Clear();
        }

        /// <summary>
        /// Clears the property lookup cache.
        /// </summary>
        /// <remarks>
        /// Call this method to release cached property metadata in long-running or memory-sensitive scenarios.
        /// </remarks>
        public static void ClearPropertyCache(ILogger? logger = null)
        {
            logger?.LogDebug("Clearing property lookup cache with {_propertyCacheCount} entries (capacity: {_propertyCacheCapacity}).",
                _propertyCache.Count, _propertyCache.Capacity);
            _propertyCache.Clear();
        }

        /// <summary>
        /// Clears both the field and property lookup caches.
        /// </summary>
        /// <remarks>
        /// Call this method to release all cached member metadata in long-running or memory-sensitive scenarios.
        /// </remarks>
        public static void ClearAllCaches(ILogger? logger = null)
        {
            ClearFieldCache(logger);
            ClearPropertyCache(logger);
        }

        private const string RequiredMemberAttributeName = "System.Runtime.CompilerServices.RequiredMemberAttribute";
        private const string DataAnnotationsRequiredAttributeName = "System.ComponentModel.DataAnnotations.RequiredAttribute";
        private const string JsonRequiredAttributeName = "System.Text.Json.Serialization.JsonRequiredAttribute";
        private const string SetsRequiredMembersAttributeName = "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute";
        private const string JsonIncludeAttributeName = "System.Text.Json.Serialization.JsonIncludeAttribute";
        private const string JsonConstructorAttributeName = "System.Text.Json.Serialization.JsonConstructorAttribute";

        /// <summary>
        /// Whether a field or property is explicitly marked required: the C# 11 <c>required</c> modifier (the compiler
        /// emits <c>RequiredMemberAttribute</c> on the member), <c>[System.ComponentModel.DataAnnotations.Required]</c>
        /// or <c>[System.Text.Json.Serialization.JsonRequired]</c> (or an attribute derived from one of them).
        /// Attributes are matched by full name from their metadata (no attribute is constructed), so this works on every
        /// target framework, including netstandard2.1 / Unity where those types may not exist. A mark on an overridden
        /// base property counts. Nullability does not matter: an explicit mark makes even a nullable (<c>?</c>) member
        /// required.
        /// </summary>
        public static bool IsMarkedRequired(MemberInfo member)
        {
            if (member == null)
                throw new ArgumentNullException(nameof(member));

            return HasAttributeNamed(member, RequiredMemberAttributeName, DataAnnotationsRequiredAttributeName, JsonRequiredAttributeName);
        }

        /// <summary>Whether System.Text.Json requires the member: <c>required</c> or <c>[JsonRequired]</c>.</summary>
        internal static bool IsRequiredInJson(MemberInfo member) => HasAttributeNamed(member, RequiredMemberAttributeName, JsonRequiredAttributeName);

        /// <summary>Whether the constructor sets the <c>required</c> members itself.</summary>
        internal static bool SetsRequiredMembers(ConstructorInfo? constructor)
            => constructor != null && HasAttributeNamed(constructor, SetsRequiredMembersAttributeName);

        /// <summary>
        /// Whether System.Text.Json can set the member when it deserializes: a field that is not <c>readonly</c> or
        /// <c>const</c>; a property with a public setter (<c>init</c> included), or any setter plus
        /// <c>[JsonInclude]</c>; or a member matched (by name, ignoring case) by a parameter of the constructor the
        /// deserializer uses (<c>[JsonConstructor]</c>, or the only public constructor of a class without a public
        /// parameterless one). A getter-only property outside that constructor is not writable.
        /// </summary>
        public static bool IsDeserializerWritable(MemberInfo member)
        {
            if (member == null)
                throw new ArgumentNullException(nameof(member));

            var writable = member switch
            {
                FieldInfo field => !field.IsInitOnly && !field.IsLiteral,
                PropertyInfo property => property.GetSetMethod(nonPublic: true) is { } setter
                    && (setter.IsPublic || HasAttributeNamed(property, JsonIncludeAttributeName)),
                _ => false
            };
            return writable || IsConstructorParameter(member);
        }

        static bool IsConstructorParameter(MemberInfo member)
        {
            var type = member.ReflectedType ?? member.DeclaringType;
            if (type == null)
                return false;

            return JsonConstructor(type) is { } constructor
                && constructor.GetParameters().Any(p => string.Equals(p.Name, member.Name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary><c>[JsonConstructor]</c>, or the only public constructor of a class where it has parameters.</summary>
        internal static ConstructorInfo? JsonConstructor(Type type)
        {
            var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var constructor = constructors.FirstOrDefault(c => HasAttributeNamed(c, JsonConstructorAttributeName));
            if (constructor == null && !type.IsValueType)
            {
                var publicConstructors = constructors.Where(c => c.IsPublic).ToArray();
                if (publicConstructors.Length == 1 && publicConstructors[0].GetParameters().Length > 0)
                    constructor = publicConstructors[0];
            }
            return constructor;
        }

        /// <summary>
        /// Whether the member, or for a property any base property it overrides, carries an attribute whose type (or a
        /// base type of it) has one of the given full names. Reads attribute metadata only.
        /// </summary>
        static bool HasAttributeNamed(MemberInfo member, params string[] names)
        {
            for (var current = member; current != null; current = OverriddenProperty(current))
            {
                foreach (var (attribute, _) in LoadedAttributes.Data(current))
                {
                    for (var type = attribute; type != null; type = type.BaseType)
                    {
                        if (Array.IndexOf(names, type.FullName) >= 0)
                            return true;
                    }
                }
            }
            return false;
        }

        /// <summary>The base property <paramref name="member"/> overrides, or null (not a property, or not an override).</summary>
        internal static MemberInfo? OverriddenProperty(MemberInfo member)
        {
            if (member is not PropertyInfo property)
                return null;
            var accessor = property.GetGetMethod(nonPublic: true) ?? property.GetSetMethod(nonPublic: true);
            if (accessor == null || accessor.GetBaseDefinition().DeclaringType == accessor.DeclaringType)
                return null;

            var indexCount = property.GetIndexParameters().Length;
            for (var type = property.DeclaringType?.BaseType; type != null; type = type.BaseType)
            {
                var overridden = type
                    .GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(p => p.Name == property.Name && p.GetIndexParameters().Length == indexCount);
                if (overridden != null)
                    return overridden;
            }
            return null;
        }
    }
}
