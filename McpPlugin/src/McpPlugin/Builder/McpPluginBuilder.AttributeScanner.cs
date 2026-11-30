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
using com.IvanMurzak.ReflectorNet.Utils;

namespace com.IvanMurzak.McpPlugin
{
    public partial class McpPluginBuilder
    {
        internal const BindingFlags MethodBindingFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private const BindingFlags FieldBindingFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        private void ProcessAllAssemblies()
        {
            // Collect all unique assemblies to scan once
            var allAssemblies = new HashSet<Assembly>();
            foreach (var assembly in _toolAssemblies)
                allAssemblies.Add(assembly);
            foreach (var assembly in _promptAssemblies)
                allAssemblies.Add(assembly);
            foreach (var assembly in _resourceAssemblies)
                allAssemblies.Add(assembly);
            foreach (var assembly in _skillAssemblies)
                allAssemblies.Add(assembly);

            // Track which assemblies are registered for which purpose
            var toolAssemblySet = new HashSet<Assembly>(_toolAssemblies);
            var promptAssemblySet = new HashSet<Assembly>(_promptAssemblies);
            var resourceAssemblySet = new HashSet<Assembly>(_resourceAssemblies);
            var skillAssemblySet = new HashSet<Assembly>(_skillAssemblies);

            // Process explicitly registered types (combined scan)
            ProcessExplicitTypes();

            // Scan each assembly once, process types for all registered purposes
            foreach (var assembly in allAssemblies)
            {
                if (_ignoreConfig.IsIgnored(assembly))
                    continue;

                var isToolAssembly = toolAssemblySet.Contains(assembly);
                var isPromptAssembly = promptAssemblySet.Contains(assembly);
                var isResourceAssembly = resourceAssemblySet.Contains(assembly);
                var isSkillAssembly = skillAssemblySet.Contains(assembly);

                foreach (var type in LoadTypes(assembly))
                {
                    try
                    {
                        if (_ignoreConfig.IsIgnored(type))
                            continue;

                        // Use IsDefined for fast check before GetCustomAttribute
                        var hasToolTypeAttr = isToolAssembly && Attribute.IsDefined(type, typeof(AiToolTypeAttribute));
                        var hasPromptTypeAttr = isPromptAssembly && Attribute.IsDefined(type, typeof(AiPromptTypeAttribute));
                        var hasResourceTypeAttr = isResourceAssembly && Attribute.IsDefined(type, typeof(AiResourceTypeAttribute));
                        var hasSkillTypeAttr = isSkillAssembly && Attribute.IsDefined(type, typeof(AiSkillTypeAttribute));

                        if (!hasToolTypeAttr && !hasPromptTypeAttr && !hasResourceTypeAttr && !hasSkillTypeAttr)
                            continue;

                        ProcessType(type, hasToolTypeAttr, hasPromptTypeAttr, hasResourceTypeAttr, hasSkillTypeAttr);
                    }
                    catch (Exception ex) when (AssemblyUtils.IsLoadFailure(ex))
                    {
                        RecordUnloadable(type.Assembly, ex, type.FullName);
                    }
                }
            }
        }

