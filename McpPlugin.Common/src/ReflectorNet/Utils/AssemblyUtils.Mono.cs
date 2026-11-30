/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

#if NET8_0_OR_GREATER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace com.IvanMurzak.ReflectorNet.Utils
{
    // The runtime of .NET that is Mono (Android, iOS, WebAssembly). A type that derives from a missing one breaks Assembly.GetTypes
    // there: it throws, which loses every type of the assembly, and once such a type failed to load, the runtime hands it out again
    // as if it were fine, and any use of it ends the process (SIGSEGV in Type.Namespace). So the types of an assembly compiled
    // against ReflectorNet that need one of its removed types are found in the metadata and never asked for.
    // (Mono of Unity reports such types with ReflectionTypeLoadException, as CoreCLR does.)
    public static partial class AssemblyUtils
    {
        static readonly bool IsMono = Type.GetType("Mono.RuntimeStructs") != null;

        static readonly ConditionalWeakTable<Assembly, LoadableTypes> loadableTypes = new();

        sealed class LoadableTypes
        {
            public readonly List<Type> Types = new();
            public readonly SortedSet<string> Missing = new(StringComparer.Ordinal);
        }

        static bool TryGetLoadableTypes(Assembly assembly, out Type[] types, out IReadOnlyCollection<string> missing)
        {
            // Once per assembly: a type that fails for another reason must not be asked for again either.
            var loadable = IsMono && References(assembly, ReflectorNetName)
                ? loadableTypes.GetValue(assembly, ReadLoadableTypes)
                : null;
            types = loadable?.Types.ToArray() ?? Array.Empty<Type>();
            missing = loadable?.Missing ?? (IReadOnlyCollection<string>)Array.Empty<string>();
            return loadable != null;
        }

        /// <summary>The types of an assembly without those that need a type which is not in the loaded ReflectorNet.</summary>
        internal static Type[] GetLoadableTypes(Assembly assembly, out IReadOnlyCollection<string> missing)
        {
            var loadable = ReadLoadableTypes(assembly);
            missing = loadable.Missing;
            return loadable.Types.ToArray();
        }

        static LoadableTypes ReadLoadableTypes(Assembly assembly)
        {
            var result = new LoadableTypes();
            using var file = OpenFile(assembly); // Assembly.TryGetRawMetadata does not exist in Mono
            var removed = file != null ? new RemovedTypes(file.GetMetadataReader(), assembly) : null;
            for (var row = 2; ; row++) // row 1 is <Module>, which GetTypes leaves out too
            {
                var handle = MetadataTokens.TypeDefinitionHandle(row);
                if (removed?.IsNeededBy(handle) == true)
                    continue;

                try
                {
                    result.Types.Add(assembly.ManifestModule.ResolveType(MetadataTokens.GetToken(handle)));
                }
                catch (ArgumentException)
                {
                    break; // after the last type
                }
                catch (Exception ex) when (IsLoadFailure(ex))
                {
                    result.Missing.Add(MissingName(ex));
                }
            }
            if (removed != null)
                result.Missing.UnionWith(removed.Names);
            return result;
        }

        // Null when the assembly is not a file (loaded from bytes, inside an application package).
        static PEReader? OpenFile(Assembly assembly)
        {
            PEReader? file = null;
            try
            {
                if (!File.Exists(assembly.Location))
                    return null;

                file = new PEReader(File.OpenRead(assembly.Location));
                return file.HasMetadata && IsFileOf(file.GetMetadataReader(), assembly) ? file : null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is BadImageFormatException || ex is NotSupportedException)
            {
                file?.Dispose();
                return null;
            }
        }

        // The file may have been built again since.
        static bool IsFileOf(MetadataReader reader, Assembly assembly)
            => reader.GetGuid(reader.GetModuleDefinition().Mvid) == assembly.ManifestModule.ModuleVersionId;

        /// <summary>Finds the types that cannot load because a base type, interface, constraint or outer type is missing in ReflectorNet.</summary>
        sealed class RemovedTypes
        {
            readonly MetadataReader _reader;
            readonly Assembly _user;
            readonly Dictionary<EntityHandle, bool> _isRemoved = new();
            Assembly? _reflectorNet;
            bool _isReflectorNetSearched;

            public readonly HashSet<string> Names = new(StringComparer.Ordinal);

            public RemovedTypes(MetadataReader reader, Assembly user)
            {
                _reader = reader;
                _user = user;
            }

            public bool IsNeededBy(TypeDefinitionHandle type)
                => MetadataTokens.GetRowNumber(type) <= _reader.TypeDefinitions.Count && IsNeededBy((EntityHandle)type);

            bool IsNeededBy(EntityHandle type)
            {
                if (type.IsNil)
                    return false;
                if (_isRemoved.TryGetValue(type, out var known))
                    return known;

                _isRemoved[type] = false; // class A : Base<A>
                return _isRemoved[type] = type.Kind switch
                {
                    HandleKind.TypeDefinition => IsNeededBy(_reader.GetTypeDefinition((TypeDefinitionHandle)type)),
                    HandleKind.TypeReference => IsMissing(_reader.GetTypeReference((TypeReferenceHandle)type)),
                    HandleKind.TypeSpecification => IsNeededBy(_reader.GetTypeSpecification((TypeSpecificationHandle)type)),
                    _ => false
                };
            }

            bool IsNeededBy(TypeDefinition type)
                => IsNeededBy(type.BaseType)
                    || IsNeededBy((EntityHandle)type.GetDeclaringType())
                    || type.GetInterfaceImplementations().Any(x => IsNeededBy(_reader.GetInterfaceImplementation(x).Interface))
                    || type.GetGenericParameters().SelectMany(x => _reader.GetGenericParameter(x).GetConstraints())
                        .Any(x => IsNeededBy(_reader.GetGenericParameterConstraint(x).Type));

            bool IsNeededBy(TypeSpecification type)
            {
                var signature = _reader.GetBlobReader(type.Signature);
                return IsNeededBy(ref signature);
            }

            bool IsMissing(TypeReference type)
            {
                if (type.ResolutionScope.Kind == HandleKind.TypeReference) // a nested type
                    return IsNeededBy(type.ResolutionScope);
                if (type.ResolutionScope.Kind != HandleKind.AssemblyReference)
                    return false;

                var scope = _reader.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope);
                if (!_reader.StringComparer.Equals(scope.Name, ReflectorNetName))
                    return false;

                var name = _reader.GetString(type.Namespace) + "." + _reader.GetString(type.Name);
                if (FindReflectorNet(scope)?.GetType(name, throwOnError: false) != null)
                    return false;

                Names.Add(_reflectorNet == null ? ReflectorNetName : name);
                return true;
            }

            // Loads it as loading the type that needs it would.
            Assembly? FindReflectorNet(AssemblyReference reference)
            {
                if (_isReflectorNetSearched)
                    return _reflectorNet;

                _isReflectorNetSearched = true;
                try
                {
                    var context = AssemblyLoadContext.GetLoadContext(_user) ?? AssemblyLoadContext.Default;
                    _reflectorNet = context.LoadFromAssemblyName(reference.GetAssemblyName());
                }
                catch (Exception ex) when (IsLoadFailure(ex))
                {
                }
                return _reflectorNet;
            }

            // A type in a signature (ECMA-335 II.23.2.12). Not an ISignatureTypeProvider: a class that implements it makes the runtime
            // load System.Reflection.Metadata whenever the types of this assembly are enumerated.
            bool IsNeededBy(ref BlobReader signature)
            {
                var code = signature.ReadSignatureTypeCode();
                switch (code)
                {
                    case SignatureTypeCode.TypeHandle:
                        return IsNeededBy(signature.ReadTypeHandle());
                    case SignatureTypeCode.GenericTypeInstance:
                        return IsNeededBy(ref signature) | AreNeededBy(ref signature, signature.ReadCompressedInteger());
                    case SignatureTypeCode.SZArray:
                    case SignatureTypeCode.Pointer:
                    case SignatureTypeCode.ByReference:
                    case SignatureTypeCode.Pinned:
                        return IsNeededBy(ref signature);
                    case SignatureTypeCode.RequiredModifier:
                    case SignatureTypeCode.OptionalModifier:
                        return IsNeededBy(signature.ReadTypeHandle()) | IsNeededBy(ref signature);
                    case SignatureTypeCode.GenericTypeParameter:
                    case SignatureTypeCode.GenericMethodParameter:
                        signature.ReadCompressedInteger();
                        return false;
                    case SignatureTypeCode.Array:
                        var isElementNeeded = IsNeededBy(ref signature);
                        signature.ReadCompressedInteger(); // rank
                        for (var sizes = signature.ReadCompressedInteger(); sizes > 0; sizes--)
                            signature.ReadCompressedInteger();
                        for (var bounds = signature.ReadCompressedInteger(); bounds > 0; bounds--)
                            signature.ReadCompressedSignedInteger();
                        return isElementNeeded;
                    case SignatureTypeCode.FunctionPointer:
                        signature.ReadSignatureHeader();
                        var parameters = signature.ReadCompressedInteger();
                        return AreNeededBy(ref signature, parameters + 1); // and the result
                    default:
                        return false; // a primitive type
                }
            }

            bool AreNeededBy(ref BlobReader signature, int count)
            {
                var result = false;
                for (; count > 0; count--)
                    result |= IsNeededBy(ref signature);
                return result;
            }
        }
    }
}
#endif
