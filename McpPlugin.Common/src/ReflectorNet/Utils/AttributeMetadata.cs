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
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;
#if NET8_0_OR_GREATER
using System.Reflection.Metadata;
#endif

namespace com.IvanMurzak.ReflectorNet.Utils
{
    /// <summary>
    /// The custom attributes in the metadata of an assembly (ECMA-335, II.22 - II.24). Read here, because netstandard2.1 has no
    /// System.Reflection.Metadata.
    /// </summary>
    internal sealed class AttributeMetadata
    {
        /// <summary>One attribute whose type loads.</summary>
        public readonly struct Record
        {
            readonly ConstructorInfo _constructor;
            readonly AttributeMetadata _metadata;
            readonly Module _user;
            readonly int _blob;

            public Record(ConstructorInfo constructor, AttributeMetadata metadata, Module user, int blob)
            {
                _constructor = constructor;
                _metadata = metadata;
                _user = user;
                _blob = blob;
            }

            public Type Type => _constructor.DeclaringType!;

            /// <summary>Null when one of its arguments, or what its constructor needs, is missing.</summary>
            public Attribute? Create()
            {
                try
                {
                    var blob = _metadata.BlobOf(_blob, _user);
                    var attribute = (Attribute)_constructor.Invoke(Arguments(ref blob));
                    for (var count = blob.UInt16(); count > 0; count--)
                    {
                        var isField = blob.Byte() == 0x53;
                        var type = blob.NamedType();
                        var name = blob.Text()!;
                        var value = blob.Value(type);
                        if (isField)
                            (attribute.GetType().GetField(name) ?? throw new MissingFieldException(Type.FullName, name)).SetValue(attribute, value);
                        else
                            (attribute.GetType().GetProperty(name, type, Type.EmptyTypes) ?? throw new MissingMemberException(Type.FullName, name)).SetValue(attribute, value);
                    }
                    return attribute;
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    if (!LoadedAttributes.IsUnreadable(ex.InnerException))
                        ExceptionDispatchInfo.Capture(ex.InnerException).Throw(); // what the attribute says of its arguments
                    return null;
                }
                catch (Exception ex) when (LoadedAttributes.IsUnreadable(ex)) { return null; }
            }

            /// <summary>Null also when it cannot be read.</summary>
            public object? FirstArgument()
            {
                try
                {
                    var blob = _metadata.BlobOf(_blob, _user);
                    return Arguments(ref blob).FirstOrDefault();
                }
                catch (Exception ex) when (LoadedAttributes.IsUnreadable(ex)) { return null; }
            }

            object?[] Arguments(ref Blob blob)
            {
                if (blob.UInt16() != 1) // prolog
                    throw new BadImageFormatException();
                var parameters = _constructor.GetParameters();
                var arguments = new object?[parameters.Length];
                for (var i = 0; i < arguments.Length; i++)
                    arguments[i] = blob.Value(parameters[i].ParameterType);
                return arguments;
            }
        }

        static readonly ConditionalWeakTable<Module, AttributeMetadata> _modules = new();

        // Of the element with that token, the token of the constructor and the offset of the arguments.
        readonly Dictionary<int, List<(int constructor, int blob)>> _attributes = new();
        readonly byte[] _data;
        readonly int _blobHeap;

        internal int Count => _attributes.Count;

        /// <summary>The attributes of the element itself whose types load; null when there is no metadata to read.</summary>
        public static IReadOnlyList<Record>? Read(ICustomAttributeProvider element)
        {
            Module module;
            int token;
            try
            {
                var member = element is ParameterInfo parameter ? parameter.Member : (MemberInfo)element;
                module = member.Module; // Mono refuses it when the element itself needs what is missing
                token = element is ParameterInfo p ? p.MetadataToken : member.MetadataToken;
            }
            catch (Exception ex) when (ex is NotSupportedException || ex is InvalidOperationException || AssemblyUtils.IsLoadFailure(ex)) { return null; }

            if (!_modules.TryGetValue(module, out var metadata))
            {
                metadata = Load(module);
                if (metadata == null)
                    return null;
                metadata = _modules.GetValue(module, _ => metadata);
            }

            var result = new List<Record>();
            if (metadata._attributes.TryGetValue(token, out var attributes))
                foreach (var (constructor, blob) in attributes)
                {
                    try
                    {
                        if (module.ResolveMethod(constructor) is ConstructorInfo loaded)
                            result.Add(new Record(loaded, metadata, module, blob));
                    }
                    catch (Exception ex) when (!(ex is OutOfMemoryException)) { } // this one does not load, others do
                }
            return result;
        }