        private void ProcessExplicitTypes()
        {
            // Convert to HashSet for O(1) lookup
            var promptTypeSet = new HashSet<Type>(_promptTypes);
            var resourceTypeSet = new HashSet<Type>(_resourceTypes);
            var skillTypeSet = new HashSet<Type>(_skillTypes);
            var processedTypes = new HashSet<Type>();
            var processedSkillTypes = new HashSet<Type>();

            foreach (var type in _toolTypes)
            {
                if (_ignoreConfig.IsIgnored(type) || !processedTypes.Add(type))
                    continue;

                // O(1) lookup with HashSet
                var inPromptTypes = promptTypeSet.Contains(type);
                var inResourceTypes = resourceTypeSet.Contains(type);

                ProcessType(type, processTool: true, processPrompt: inPromptTypes, processResource: inResourceTypes,
                    processSkill: skillTypeSet.Contains(type) && processedSkillTypes.Add(type));
            }

            foreach (var type in _promptTypes)
            {
                if (_ignoreConfig.IsIgnored(type) || processedTypes.Contains(type))
                    continue;

                processedTypes.Add(type);
                var inResourceTypes = resourceTypeSet.Contains(type);

                ProcessType(type, processTool: false, processPrompt: true, processResource: inResourceTypes,
                    processSkill: skillTypeSet.Contains(type) && processedSkillTypes.Add(type));
            }

            foreach (var type in _resourceTypes)
            {
                if (_ignoreConfig.IsIgnored(type) || processedTypes.Contains(type))
                    continue;

                processedTypes.Add(type);
                ProcessType(type, processTool: false, processPrompt: false, processResource: true,
                    processSkill: skillTypeSet.Contains(type) && processedSkillTypes.Add(type));
            }

            foreach (var type in _skillTypes)
            {
                if (_ignoreConfig.IsIgnored(type) || !processedSkillTypes.Add(type))
                    continue;

                ProcessType(type, processTool: false, processPrompt: false, processResource: false, processSkill: true);
            }
        }

        /// <summary>The method's tool attribute (at most one, see <see cref="ProcessTypeMethods"/>), or null.</summary>
        internal static AiToolAttribute? GetToolAttribute(MethodInfo method)
            => method.GetCustomAttributes(typeof(AiToolAttribute), inherit: false)
                .Cast<AiToolAttribute>()
                .FirstOrDefault();

        private void ProcessType(Type type, bool processTool, bool processPrompt, bool processResource, bool processSkill)
        {
            try
            {
                if (processTool || processPrompt || processResource)
                    ProcessTypeMethods(type, processTool, processPrompt, processResource);

                if (processSkill)
                    ProcessTypeMembers(type);
            }
            catch (Exception ex) when (AssemblyUtils.IsLoadFailure(ex))
            {
                RecordUnloadable(type.Assembly, ex, type.FullName);
            }
        }

        // Scans methods once, extracts all attributes
        private void ProcessTypeMethods(Type type, bool processTool, bool processPrompt, bool processResource)
        {
            foreach (var method in type.GetMethods(MethodBindingFlags))
            {
                try
                {
                    ProcessMethod(type, method, processTool, processPrompt, processResource);
                }
                catch (Exception ex) when (AssemblyUtils.IsLoadFailure(ex))
                {
                    // One tool whose signature uses a missing type does not take the others with it.
                    RecordUnloadable(type.Assembly, ex, $"{type.FullName}.{method.Name}");
                }
            }
        }

        private void ProcessMethod(Type type, MethodInfo method, bool processTool, bool processPrompt, bool processResource)
        {
            // Per-family lookup: fetch AT MOST ONE attribute per family per method, even if
            // the method carries multiple instances (e.g. both [AiTool] and the legacy
            // [McpPluginTool] subclass alias during a consumer migration). The non-generic
            // GetCustomAttributes(Type, inherit) overload does NOT throw on multiple matches,
            // unlike the singular generic GetCustomAttribute<T>() which would raise
            // AmbiguousMatchException in that scenario. Picking FirstOrDefault deterministically
            // registers the method exactly once per family — preventing duplicate-registration
            // errors when consumers gradually swap [McpPlugin*] → [Ai*].
            if (processTool)
            {
                var toolAttr = GetToolAttribute(method);
                if (toolAttr != null)
                {
                    if (string.IsNullOrEmpty(toolAttr.Name))
                        throw new ArgumentException($"Tool name cannot be null or empty. Type: {type.Name}, Method: {method.Name}");
                    EnsureSignatureLoads(method);
                    WithTool(toolAttr, classType: type, methodInfo: method);
                }
            }

            if (processPrompt)
            {
                var promptAttr = method.GetCustomAttributes(typeof(AiPromptAttribute), inherit: false)
                    .Cast<AiPromptAttribute>()
                    .FirstOrDefault();
                if (promptAttr != null)
                {
                    if (string.IsNullOrEmpty(promptAttr.Name))
                        throw new ArgumentException($"Prompt name cannot be null or empty. Type: {type.Name}, Method: {method.Name}");
                    EnsureSignatureLoads(method);
                    WithPrompt(name: promptAttr.Name, classType: type, methodInfo: method);
                }
            }

            if (processResource)
            {
                var resourceAttr = method.GetCustomAttributes(typeof(AiResourceAttribute), inherit: false)
                    .Cast<AiResourceAttribute>()
                    .FirstOrDefault();
                if (resourceAttr != null)
                {
                    EnsureSignatureLoads(method);
                    WithResource(classType: type, getContentMethod: method);
                }
            }
        }

