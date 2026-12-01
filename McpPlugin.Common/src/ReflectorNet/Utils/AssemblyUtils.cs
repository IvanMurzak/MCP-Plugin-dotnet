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
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace com.IvanMurzak.ReflectorNet.Utils
{
    public static partial class AssemblyUtils
    {
        /// <summary>
        /// Gets all assemblies loaded in the current application domain with exception protection.
        /// </summary>
        public static IEnumerable<Assembly> AllAssemblies
        {
            get
            {
                Assembly[] assemblies;
                try
                {
                    assemblies = AppDomain.CurrentDomain.GetAssemblies();
                }
                catch (AppDomainUnloadedException)
                {
                    yield break;
                }

                for (int i = 0; i < assemblies.Length; i++)
                {
                    yield return assemblies[i];
                }
            }
        }

        /// <summary>
        /// Gets all assemblies whose names start with the specified prefix.
        /// </summary>
        /// <param name="prefix">The prefix to match against assembly names.</param>
        /// <param name="comparison">The string comparison type to use. Defaults to <see cref="StringComparison.Ordinal"/>.</param>
        /// <returns>An enumerable of assemblies whose names start with the specified prefix.</returns>
        public static IEnumerable<Assembly> GetAssembliesStartingWith(string prefix, StringComparison comparison = StringComparison.Ordinal)
        {
            if (string.IsNullOrEmpty(prefix))
                yield break;

            foreach (var assembly in AllAssemblies)
            {
                var name = assembly.GetName().Name;
                if (name != null && name.StartsWith(prefix, comparison))
                    yield return assembly;
            }
        }

        /// <summary>
        /// Gets all types from all loaded assemblies with exception protection.
        /// </summary>
        public static IEnumerable<Type> AllTypes
        {
            get
            {
                foreach (var assembly in AllAssemblies)
                {
                    var types = GetAssemblyTypes(assembly);
                    for (int i = 0; i < types.Length; i++)
                    {
                        yield return types[i];
                    }
                }
            }
        }

        /// <summary>
        /// Gets all types from assemblies whose names start with the specified prefix.
        /// </summary>
        /// <param name="prefix">The prefix to match against assembly names.</param>
        /// <param name="comparison">The string comparison type to use. Defaults to <see cref="StringComparison.Ordinal"/>.</param>
        /// <returns>An enumerable of types from assemblies whose names start with the specified prefix.</returns>
        public static IEnumerable<Type> GetTypesStartingWith(string prefix, StringComparison comparison = StringComparison.Ordinal)
        {
            foreach (var assembly in GetAssembliesStartingWith(prefix, comparison))
            {
                var types = GetAssemblyTypes(assembly);
                for (int i = 0; i < types.Length; i++)
                {
                    yield return types[i];
                }
            }
        }

        /// <summary>
        /// Gets all types from an assembly.
        /// </summary>
        /// <remarks>
        /// This method handles exceptions gracefully to ensure robust type enumeration:
        /// <list type="bullet">
        /// <item><description><see cref="ReflectionTypeLoadException"/>: Returns only the types that loaded successfully.
        /// This commonly occurs when an assembly references types from dependencies that are not loaded.</description></item>
        /// <item><description>Other exceptions (e.g., <see cref="System.IO.FileNotFoundException"/>, <see cref="BadImageFormatException"/>):
        /// Returns an empty array. These can occur with dynamic assemblies, native assemblies, or corrupted modules.</description></item>
        /// </list>
        /// </remarks>
        /// <param name="assembly">The assembly to get types from.</param>
        /// <returns>Array of types from the assembly. May be empty if the assembly cannot be inspected.</returns>
        public static Type[] GetAssemblyTypes(Assembly assembly) => GetAssemblyTypes(assembly, out _);

        /// <summary><see cref="GetAssemblyTypes(Assembly)"/>, and the types or assemblies that are missing for the rest of its types.</summary>
        internal static Type[] GetAssemblyTypes(Assembly assembly, out IReadOnlyCollection<string> missing)
        {
            missing = Array.Empty<string>();
            try
            {
#if NET8_0_OR_GREATER
                if (IsMono && MayNeedRemovedTypes(assembly))
                    return GetLoadableTypes(assembly, out missing);
#endif
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                // Some types failed to load (e.g., missing dependencies).
                // Return the types that did load successfully.
                missing = MissingNames(ex.LoaderExceptions);
                return ex.Types
                    ?.Where(t => t != null)
                    .Select(x => x!)
                    .Where(IsUsable)
                    .ToArray() ?? Array.Empty<Type>();
            }
            catch (Exception ex)
            {
                // Other exceptions (FileNotFoundException, BadImageFormatException, etc.)
                // can occur with dynamic assemblies, native assemblies, or corrupted modules.
                // Return empty array to allow enumeration to continue with other assemblies.
                missing = MissingNames(new[] { ex });
                return Array.Empty<Type>();
            }
        }

        // A type nested in one that did not load is there, but has no namespace: asking for it throws.
        static bool IsUsable(Type type)
        {
            try
            {
                _ = type.Namespace;
                return true;
            }
            catch (Exception ex) when (IsLoadFailure(ex))
            {
                return false;
            }
        }

        internal const string ReflectorNetName = "ReflectorNet";

        static readonly ConditionalWeakTable<Assembly, string[]> _referenceNames = new();

        /// <summary>Whether the metadata of <paramref name="assembly"/> references an assembly of that name. Loads nothing.</summary>
        internal static bool References(Assembly assembly, string name)
        {
            var names = _referenceNames.GetValue(assembly, key =>
            {
                try
                {
                    return key.GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty).ToArray();
                }
                catch
                {
                    return Array.Empty<string>(); // a dynamic assembly
                }
            });
            return Array.IndexOf(names, name) >= 0;
        }

        /// <summary>Whether a type, or an assembly it needs, is missing. A missing native library or data file is not that.</summary>
        internal static bool IsLoadFailure(Exception error)
            => (error is FileNotFoundException notFound && IsAssemblyName(notFound.FileName))
                || (error is FileLoadException notLoaded && IsAssemblyName(notLoaded.FileName))
                || error is BadImageFormatException
                || (error is TypeLoadException && !(error is DllNotFoundException) && !(error is EntryPointNotFoundException));

        // The full name of an assembly (just its name on Mono) or its path; a data file comes with its full path.
        static bool IsAssemblyName(string? file)
            => !string.IsNullOrEmpty(file) && (file!.IndexOfAny(new[] { '/', '\\' }) < 0 || file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));

        /// <summary>The type or assembly a load failure is about.</summary>
        internal static string MissingName(Exception error) => error switch
        {
            TypeLoadException { TypeName: { Length: > 0 } } e => e.TypeName,
            FileNotFoundException { FileName: { Length: > 0 } } e => e.FileName!.Split(',')[0],
            FileLoadException { FileName: { Length: > 0 } } e => e.FileName!.Split(',')[0],
            BadImageFormatException { FileName: { Length: > 0 } } e => e.FileName!.Split(',')[0],
            _ => OneLine(error.Message)
        };

        static string[] MissingNames(IEnumerable<Exception?> errors)
            => errors.Where(error => error != null && IsLoadFailure(error)).Select(error => MissingName(error!)).Distinct().ToArray();

        internal static string OneLine(string text) => string.Join(" ", text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
    }
}