        static AttributeMetadata? Load(Module module)
        {
            try
            {
                var metadata = module == module.Assembly.ManifestModule && Bytes(module.Assembly) is { } data ? new AttributeMetadata(data, module.ModuleVersionId) : null;
                return metadata?.Count > 0 ? metadata : null;
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException)) { return null; }
        }

        static byte[]? Bytes(Assembly assembly)
        {
#if NET8_0_OR_GREATER
            // Not in Mono. Godot loads a game's assembly from bytes: there is no file.
            if (!AssemblyUtils.IsMono)
                unsafe
                {
                    if (assembly.TryGetRawMetadata(out var blob, out var length))
                        return new ReadOnlySpan<byte>(blob, length).ToArray();
                }
#endif
            return File.Exists(assembly.Location) ? MetadataOf(File.ReadAllBytes(assembly.Location)) : null;
        }

        /// <summary>The metadata in the bytes of a file (II.25).</summary>
        internal static byte[] MetadataOf(byte[] file)
        {
            var pe = Int32(file, 0x3C);
            var optional = pe + 24;
            var sections = optional + UInt16(file, pe + 20);
            var directories = optional + (UInt16(file, optional) == 0x20B ? 112 : 96);
            var header = Offset(Int32(file, directories + 14 * 8));
            return file.AsSpan(Offset(Int32(file, header + 8)), Int32(file, header + 12)).ToArray();

            int Offset(int address)
            {
                for (var section = sections; ; section += 40)
                {
                    var start = Int32(file, section + 12);
                    if (address >= start && address < start + Int32(file, section + 16))
                        return address - start + Int32(file, section + 20);
                }
            }
        }

        internal AttributeMetadata(byte[] data, Guid version)
        {
            _data = data;
            int tables = 0, guids = 0;
            var position = 16 + Int32(data, 12);
            for (int stream = UInt16(data, position + 2), at = position + 4; stream > 0; stream--)
            {
                var offset = Int32(data, at);
                var end = Array.IndexOf(data, (byte)0, at += 8);
                switch (Encoding.ASCII.GetString(data, at, end - at))
                {
                    case "#~": case "#-": tables = offset; break;
                    case "#GUID": guids = offset; break;
                    case "#Blob": _blobHeap = offset; break;
                }
                at += (end - at) / 4 * 4 + 4;
            }

            var heaps = data[tables + 6];
            int text = (heaps & 1) != 0 ? 4 : 2, guid = (heaps & 2) != 0 ? 4 : 2, blob = (heaps & 4) != 0 ? 4 : 2;
            var present = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(tables + 8));
            var rows = new int[64];
            var row = tables + 24;
            for (var table = 0; table < 64; table++)
            {
                if ((present >> table & 1) == 0)
                    continue;
                rows[table] = Int32(data, row);
                row += 4;
            }
            if ((heaps & 0x40) != 0)
                row += 4; // extra data of an uncompressed stream

            // The file may have been built again since.
            if (new Guid(data.AsSpan(guids + (Index(data, row + 2 + text, guid) - 1) * 16, 16)) != version)
                return;

            int TableIndex(int table) => rows[table] < 0x10000 ? 2 : 4;
            int Coded(int bits, params int[] of) => of.Max(table => rows[table]) < 1 << (16 - bits) ? 2 : 4;
            var typeDefOrRef = Coded(2, 2, 1, 0x1B);
            var sizes = new[]
            {
                2 + text + guid * 3,                                    // Module
                Coded(2, 0, 0x1A, 0x23, 1) + text * 2,                  // TypeRef
                4 + text * 2 + typeDefOrRef + TableIndex(4) + TableIndex(6),  // TypeDef
                TableIndex(4),                                          // FieldPtr
                2 + text + blob,                                        // Field
                TableIndex(6),                                          // MethodPtr
                8 + text + blob + TableIndex(8),                        // MethodDef
                TableIndex(8),                                          // ParamPtr
                4 + text,                                               // Param
                TableIndex(2) + typeDefOrRef,                           // InterfaceImpl
                Coded(3, 2, 1, 0x1A, 6, 0x1B) + text + blob,            // MemberRef
                2 + Coded(2, 4, 8, 0x17) + blob                         // Constant
            };
            for (var table = 0; table < sizes.Length; table++)
                row += rows[table] * sizes[table];

