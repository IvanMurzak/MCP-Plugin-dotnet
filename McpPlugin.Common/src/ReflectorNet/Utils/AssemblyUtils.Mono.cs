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
    // as if it were fine, and any use of it ends the process (SIGSEGV in Type.Namespace). So in an assembly that may need a removed
    // type of ReflectorNet, the types that do are found in the metadata and never asked for.
    // (Mono of Unity reports such types with ReflectionTypeLoadException, as CoreCLR does.)
    public static partial class AssemblyUtils
    {
        internal static readonly bool IsMono = Type.GetType("Mono.RuntimeStructs") != null;

        static readonly object _loadableTypesLock = new();
        static readonly ConditionalWeakTable<Assembly, LoadableTypes> _loadableTypes = new();
        static readonly ConditionalWeakTable<Assembly, RemovedTypes> _removedTypes = new();

        sealed class LoadableTypes
        {
            public readonly List<Type> Types = new();
            public readonly SortedSet<string> Missing = new(StringComparer.Ordinal);
        }

        /// <summary>
        /// Whether a type of <paramref name="assembly"/> may need one of ReflectorNet: it references ReflectorNet or McpPlugin, or a
        /// loaded assembly that references ReflectorNet (its type may derive from a converter of that one).
        /// </summary>
        internal static bool MayNeedRemovedTypes(Assembly assembly)
        {
            if (References(assembly, ReflectorNetName) || References(assembly, "McpPlugin") || References(assembly, "McpPlugin.Common"))
                return true;

            return AllAssemblies.Any(other => References(other, ReflectorNetName)
                && other.GetName().Name is string name && References(assembly, name));
        }

        /// <summary>
        /// The types of an assembly without those that need a type which is not in the loaded ReflectorNet. Read once per assembly: a
        /// type that fails for another reason must not be asked for again either.
        /// </summary>
        internal static Type[] GetLoadableTypes(Assembly assembly, out IReadOnlyCollection<string> missing)
        {
            LoadableTypes loadable;
            lock (_loadableTypesLock)
                loadable = _loadableTypes.GetValue(assembly, ReadLoadableTypes);
            missing = loadable.Missing;
            return loadable.Types.ToArray();
        }

        static LoadableTypes ReadLoadableTypes(Assembly assembly)
        {
            var result = new LoadableTypes();
            var removed = RemovedTypes.Of(assembly);
            for (var row = 2; ; row++) // row 1 is <Module>, which GetTypes leaves out too
            {
                if (removed.Rows.Contains(row))
                    continue;

                try
                {
                    result.Types.Add(assembly.ManifestModule.ResolveType(MetadataTokens.GetToken(MetadataTokens.TypeDefinitionHandle(row))));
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
            result.Missing.UnionWith(removed.Missing);
            return result;
        }

        // Null when the assembly is not a file (loaded from bytes, inside an application package).
        // Assembly.TryGetRawMetadata does not exist in Mono.
        static PEReader? OpenFile(Assembly assembly)
        {
            PEReader? file = null;
            try
            {
                if (!File.Exists(assembly.Location))
                    return null;

                file = new PEReader(File.OpenRead(assembly.Location));
                if (file.HasMetadata && IsFileOf(file.GetMetadataReader(), assembly))
                    return file;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is BadImageFormatException || ex is NotSupportedException)
            {
            }
            file?.Dispose();
            return null;
        }

        // The file may have been built again since.
        static bool IsFileOf(MetadataReader reader, Assembly assembly)
            => reader.GetGuid(reader.GetModuleDefinition().Mvid) == assembly.ManifestModule.ModuleVersionId;

        /// <summary>The types of an assembly that cannot load because a base type, interface, constraint or outer type is missing.</summary>
        sealed class RemovedTypes
        {
            /// <summary>Their rows in the type table.</summary>
            public readonly HashSet<int> Rows = new();

            /// <summary>Their names.</summary>
            public readonly HashSet<string> Names = new(StringComparer.Ordinal);

            /// <summary>The types and assemblies they need that are missing.</summary>
            public readonly HashSet<string> Missing = new(StringComparer.Ordinal);

            public static RemovedTypes Of(Assembly assembly)
            {
                if (_removedTypes.TryGetValue(assembly, out var known))
                    return known;

                var result = new RemovedTypes();
                _removedTypes.AddOrUpdate(assembly, result); // before it is filled: assemblies may reference each other
                using var file = OpenFile(assembly);
                if (file != null)
                    new Finder(file.GetMetadataReader(), assembly, result).Find();
                return result;
            }
        }

        sealed class Finder
        {
            readonly MetadataReader _reader;
            readonly Assembly _assembly;
            readonly RemovedTypes _removed;
            readonly Dictionary<EntityHandle, bool> _isMissing = new();
            readonly Dictionary<string, Assembly?> _referenced = new(StringComparer.Ordinal);

            public Finder(MetadataReader reader, Assembly assembly, RemovedTypes removed)
            {
                _reader = reader;
                _assembly = assembly;
                _removed = removed;
            }

            // Until nothing changes: types may need each other (class A : Base<A.Nested>).
            public void Find()
            {
                bool isChanged;
                do
                {
                    isChanged = false;
                    foreach (var handle in _reader.TypeDefinitions)
                    {
                        var row = MetadataTokens.GetRowNumber(handle);
                        if (_removed.Rows.Contains(row) || !NeedsMissing(_reader.GetTypeDefinition(handle)))
                            continue;

                        isChanged = true;
                        _removed.Rows.Add(row);
                        _removed.Names.Add(NameOf(handle));
                    }
                }
                while (isChanged);
            }

            string NameOf(TypeDefinitionHandle handle)
            {
                var type = _reader.GetTypeDefinition(handle);
                var name = FullName(type.Namespace, type.Name);
                return type.GetDeclaringType().IsNil ? name : NameOf(type.GetDeclaringType()) + "+" + name;
            }

            string FullName(StringHandle @namespace, StringHandle name)
                => @namespace.IsNil ? _reader.GetString(name) : _reader.GetString(@namespace) + "." + _reader.GetString(name);

            bool NeedsMissing(TypeDefinition type)
                => IsMissing(type.BaseType)
                    || IsMissing(type.GetDeclaringType())
                    || type.GetInterfaceImplementations().Any(x => IsMissing(_reader.GetInterfaceImplementation(x).Interface))
                    || type.GetGenericParameters().SelectMany(x => _reader.GetGenericParameter(x).GetConstraints())
                        .Any(x => IsMissing(_reader.GetGenericParameterConstraint(x).Type));

            bool IsMissing(EntityHandle type)
            {
                if (type.IsNil)
                    return false;

                switch (type.Kind)
                {
                    case HandleKind.TypeDefinition:
                        return _removed.Rows.Contains(MetadataTokens.GetRowNumber(type));
                    case HandleKind.TypeSpecification:
                        var signature = _reader.GetBlobReader(_reader.GetTypeSpecification((TypeSpecificationHandle)type).Signature);
                        return IsNeededBy(ref signature);
                    case HandleKind.TypeReference:
                        if (!_isMissing.TryGetValue(type, out var isMissing))
                            _isMissing[type] = isMissing = IsMissing(_reader.GetTypeReference((TypeReferenceHandle)type));
                        return isMissing;
                    default:
                        return false;
                }
            }

            bool IsMissing(TypeReference type)
            {
                var name = FullName(type.Namespace, type.Name);
                while (type.ResolutionScope.Kind == HandleKind.TypeReference) // a nested type
                {
                    type = _reader.GetTypeReference((TypeReferenceHandle)type.ResolutionScope);
                    name = FullName(type.Namespace, type.Name) + "+" + name;
                }
                if (type.ResolutionScope.Kind != HandleKind.AssemblyReference)
                    return false;

                var reference = _reader.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope);
                var assemblyName = _reader.GetString(reference.Name);
                if (IsFramework(assemblyName))
                    return false;

                var assembly = Referenced(assemblyName, reference);
                if (assembly == null)
                {
                    _removed.Missing.Add(assemblyName);
                    return true;
                }

                var removed = assemblyName == ReflectorNetName || !MayNeedRemovedTypes(assembly) ? null : RemovedTypes.Of(assembly);
                if (removed?.Names.Contains(name) == true)
                {
                    _removed.Missing.UnionWith(removed.Missing); // why it does not load
                    return true;
                }
                if (GetType(assembly, name) != null)
                    return false;

                _removed.Missing.Add(name);
                return true;
            }

            static bool IsFramework(string assembly)
                => assembly == "netstandard" || assembly == "mscorlib" || assembly == "System"
                    || assembly.StartsWith("System.", StringComparison.Ordinal) || assembly.StartsWith("Microsoft.", StringComparison.Ordinal);

            static Type? GetType(Assembly assembly, string name)
            {
                try
                {
                    return assembly.GetType(name, throwOnError: false);
                }
                catch (Exception ex) when (IsLoadFailure(ex))
                {
                    return null;
                }
            }

            // Loads it as loading the type that needs it would.
            Assembly? Referenced(string name, AssemblyReference reference)
            {
                if (_referenced.TryGetValue(name, out var assembly))
                    return assembly;

                try
                {
                    var context = AssemblyLoadContext.GetLoadContext(_assembly) ?? AssemblyLoadContext.Default;
                    assembly = context.LoadFromAssemblyName(reference.GetAssemblyName());
                }
                catch (Exception)
                {
                    // missing, for whatever reason (a resolver of the host may throw)
                }
                return _referenced[name] = assembly;
            }

            // A type in a signature (ECMA-335 II.23.2.12). Not an ISignatureTypeProvider: a class that implements it makes the runtime
            // load System.Reflection.Metadata whenever the types of this assembly are enumerated.
            bool IsNeededBy(ref BlobReader signature)
            {
                var code = signature.ReadSignatureTypeCode();
                switch (code)
                {
                    case SignatureTypeCode.TypeHandle:
                        return IsMissing(signature.ReadTypeHandle());
                    case SignatureTypeCode.GenericTypeInstance:
                        return IsNeededBy(ref signature) | AreNeededBy(ref signature, signature.ReadCompressedInteger());
                    case SignatureTypeCode.SZArray:
                    case SignatureTypeCode.Pointer:
                    case SignatureTypeCode.ByReference:
                    case SignatureTypeCode.Pinned:
                        return IsNeededBy(ref signature);
                    case SignatureTypeCode.RequiredModifier:
                    case SignatureTypeCode.OptionalModifier:
                        return IsMissing(signature.ReadTypeHandle()) | IsNeededBy(ref signature);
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
