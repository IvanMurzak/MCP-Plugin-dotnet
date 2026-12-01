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

namespace com.IvanMurzak.ReflectorNet.Utils
{
    /// <summary>
    /// The attributes of a type, member or parameter that can be read. Beside one whose type or assembly is missing the runtime
    /// refuses every question about the attributes of that element, whichever was asked for: they are then read from the
    /// metadata, one by one. Where there is no metadata to read (a dynamic assembly) none is found.
    /// </summary>
    internal static class LoadedAttributes
    {
        const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        // Asked once only: each refusal is an exception, and in Mono a line in the log of the process.
        static readonly ConditionalWeakTable<object, object> _unreadable = new();

        static bool IsReadable(object element) => !_unreadable.TryGetValue(element, out _);

        static bool IsRefused(object element, Exception error)
        {
            if (!IsUnreadable(error))
                return false;
            _unreadable.GetOrCreateValue(element);
            return true;
        }

        public static T? Get<T>(ICustomAttributeProvider element, bool inherit = true) where T : Attribute
            => All<T>(element, inherit).FirstOrDefault();

        public static IReadOnlyList<T> All<T>(ICustomAttributeProvider element, bool inherit = true) where T : Attribute
        {
            try
            {
                if (IsReadable(element))
                    return (element switch
                    {
                        MemberInfo member => Attribute.GetCustomAttributes(member, typeof(T), inherit),
                        ParameterInfo parameter => Attribute.GetCustomAttributes(parameter, typeof(T), inherit),
                        _ => element.GetCustomAttributes(typeof(T), inherit)
                    }).Cast<T>().ToArray();
            }
            catch (Exception ex) when (IsRefused(element, ex)) { }

            var own = AttributeMetadata.Read(element).Where(x => typeof(T).IsAssignableFrom(x.Type)).Select(x => x.Create()).OfType<T>();
            return (Base<T>(element, inherit) is { } overridden ? own.Concat(All<T>(overridden, inherit)) : own).ToArray();
        }

        public static bool Has<T>(ICustomAttributeProvider element, bool inherit = true) where T : Attribute
        {
            try
            {
                if (IsReadable(element))
                    return element switch
                    {
                        MemberInfo member => Attribute.IsDefined(member, typeof(T), inherit),
                        ParameterInfo parameter => Attribute.IsDefined(parameter, typeof(T), inherit),
                        _ => element.IsDefined(typeof(T), inherit)
                    };
            }
            catch (Exception ex) when (IsRefused(element, ex)) { }

            return AttributeMetadata.Read(element).Any(x => typeof(T).IsAssignableFrom(x.Type))
                || (Base<T>(element, inherit) is { } overridden && Has<T>(overridden, inherit));
        }

        /// <summary>The types of its own attributes, none of them constructed, each with its first argument (an array as any list).</summary>
        public static IReadOnlyList<(Type type, Func<object?> argument)> Data(ICustomAttributeProvider element)
        {
            try
            {
                if (IsReadable(element))
                    return (element is ParameterInfo parameter ? parameter.GetCustomAttributesData() : ((MemberInfo)element).GetCustomAttributesData())
                        .Select(x => (x.AttributeType, (Func<object?>)(() => x.ConstructorArguments.Count == 0 ? null
                            : x.ConstructorArguments[0].Value is IEnumerable<CustomAttributeTypedArgument> list ? list.Select(item => item.Value).ToArray()
                            : x.ConstructorArguments[0].Value))).ToArray();
            }
            catch (Exception ex) when (IsRefused(element, ex)) { }

            return AttributeMetadata.Read(element).Select(x => (x.Type, (Func<object?>)x.FirstArgument)).ToArray();
        }

        /// <summary><see cref="ParameterInfo.HasDefaultValue"/>, which looks for the attribute of a decimal or a date.</summary>
        public static bool HasDefaultValue(ParameterInfo parameter)
        {
            try { return parameter.HasDefaultValue; }
            catch (Exception ex) when (IsUnreadable(ex)) { return HasConstant(parameter) || DefaultOf(parameter) != null; }
        }

        /// <summary><see cref="ParameterInfo.DefaultValue"/>, which reads the attributes of the parameter or of its enum.</summary>
        public static object? DefaultValue(ParameterInfo parameter)
        {
            try { return parameter.DefaultValue; }
            catch (Exception ex) when (IsUnreadable(ex))
            {
                if (!HasConstant(parameter))
                    return DefaultOf(parameter);

                var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
                var value = parameter.RawDefaultValue;
                return value != null && type.IsEnum ? Enum.ToObject(type, value) : value;
            }
        }

        static bool HasConstant(ParameterInfo parameter) => (parameter.Attributes & ParameterAttributes.HasDefault) != 0;

        static object? DefaultOf(ParameterInfo parameter)
            => Get<CustomConstantAttribute>(parameter, inherit: false)?.Value ?? Get<DecimalConstantAttribute>(parameter, inherit: false)?.Value;

        /// <summary>What the runtime throws about the attributes of an element that one of them makes unreadable.</summary>
        public static bool IsUnreadable(Exception error)
            => AssemblyUtils.IsLoadFailure(error) || error is MissingMemberException || error is CustomAttributeFormatException;

        // What the element inherits attributes from: the base type, the overridden method or property, the parameter of that method.
        static ICustomAttributeProvider? Base<T>(ICustomAttributeProvider element, bool inherit) where T : Attribute
        {
            if (!inherit || typeof(T).GetCustomAttribute<AttributeUsageAttribute>(true) is { Inherited: false })
                return null;

            return element switch
            {
                Type type => type.BaseType,
                MethodInfo method => Overridden(method),
                PropertyInfo property => (property.GetMethod ?? property.SetMethod) is { } accessor && Overridden(accessor) is { } overridden
                    ? overridden.DeclaringType!.GetProperties(Declared).FirstOrDefault(x => x.GetMethod == overridden || x.SetMethod == overridden)
                    : null,
                ParameterInfo { Member: MethodInfo method, Position: var position } => Overridden(method) is { } overridden
                    ? position < 0 ? overridden.ReturnParameter : overridden.GetParameters()[position]
                    : null,
                _ => null
            };
        }

        static MethodInfo? Overridden(MethodInfo method)
        {
            var root = method.GetBaseDefinition();
            if (root == method)
                return null;

            for (var type = method.DeclaringType?.BaseType; type != null; type = type.BaseType)
                if (type.GetMember(method.Name, MemberTypes.Method, Declared).Cast<MethodInfo>().FirstOrDefault(x => x.GetBaseDefinition() == root) is { } overridden)
                    return overridden;
            return null;
        }
    }
}