            // CustomAttribute: an element of one of these tables, a constructor, its arguments.
            var elements = new[] { 6, 4, 1, 2, 8, 9, 0x0A, 0, 0x0E, 0x17, 0x14, 0x11, 0x1A, 0x1B, 0x20, 0x23, 0x26, 0x27, 0x28, 0x2A, 0x2C, 0x2B };
            int elementSize = Coded(5, elements), constructorSize = Coded(3, 6, 0x0A);
            for (var i = 0; i < rows[0x0C]; i++, row += elementSize + constructorSize + blob)
            {
                var element = Index(data, row, elementSize);
                var constructor = Index(data, row + elementSize, constructorSize);
                var token = elements[element & 31] << 24 | element >> 5;
                if (!_attributes.TryGetValue(token, out var attributes))
                    _attributes.Add(token, attributes = new());
                attributes.Add((((constructor & 7) == 2 ? 6 : 0x0A) << 24 | constructor >> 3, Index(data, row + elementSize + constructorSize, blob)));
            }
        }

        Blob BlobOf(int offset, Module module)
        {
            var blob = new Blob(_data, _blobHeap + offset, module);
            blob.Length();
            return blob;
        }

        static int UInt16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));
        static int Int32(byte[] data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));
        static int Index(byte[] data, int offset, int size) => size == 2 ? UInt16(data, offset) : Int32(data, offset);

        /// <summary>The arguments of an attribute (II.23.3).</summary>
        struct Blob
        {
            readonly byte[] _data;
            readonly Module _module;
            int _position;

            public Blob(byte[] data, int position, Module module)
            {
                _data = data;
                _position = position;
                _module = module;
            }

            ReadOnlySpan<byte> Bytes(int count)
            {
                var bytes = _data.AsSpan(_position, count);
                _position += count;
                return bytes;
            }

            public byte Byte() => _data[_position++];
            public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));

            public int Length()
            {
                int first = Byte();
                return first < 0x80 ? first
                    : first < 0xC0 ? (first & 0x3F) << 8 | Byte()
                    : (first & 0x1F) << 24 | Byte() << 16 | Byte() << 8 | Byte();
            }

            public string? Text()
            {
                if (_data[_position] != 0xFF)
                    return Encoding.UTF8.GetString(Bytes(Length()));
                _position++;
                return null;
            }

            public object? Value(Type type)
            {
                if (type.IsEnum) return Enum.ToObject(type, Value(Enum.GetUnderlyingType(type))!);
                if (type == typeof(string)) return Text();
                if (type == typeof(Type)) return Text() is { } name ? TypeOf(name) : null;
                if (type == typeof(object)) return Value(NamedType());
                if (type.IsArray)
                {
                    var length = BinaryPrimitives.ReadInt32LittleEndian(Bytes(4));
                    if (length < 0) return null;
                    var array = Array.CreateInstance(type.GetElementType()!, length);
                    for (var i = 0; i < length; i++)
                        array.SetValue(Value(type.GetElementType()!), i);
                    return array;
                }
                return Type.GetTypeCode(type) switch
                {
                    TypeCode.Boolean => Byte() != 0,
                    TypeCode.Char => (char)UInt16(),
                    TypeCode.SByte => (sbyte)Byte(),
                    TypeCode.Byte => Byte(),
                    TypeCode.Int16 => (short)UInt16(),
                    TypeCode.UInt16 => UInt16(),
                    TypeCode.Int32 => BinaryPrimitives.ReadInt32LittleEndian(Bytes(4)),
                    TypeCode.UInt32 => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4)),
                    TypeCode.Int64 => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8)),
                    TypeCode.UInt64 => BinaryPrimitives.ReadUInt64LittleEndian(Bytes(8)),
                    TypeCode.Single => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(Bytes(4))),
                    TypeCode.Double => BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(Bytes(8))),
                    _ => throw new BadImageFormatException()
                };
            }

            public Type NamedType()
            {
                var code = Byte();
                return code switch
                {
                    0x02 => typeof(bool),
                    0x03 => typeof(char),
                    0x04 => typeof(sbyte),
                    0x05 => typeof(byte),
                    0x06 => typeof(short),
                    0x07 => typeof(ushort),
                    0x08 => typeof(int),
                    0x09 => typeof(uint),
                    0x0A => typeof(long),
                    0x0B => typeof(ulong),
                    0x0C => typeof(float),
                    0x0D => typeof(double),
                    0x0E => typeof(string),
                    0x1D => NamedType().MakeArrayType(),
                    0x50 => typeof(Type),
                    0x51 => typeof(object),
                    0x55 => TypeOf(Text()!),
                    _ => throw new BadImageFormatException()
                };
            }

            // Without an assembly it is one of the attribute's user or of the base library.
            Type TypeOf(string name)
            {
                var user = _module.Assembly;
                return Type.GetType(name,
#if NET8_0_OR_GREATER
                    System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(user)!.LoadFromAssemblyName,
#else
                    Assembly.Load,
#endif
                    (assembly, type, _) => assembly != null ? assembly.GetType(type) : user.GetType(type) ?? typeof(object).Assembly.GetType(type),
                    throwOnError: true)!;
            }
        }
    }
}