        // Throws now what the runner's constructor would throw later. The runtime caches the parameters for it.
        private static void EnsureSignatureLoads(MethodInfo method)
        {
            _ = method.ReturnType;
            _ = method.GetParameters();
        }

        private void ProcessTypeMembers(Type type)
        {
            // Scan const string fields
            foreach (var field in type.GetFields(FieldBindingFlags))
            {
                // Plural overload: tolerates members carrying BOTH [AiSkill] and the legacy
                // [McpPluginSkill] subclass alias without raising AmbiguousMatchException.
                var skillAttr = field.GetCustomAttributes(typeof(AiSkillAttribute), inherit: true)
                    .Cast<AiSkillAttribute>()
                    .FirstOrDefault();
                if (skillAttr == null)
                    continue;

                if (!field.IsLiteral || field.FieldType != typeof(string))
                    throw new ArgumentException(
                        $"Field '{field.Name}' in type '{type.Name}' has [AiSkill] but is not a const string. " +
                        "Only const string fields and static string properties are supported.");

                if (string.IsNullOrEmpty(skillAttr.Name))
                    throw new ArgumentException(
                        $"Skill name cannot be null or empty. Type: {type.Name}, Field: {field.Name}");

                var rawValue = field.GetRawConstantValue();
                if (rawValue == null)
                    throw new ArgumentException(
                        $"Skill field '{field.Name}' in type '{type.Name}' has a null constant value. " +
                        "Only non-null const string values are supported.");
                var content = (string)rawValue;

                _skillFields.Add(new SkillMemberData(
                    classType: type,
                    memberInfo: field,
                    attribute: skillAttr,
                    content: content
                ));
            }

            // Scan static string properties
            foreach (var property in type.GetProperties(FieldBindingFlags))
            {
                // Plural overload: see field-scan comment above.
                var skillAttr = property.GetCustomAttributes(typeof(AiSkillAttribute), inherit: true)
                    .Cast<AiSkillAttribute>()
                    .FirstOrDefault();
                if (skillAttr == null)
                    continue;

                if (property.PropertyType != typeof(string))
                    throw new ArgumentException(
                        $"Property '{property.Name}' in type '{type.Name}' has [AiSkill] but is not a string property. " +
                        "Only const string fields and static string properties are supported.");

                var getter = property.GetGetMethod(nonPublic: true);
                if (getter == null || !getter.IsStatic)
                    throw new ArgumentException(
                        $"Property '{property.Name}' in type '{type.Name}' has [AiSkill] but is not a static property with a getter. " +
                        "Only const string fields and static string properties are supported.");

                if (string.IsNullOrEmpty(skillAttr.Name))
                    throw new ArgumentException(
                        $"Skill name cannot be null or empty. Type: {type.Name}, Property: {property.Name}");

                string? value;
                try
                {
                    value = (string?)property.GetValue(null);
                }
                catch (Exception ex) when (IsMissing(ex, out var missing))
                {
                    RecordUnloadable(type.Assembly, missing, $"{type.FullName}.{property.Name}");
                    continue;
                }
                if (value == null)
                    throw new ArgumentException(
                        $"Skill property '{property.Name}' in type '{type.Name}' returned null. " +
                        "Only non-null string values are supported.");

                _skillFields.Add(new SkillMemberData(
                    classType: type,
                    memberInfo: property,
                    attribute: skillAttr,
                    content: value
                ));
            }
        }
    }
}
