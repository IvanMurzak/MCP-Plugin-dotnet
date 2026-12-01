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
    /// polymorphism and of creation handling. Not for a collection with such an attribute.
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
                if (LoadedAttributes.Get<JsonConverterAttribute>(type, inherit: false) is { } attribute && Create(attribute, type, options) is { } own)
                    converter = own;
                else if (typeof(IEnumerable).IsAssignableFrom(type) || !options.Converters.Contains(_converters))
                    throw;
                else
                    converter = Unwrapped(() => (JsonConverter)Activator.CreateInstance(typeof(ObjectConverter<>).MakeGenericType(type), options, Modifiers)!);
                return _converters.With(type, converter, () => JsonTypeInfo.CreateJsonTypeInfo(type, options));
            }
        }

        static JsonConverter? Create(JsonConverterAttribute attribute, Type type, JsonSerializerOptions options)
        {
            var converter = attribute.ConverterType != null ? (JsonConverter)Activator.CreateInstance(attribute.ConverterType)! : attribute.CreateConverter(type);
            if (converter == null || converter.CanConvert(type))
                return converter;
            if (!(Nullable.GetUnderlyingType(type) is { } underlying && converter.CanConvert(underlying)))
                throw new InvalidOperationException($"The converter '{converter.GetType().GetTypeId()}' of an attribute does not convert '{type.GetTypeId()}'.");
            if (converter is JsonConverterFactory factory)
                converter = factory.CreateConverter(underlying, options);
            return (JsonConverter)Activator.CreateInstance(typeof(NullableConverter<>).MakeGenericType(underlying), converter)!;
        }

        sealed class NullableConverter<T> : JsonConverter<T?> where T : struct
        {
            readonly JsonConverter<T> _converter;

            public NullableConverter(JsonConverter<T> converter) { _converter = converter; }

            public override T? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => _converter.Read(ref reader, typeof(T), options);
            public override void Write(Utf8JsonWriter writer, T? value, JsonSerializerOptions options) => _converter.Write(writer, value!.Value, options);
        }

        // What the member or constructor threw, as System.Text.Json has it.
        static TResult Unwrapped<TResult>(Func<TResult> reflect)
        {
            try { return reflect(); }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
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

            [ThreadStatic]
            static List<object>? _written;

            /// <summary>The objects being written on this thread: one contract does not know the cycles of another.</summary>
            public static List<object> Written => _written ??= new();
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
                _contract.UnmappedMemberHandling = Of<JsonUnmappedMemberHandlingAttribute>(typeof(T))?.UnmappedMemberHandling;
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

                Dictionary<MemberInfo, object?> values;
                try { values = System.Text.Json.JsonSerializer.Deserialize(ref reader, _contract)!.Values; }
                catch (JsonException ex) when (ex.Message.Contains(typeof(Content).ToString()))
                {
                    throw new JsonException(ex.Message.Replace(typeof(Content).ToString(), type.ToString()), ex.Path, ex.LineNumber, ex.BytePositionInLine, ex);
                }

                return (T)Unwrapped(() =>
                {
                    var result = _constructor == null ? Activator.CreateInstance(type)! : _constructor.Invoke(_constructor.GetParameters().Select(parameter =>
                    {
                        var member = values.Keys.FirstOrDefault(x => IsOf(parameter, x));
                        if (member == null)
                            return LoadedAttributes.HasDefaultValue(parameter) ? LoadedAttributes.DefaultValue(parameter)
                                : parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType) : null;
                        values.Remove(member, out var value);
                        return value;
                    }).ToArray());
                    (result as IJsonOnDeserializing)?.OnDeserializing();
                    foreach (var (member, value) in values)
                    {
                        if (member is FieldInfo field) field.SetValue(result, value);
                        else ((PropertyInfo)member).SetValue(result, value);
                    }
                    (result as IJsonOnDeserialized)?.OnDeserialized();
                    return result;
                });
            }

            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
            {
                var written = Content.Written;
                if (options.ReferenceHandler == ReferenceHandler.IgnoreCycles && written.Any(x => ReferenceEquals(x, value)))
                {
                    writer.WriteNullValue();
                    return;
                }

                object boxed = value!;
                written.Add(boxed);
                try
                {
                    (boxed as IJsonOnSerializing)?.OnSerializing();
                    System.Text.Json.JsonSerializer.Serialize(writer, new Content { Object = boxed }, _contract);
                    (boxed as IJsonOnSerialized)?.OnSerialized();
                }
                finally { written.RemoveAt(written.Count - 1); }
            }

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
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                var levels = new List<Type>();
                if (type.IsInterface)
                    levels.AddRange(type.GetInterfaces().Prepend(type));
                else
                    for (var level = type; level != null && level != typeof(object); level = level.BaseType)
                        levels.Add(level);

                return levels.SelectMany(level => level.GetProperties(flags)
                        .Where(x => x.GetIndexParameters().Length == 0 && (x.GetMethod?.IsPublic == true || x.SetMethod?.IsPublic == true || Includes(x)))
                        .Concat<MemberInfo>(level.GetFields(flags).Where(x => (x.IsPublic && options.IncludeFields) || Includes(x))))
                    .GroupBy(x => x.Name).Select(x => x.First()) // the most derived one
                    .Where(x => Of<JsonIgnoreAttribute>(x)?.Condition != JsonIgnoreCondition.Always);
            }

            // As System.Text.Json: not those of an overridden member.
            static TAttribute? Of<TAttribute>(MemberInfo member) where TAttribute : Attribute => LoadedAttributes.Get<TAttribute>(member, inherit: false);

            static bool Includes(MemberInfo member) => LoadedAttributes.Has<JsonIncludeAttribute>(member, inherit: false);

            JsonPropertyInfo? Property(MemberInfo member, bool isArgument)
            {
                var type = member is FieldInfo f ? f.FieldType : ((PropertyInfo)member).PropertyType;
                var name = Of<JsonPropertyNameAttribute>(member)?.Name ?? _contract.Options.PropertyNamingPolicy?.ConvertName(member.Name) ?? member.Name;
                var property = _contract.CreateJsonPropertyInfo(type, name);
                property.AttributeProvider = member;

                bool canRead, canWrite;
                if (member is FieldInfo field)
                {
                    (canRead, canWrite) = (true, !field.IsInitOnly);
                    property.Get = Getter(field.GetValue);
                }
                else
                {
                    var info = (PropertyInfo)member;
                    canRead = info.GetMethod != null && (info.GetMethod.IsPublic || Includes(member));
                    canWrite = info.SetMethod != null && (info.SetMethod.IsPublic || Includes(member));
                    if (canRead)
                        property.Get = Getter(info.GetValue);
                }
                if (canWrite || isArgument)
                    property.Set = (content, value) => ((Content)content).Values[member] = value;
                else if (!canRead)
                    return null;

                property.IsRequired = property.Set != null && TypeMemberUtils.IsRequiredInJson(member) && !TypeMemberUtils.SetsRequiredMembers(_constructor);
                property.Order = Of<JsonPropertyOrderAttribute>(member)?.Order ?? 0;
                property.NumberHandling = (Of<JsonNumberHandlingAttribute>(member) ?? Of<JsonNumberHandlingAttribute>(typeof(T)))?.Handling;
                property.IsExtensionData = LoadedAttributes.Has<JsonExtensionDataAttribute>(member, inherit: false);
                if (Of<JsonConverterAttribute>(member) is { } attribute)
                    property.CustomConverter = Create(attribute, type, _contract.Options);
                switch (Of<JsonIgnoreAttribute>(member)?.Condition)
                {
                    case JsonIgnoreCondition.Never: property.ShouldSerialize = (_, _) => true; break;
                    case JsonIgnoreCondition.WhenWritingNull: property.ShouldSerialize = (_, value) => value != null; break;
                    case JsonIgnoreCondition.WhenWritingDefault:
                        var unset = type.IsValueType ? Activator.CreateInstance(type) : null;
                        property.ShouldSerialize = (_, value) => !Equals(value, unset);
                        break;
                }
                return property;

                // While it is read there is no object yet, but System.Text.Json asks for the extension data it has set.
                Func<object, object?> Getter(Func<object?, object?> get) => content => ((Content)content).Object is { } target
                    ? Unwrapped(() => get(target))
                    : ((Content)content).Values.TryGetValue(member, out var set) ? set : null;
            }
        }
    }
}
