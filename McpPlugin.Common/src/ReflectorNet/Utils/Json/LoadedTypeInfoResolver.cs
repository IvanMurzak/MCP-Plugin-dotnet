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
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace com.IvanMurzak.ReflectorNet.Utils
{
    /// <summary>
    /// System.Text.Json also for a class one of whose attributes (its own, of a member or of a constructor) has a missing type: the
    /// default resolver throws for it. Its attributes that can be read count (<see cref="LoadedAttributes"/>), except those of
    /// polymorphism and of creation handling. Not for a collection with such an attribute, nor across a cycle of such objects.
    /// </summary>
    internal sealed class LoadedTypeInfoResolver : DefaultJsonTypeInfoResolver
    {
        /// <summary>Must be among the converters of the options: no other way leads to a contract that asks for no attribute.</summary>
        public JsonConverterFactory Converters => _converters;

        readonly LoadedTypeConverterFactory _converters = new();

        public override JsonTypeInfo GetTypeInfo(Type type, JsonSerializerOptions options)
        {
            try { return base.GetTypeInfo(type, options); }
            catch (Exception ex) when (LoadedAttributes.IsUnreadable(ex))
            {
                // A converter of the options does not depend on the attributes.
                if (options.Converters.Any(x => x != _converters && x.CanConvert(type)))
                    return JsonTypeInfo.CreateJsonTypeInfo(type, options);

                JsonConverter converter;
                if (LoadedAttributes.Get<JsonConverterAttribute>(type, inherit: false) is { } attribute && Create(attribute, type) is { } own)
                    converter = own;
                else if (typeof(IEnumerable).IsAssignableFrom(type) || !options.Converters.Contains(_converters))
                    throw;
                else
                    converter = (JsonConverter)Activator.CreateInstance(typeof(ObjectConverter<>).MakeGenericType(type), options, Modifiers)!;
                return _converters.With(type, converter, () => JsonTypeInfo.CreateJsonTypeInfo(type, options));
            }
        }

        static JsonConverter? Create(JsonConverterAttribute attribute, Type type)
        {
            var converter = attribute.ConverterType != null ? (JsonConverter)Activator.CreateInstance(attribute.ConverterType)! : attribute.CreateConverter(type);
            return converter?.CanConvert(type) == true ? converter : null;
        }

        /// <summary>Converts only the type whose contract is being made on this thread.</summary>
        sealed class LoadedTypeConverterFactory : JsonConverterFactory
        {
            [ThreadStatic]
            static (Type type, JsonConverter converter)? _now;

            public T With<T>(Type type, JsonConverter converter, Func<T> make)
            {
                var outer = _now;
                _now = (type, converter);
                try { return make(); }
                finally { _now = outer; }
            }

            public override bool CanConvert(Type type) => _now?.type == type;

            public override JsonConverter? CreateConverter(Type type, JsonSerializerOptions options)
                => _now!.Value.converter is JsonConverterFactory factory ? factory.CreateConverter(type, options) : _now.Value.converter;
        }

        /// <summary>What is read or written of an object: the contract is that of this class, its properties are the object's.</summary>
        sealed class Content
        {
            public object? Object;
            public readonly Dictionary<MemberInfo, object?> Values = new();
        }

        sealed class ObjectConverter<T> : JsonConverter<T>
        {
            readonly JsonTypeInfo<Content> _contract;
            readonly ConstructorInfo? _constructor;

            public ObjectConverter(JsonSerializerOptions options, IList<Action<JsonTypeInfo>> modifiers)
            {
                _constructor = ConstructorOf(typeof(T));
                _contract = JsonTypeInfo.CreateJsonTypeInfo<Content>(options);
                _contract.Properties.Clear();
                _contract.CreateObject = () => new Content();
                var parameters = _constructor?.GetParameters() ?? Array.Empty<ParameterInfo>();
                foreach (var member in Members(typeof(T), options))
                    if (Property(member, parameters.Any(x => IsOf(x, member))) is { } property)
                        _contract.Properties.Add(property);
                foreach (var modify in modifiers)
                    modify(_contract);
            }

            public override T? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                if (_constructor == null && !type.IsValueType)
                    throw new NotSupportedException($"'{type.GetTypeId()}' has no constructor to read it from JSON with.");

                var values = System.Text.Json.JsonSerializer.Deserialize(ref reader, _contract)!.Values;
                try
                {
                    object result;
                    if (_constructor == null)
                        result = Activator.CreateInstance(type)!;
                    else
                        result = _constructor.Invoke(_constructor.GetParameters().Select(parameter =>
                        {
                            var member = values.Keys.FirstOrDefault(x => IsOf(parameter, x));
                            if (member == null)
                                return LoadedAttributes.HasDefaultValue(parameter) ? LoadedAttributes.DefaultValue(parameter)
                                    : parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType) : null;
                            values.Remove(member, out var value);
                            return value;
                        }).ToArray());
                    foreach (var (member, value) in values)
                    {
                        if (member is FieldInfo field) field.SetValue(result, value);
                        else ((PropertyInfo)member).SetValue(result, value);
                    }
                    return (T)result;
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                    throw;
                }
            }

            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
                => System.Text.Json.JsonSerializer.Serialize(writer, new Content { Object = value }, _contract);

            // As System.Text.Json chooses it.
            static ConstructorInfo? ConstructorOf(Type type)
            {
                if (type.IsAbstract)
                    return null;
                var all = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var isPublic = all.Where(x => x.IsPublic).ToArray();
                return all.FirstOrDefault(x => LoadedAttributes.Has<JsonConstructorAttribute>(x, inherit: false))
                    ?? isPublic.FirstOrDefault(x => x.GetParameters().Length == 0)
                    ?? (isPublic.Length == 1 && !type.IsValueType ? isPublic[0] : null);
            }

            static bool IsOf(ParameterInfo parameter, MemberInfo member) => string.Equals(parameter.Name, member.Name, StringComparison.OrdinalIgnoreCase);

            static IEnumerable<MemberInfo> Members(Type type, JsonSerializerOptions options)
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var properties = type.GetProperties(flags).Where(x => x.GetIndexParameters().Length == 0
                    && ((x.GetMethod ?? x.SetMethod)!.IsPublic || x.SetMethod?.IsPublic == true || Includes(x)));
                var fields = type.GetFields(flags).Where(x => (x.IsPublic && options.IncludeFields) || Includes(x));
                return properties.Concat<MemberInfo>(fields)
                    .GroupBy(x => x.Name).Select(x => x.First()) // the most derived one
                    .Where(x => LoadedAttributes.Get<JsonIgnoreAttribute>(x)?.Condition != JsonIgnoreCondition.Always);
            }

            static bool Includes(MemberInfo member) => LoadedAttributes.Has<JsonIncludeAttribute>(member);

            JsonPropertyInfo? Property(MemberInfo member, bool isArgument)
            {
                var type = member is FieldInfo f ? f.FieldType : ((PropertyInfo)member).PropertyType;
                var name = LoadedAttributes.Get<JsonPropertyNameAttribute>(member)?.Name ?? _contract.Options.PropertyNamingPolicy?.ConvertName(member.Name) ?? member.Name;
                var property = _contract.CreateJsonPropertyInfo(type, name);
                property.AttributeProvider = member;

                bool canRead, canWrite;
                if (member is FieldInfo field)
                {
                    (canRead, canWrite) = (true, !field.IsInitOnly);
                    property.Get = content => field.GetValue(((Content)content).Object);
                }
                else
                {
                    var info = (PropertyInfo)member;
                    canRead = info.GetMethod != null && (info.GetMethod.IsPublic || Includes(member));
                    canWrite = info.SetMethod != null && (info.SetMethod.IsPublic || Includes(member));
                    if (canRead)
                        property.Get = content => info.GetValue(((Content)content).Object);
                }
                if (canWrite || isArgument)
                    property.Set = (content, value) => ((Content)content).Values[member] = value;
                else if (!canRead)
                    return null;

                property.IsRequired = property.Set != null && TypeMemberUtils.IsRequiredInJson(member) && !TypeMemberUtils.SetsRequiredMembers(_constructor);
                property.Order = LoadedAttributes.Get<JsonPropertyOrderAttribute>(member)?.Order ?? 0;
                property.NumberHandling = (LoadedAttributes.Get<JsonNumberHandlingAttribute>(member) ?? LoadedAttributes.Get<JsonNumberHandlingAttribute>(typeof(T)))?.Handling;
                property.IsExtensionData = LoadedAttributes.Has<JsonExtensionDataAttribute>(member);
                if (LoadedAttributes.Get<JsonConverterAttribute>(member) is { } attribute)
                    property.CustomConverter = Create(attribute, type);
                switch (LoadedAttributes.Get<JsonIgnoreAttribute>(member)?.Condition)
                {
                    case JsonIgnoreCondition.Never: property.ShouldSerialize = (_, _) => true; break;
                    case JsonIgnoreCondition.WhenWritingNull: property.ShouldSerialize = (_, value) => value != null; break;
                    case JsonIgnoreCondition.WhenWritingDefault:
                        var unset = type.IsValueType ? Activator.CreateInstance(type) : null;
                        property.ShouldSerialize = (_, value) => !Equals(value, unset);
                        break;
                }
                return property;
            }
        }
    }
}
