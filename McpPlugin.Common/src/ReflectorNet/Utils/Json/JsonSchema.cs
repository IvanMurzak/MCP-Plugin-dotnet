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
using System.Text.Json.Nodes;

using System.Threading.Tasks;
using com.IvanMurzak.ReflectorNet.Json;

namespace com.IvanMurzak.ReflectorNet.Utils
{
    /// <summary>
    /// Provides comprehensive JSON Schema generation capabilities for .NET types, method parameters,
    /// and complex object structures. This class enables automatic schema creation for API documentation,
    /// form generation, validation, and AI-driven development scenarios.
    ///
    /// Core Capabilities:
    /// - Type-to-Schema Conversion: Generates JSON Schema Draft 2020-12 compliant schemas from .NET types
    /// - Method Parameter Schemas: Creates schemas for method parameters to enable dynamic invocation
    /// - Reference Optimization: Supports both full schema definitions and compact $ref references
    /// - Documentation Integration: Extracts descriptions from DescriptionAttribute and XML documentation
    /// - Primitive Handling: Optimized schema generation for built-in .NET types
    /// - Complex Type Support: Handles nested objects, collections, generics, and inheritance
    ///
    /// Schema Generation Modes:
    /// - Full Schema (justRef=false): Complete schema with all properties and type definitions
    /// - Reference Schema (justRef=true): Compact $ref pointing to definitions in $defs section
    /// - Hybrid Mode: Combines both approaches for optimal schema size and readability
    ///
    /// Integration Features:
    /// - Converters: Leverages registered converters for custom schema logic
    /// - Type Introspection: Uses Reflector's field and property discovery for accurate schemas
    /// - Error Handling: Provides detailed error information for schema generation failures
    /// - Extensibility: Supports custom schema converters through IJsonSchemaConverter interface
    ///
    /// This class is essential for scenarios involving dynamic method invocation, API documentation
    /// generation, form creation, and AI systems that need to understand .NET type structures.
    /// </summary>
    public partial class JsonSchema
    {
        /// <summary>
        /// Generates a comprehensive JSON Schema representation for the specified generic type.
        /// This method provides flexible schema generation supporting both full schema definitions
        /// and compact reference schemas, with intelligent handling of primitive vs complex types.
        ///
        /// Schema Generation Features:
        /// - Type unwrapping: Automatically handles nullable types by unwrapping to underlying type
        /// - Converter integration: Leverages registered JsonConverter implementations for custom schema logic
        /// - Reference optimization: Generates compact $ref schemas for complex types when justRef=true
        /// - Documentation extraction: Includes descriptions from DescriptionAttribute and type metadata
        /// - Error handling: Provides detailed error information for schema generation failures
        /// - Primitive handling: Optimizes schema generation for built-in types
        ///
        /// Schema Modes:
        /// - Full schema (justRef=false): Complete schema definition with all properties and nested types
        /// - Reference schema (justRef=true): Compact $ref pointing to type definition in $defs
        /// - Primitive inline: Primitive types are always inlined regardless of justRef setting
        ///
        /// Generated schemas conform to JSON Schema Draft 2020-12 specification.
        /// </summary>
        /// <typeparam name="T">The type for which to generate the JSON Schema.</typeparam>
        /// <param name="reflector">The Reflector instance used for type analysis and converter access.</param>
        /// <returns>A JsonNode containing the JSON Schema representation of the specified type.</returns>
        /// <exception cref="InvalidOperationException">Thrown when schema generation fails for the specified type.</exception>
        public JsonNode GetSchema<T>(Reflector reflector, JsonObject? defines = null)
            => GetSchema(reflector, typeof(T), defines);

        /// <summary>
        /// Generates a comprehensive JSON Schema representation for the specified generic type.
        /// This method provides flexible schema generation supporting both full schema definitions
        /// and compact reference schemas, with intelligent handling of primitive vs complex types.
        ///
        /// Schema Generation Features:
        /// - Type unwrapping: Automatically handles nullable types by unwrapping to underlying type
        /// - Converter integration: Leverages registered JsonConverter implementations for custom schema logic
        /// - Reference optimization: Generates compact $ref schemas for complex types when justRef=true
        /// - Documentation extraction: Includes descriptions from DescriptionAttribute and type metadata
        /// - Error handling: Provides detailed error information for schema generation failures
        /// - Primitive handling: Optimizes schema generation for built-in types
        ///
        /// Schema Modes:
        /// - Full schema (justRef=false): Complete schema definition with all properties and nested types
        /// - Reference schema (justRef=true): Compact $ref pointing to type definition in $defs
        /// - Primitive inline: Primitive types are always inlined regardless of justRef setting
        ///
        /// Generated schemas conform to JSON Schema Draft 2020-12 specification.
        /// </summary>
        /// <typeparam name="T">The type for which to generate the JSON Schema.</typeparam>
        /// <param name="reflector">The Reflector instance used for type analysis and converter access.</param>
        /// <returns>A JsonNode containing the JSON Schema representation of the specified type.</returns>
        /// <exception cref="InvalidOperationException">Thrown when schema generation fails for the specified type.</exception>
        public JsonNode GetSchemaRef<T>(Reflector reflector)
            => GetSchemaRef(reflector, typeof(T));

        /// <summary>
        /// Generates a comprehensive JSON Schema representation for the specified type.
        /// This method provides flexible schema generation supporting both full schema definitions
        /// and compact reference schemas, with intelligent handling of primitive vs complex types.
        ///
        /// Schema Generation Features:
        /// - Type unwrapping: Automatically handles nullable types by unwrapping to underlying type
        /// - Converter integration: Leverages registered JsonConverter implementations for custom schema logic
        /// - Reference optimization: Generates compact $ref schemas for complex types when justRef=true
        /// - Documentation extraction: Includes descriptions from DescriptionAttribute and type metadata
        /// - Error handling: Provides detailed error information for schema generation failures
        /// - Primitive handling: Optimizes schema generation for built-in types
        ///
        /// Schema Modes:
        /// - Full schema (justRef=false): Complete schema definition with all properties and nested types
        /// - Reference schema (justRef=true): Compact $ref pointing to type definition in $defs
        /// - Primitive inline: Primitive types are always inlined regardless of justRef setting
        ///
        /// Generated schemas conform to JSON Schema Draft 2020-12 specification.
        /// </summary>
        /// <param name="reflector">The Reflector instance used for type analysis and converter access.</param>
        /// <param name="type">The Type for which to generate the JSON Schema.</param>
        /// <returns>A JsonNode containing the JSON Schema representation of the specified type.</returns>
        /// <exception cref="InvalidOperationException">Thrown when schema generation fails for the specified type.</exception>
        public JsonNode GetSchema(Reflector reflector, Type type, JsonObject? defines = null)
        {
            // Handle nullable types
            type = Nullable.GetUnderlyingType(type) ?? type;
            var schema = default(JsonNode);
            var typeId = type.GetSchemaTypeId();

            try
            {
                var definesNeeded = defines == null;
                defines ??= new JsonObject();

                var defineContainsType = defines.ContainsKey(typeId);

                var jsonConverter = reflector.JsonSerializerOptions.GetConverter(type);
                if (jsonConverter is IJsonSchemaConverter schemeConverter)
                {
                    // Add placeholder to prevent infinite recursion
                    if (definesNeeded && !defineContainsType)
                        defines[typeId] = new JsonObject { [Type] = Object };

                    // Cloned: a converter may return a node it shares (a static one), and this one gets a parent, a description and $defs.
                    schema = schemeConverter.GetSchema()?.DeepClone()!;

                    foreach (var defType in schemeConverter.GetDefinedTypes())
                    {
                        var defTypeId = defType.GetSchemaTypeId();
                        if (defines.ContainsKey(defTypeId))
                            continue;

                        // Add placeholder to prevent infinite recursion
                        defines[defTypeId] = new JsonObject { [Type] = Object };

                        var def = GetSchema(reflector, defType, defines);
                        if (def != null)
                            defines[defTypeId] = def;
                    }
                }
                else if (TypeUtils.IsDictionary(type))
                {
                    var genericArgs = TypeUtils.GetDictionaryGenericArguments(type);
                    if (genericArgs == null)
                        throw new InvalidOperationException($"Unable to get generic arguments for dictionary type '{type.GetTypeId()}'.");

                    foreach (var genericArgument in genericArgs)
                    {
                        if (TypeUtils.IsPrimitive(genericArgument))
                            continue;

                        var defTypeId = genericArgument.GetSchemaTypeId();
                        if (defines.ContainsKey(defTypeId))
                            continue;

                        var defSchema = GetSchema(reflector, genericArgument, defines);
                        if (defSchema != null)
                            defines[defTypeId] = defSchema;
                    }

                    // Add placeholder to prevent infinite recursion
                    if (definesNeeded && !defineContainsType)
                        defines[typeId] = new JsonObject { [Type] = Object };

                    if (genericArgs.Length >= 2)
                    {
                        // Use the value type's schema for additionalProperties
                        var valueTypeSchema = GetSchema(reflector, genericArgs[1], defines);
                        schema = new JsonObject { [Type] = Object, [AdditionalProperties] = valueTypeSchema };
                    }
                    else
                    {
                        schema = new JsonObject { [Type] = Object, [AdditionalProperties] = true };
                    }
                }
                else
                {
                    // Add placeholder to prevent infinite recursion
                    if (definesNeeded && !defineContainsType)
                        defines[typeId] = new JsonObject { [Type] = Object };

                    schema = GenerateSchemaFromType(reflector, type, defines);
                }

                // Get description from the type if available
                var description = TypeUtils.GetDescription(type);
                if (!string.IsNullOrEmpty(description))
                    schema[Description] = JsonValue.Create(description);

                if (definesNeeded)
                {
                    if (!defineContainsType)
                        defines[typeId] = schema.DeepClone();

                    if (defines.Count > 0)
                        schema[Defs] = defines;
                }
            }
            catch (Exception ex)
            {
                // Handle exceptions and return null or an error message
                return new JsonObject()
                {
                    [Error] = $"Failed to get schema for '{type.GetTypeId()}':\n{ex.Message}\n{ex.StackTrace}\n"
                };
            }

            if (schema == null)
                throw new InvalidOperationException($"Failed to get schema for type '{type.GetTypeId()}'.");

            PostprocessFields(schema);

            if (schema is not JsonObject)
            {
                return new JsonObject()
                {
                    [Error] = $"Unexpected schema type for '{type.GetTypeId()}'. Json Schema type: {schema.GetType().GetTypeId()}"
                };
            }
            return schema;
        }

        /// <summary>
        /// Generates a comprehensive JSON Schema representation for the specified type.
        /// This method provides flexible schema generation supporting both full schema definitions
        /// and compact reference schemas, with intelligent handling of primitive vs complex types.
        ///
        /// Schema Generation Features:
        /// - Type unwrapping: Automatically handles nullable types by unwrapping to underlying type
        /// - Converter integration: Leverages registered JsonConverter implementations for custom schema logic
        /// - Reference optimization: Generates compact $ref schemas for complex types when justRef=true
        /// - Documentation extraction: Includes descriptions from DescriptionAttribute and type metadata
        /// - Error handling: Provides detailed error information for schema generation failures
        /// - Primitive handling: Optimizes schema generation for built-in types
        ///
        /// Schema Modes:
        /// - Full schema (justRef=false): Complete schema definition with all properties and nested types
        /// - Reference schema (justRef=true): Compact $ref pointing to type definition in $defs
        /// - Primitive inline: Primitive types are always inlined regardless of justRef setting
        ///
        /// Generated schemas conform to JSON Schema Draft 2020-12 specification.
        /// </summary>
        /// <param name="reflector">The Reflector instance used for type analysis and converter access.</param>
        /// <param name="type">The Type for which to generate the JSON Schema.</param>
        /// <returns>A JsonNode containing the JSON Schema representation of the specified type.</returns>
        /// <exception cref="InvalidOperationException">Thrown when schema generation fails for the specified type.</exception>
        public JsonNode GetSchemaRef(Reflector reflector, Type type)
        {
            // Handle nullable types
            type = Nullable.GetUnderlyingType(type) ?? type;
            var schema = default(JsonNode);

            try
            {
                var jsonConverter = reflector.JsonSerializerOptions.GetConverter(type);
                if (jsonConverter is IJsonSchemaConverter schemeConverter)
                {
                    schema = schemeConverter.GetSchemaRef()?.DeepClone()!;
                }
                else
                {
                    var typeId = type.GetSchemaTypeId();
                    // The type-id is already firewall-safe (issue #80): its structural delimiters
                    // ( ( ) - . , ) are all legal unescaped in a URI fragment, so no encoding is
                    // needed. Emitting it raw keeps the $defs key (stored raw) byte-identical to
                    // the $ref value — symmetric, no encode/decode asymmetry.
                    schema = new JsonObject
                    {
                        [Ref] = RefValue + typeId
                    };
                }

                // Get description from the type if available
                var description = TypeUtils.GetDescription(type);
                if (!string.IsNullOrEmpty(description))
                    schema[Description] = JsonValue.Create(description);
            }
            catch (Exception ex)
            {
                // Handle exceptions and return null or an error message
                return new JsonObject()
                {
                    [Error] = $"Failed to get schema for '{type.GetTypeId()}':\n{ex.Message}\n{ex.StackTrace}\n"
                };
            }

            if (schema == null)
                throw new InvalidOperationException($"Failed to get schema for type '{type.GetTypeId()}'.");

            PostprocessFields(schema);

            if (schema is not JsonObject)
            {
                return new JsonObject()
                {
                    [Error] = $"Unexpected schema type for '{type.GetTypeId()}'. Json Schema type: {schema.GetType().GetTypeId()}"
                };
            }
            return schema;
        }

        /// <summary>
        /// Generates a comprehensive JSON Schema for method parameters, creating schemas suitable for
        /// dynamic method invocation, API documentation, form generation, and parameter validation.
        /// This method analyzes method signatures and produces schemas that enable type-safe parameter
        /// binding in dynamic execution environments.
        ///
        /// Schema Structure:
        /// - Root object schema with "properties" containing each parameter
        /// - "required" array listing parameters without default values that are not nullable (int?, string?)
        /// - "$defs" section containing complex type definitions to avoid duplication
        /// - Parameter descriptions extracted from DescriptionAttribute annotations
        /// - Proper JSON Schema Draft 2020-12 compliance
        ///
        /// Parameter Analysis:
        /// - A CancellationToken is not an argument: it is left out
        /// - Name extraction: Uses parameter names for schema property keys
        /// - Type resolution: Generates appropriate schemas for each parameter type
        /// - Default value detection: Automatically determines required vs optional parameters
        /// - Documentation: Extracts descriptions from method parameter attributes
        /// - Generic handling: Recursively processes generic type arguments
        ///
        /// Advanced Features:
        /// - Primitive optimization: Inline primitive type schemas for better performance
        /// - Complex type deduplication: Uses $defs to avoid schema repetition
        /// - Recursive type support: Handles nested complex types and their dependencies
        /// - Generic type expansion: Properly handles generic method parameters and constraints
        ///
        /// Use Cases:
        /// - API documentation generation
        /// - Dynamic form creation for method invocation
        /// - Parameter validation in scripting scenarios
        /// - IDE tooling and intellisense support
        /// - Code generation and template systems
        /// </summary>
        /// <param name="reflector">The Reflector instance used for type analysis and schema generation.</param>
        /// <param name="method">The MethodInfo for which to generate the parameter schema.</param>
        /// <param name="justRef">Whether to use compact references for complex types in parameter schemas. Default is false.</param>
        /// <param name="defines">Optional definitions to fill. Do not share it with an output (return) schema: input
        /// definitions drop the required mark of members the deserializer cannot write.</param>
        /// <returns>A JsonNode containing the complete JSON Schema for the method's parameters.</returns>
        /// <exception cref="ArgumentNullException">Thrown when method parameter is null.</exception>
        public JsonNode GetArgumentsSchema(Reflector reflector, MethodInfo method, bool justRef = false, JsonObject? defines = null)
        {
            if (method == null)
                throw new ArgumentNullException(nameof(method));

            var parameters = method.GetParameters().Where(p => !MethodUtils.IsCancellationToken(p)).ToArray();
            if (parameters.Length == 0)
                return new JsonObject { [Type] = Object };

            var types = parameters
                .Select(p => (
                    type: p.ParameterType,
                    name: p.Name ?? throw new InvalidOperationException($"Parameter in method '{method.Name}' has no name."),
                    description: TypeUtils.GetDescription(p),
                    // A nullable parameter without a default is optional too: the binder passes null when it is missing.
                    required: !p.HasDefaultValue && !MethodUtils.IsParameterNullable(p),
                    attributeProvider: (ICustomAttributeProvider?)p));

            // Members the deserializer cannot write are never required in an input schema (see IsMemberRequired).
            var outerScope = _inputSchemaScope;
            _inputSchemaScope = true;
            try
            {
                return GenerateSchema(reflector, types, justRef, defines);
            }
            finally
            {
                _inputSchemaScope = outerScope;
            }
        }

        /// <summary>
        /// Generates a comprehensive JSON Schema for the return type of a method.
        /// This method analyzes method return types and produces schemas that describe the structure
        /// of the returned data, enabling type-safe result handling in dynamic execution environments.
        ///
        /// Schema Structure:
        /// - Root object schema with "properties" containing the "result" property
        /// - "required" array listing the "result" property (for non-void returns)
        /// - "$defs" section containing complex type definitions to avoid duplication
        /// - Return type wrapped as a property named "result"
        /// - Proper JSON Schema Draft 2020-12 compliance
        ///
        /// Schema Generation Features:
        /// - Async unwrapping: Automatically unwraps Task&lt;T&gt; and ValueTask&lt;T&gt; to return schema for T
        /// - Void handling: Returns null for void, Task, and ValueTask (methods with no return value)
        /// - Type resolution: Generates appropriate schemas for complex return types
        /// - Reference optimization: Supports both full schema definitions and compact $ref references
        /// - Documentation: Extracts descriptions from return type attributes
        /// - Proper $defs handling: Complex types are placed in $defs section with $ref references
        ///
        /// Return Type Handling:
        /// - void → null (no return value)
        /// - Task → null (async method with no return value)
        /// - ValueTask → null (async method with no return value)
        /// - Task&lt;string&gt; → object schema with "result" property of type string (unwrapped)
        /// - ValueTask&lt;int&gt; → object schema with "result" property of type int (unwrapped)
        /// - Any other type → object schema with "result" property of that type with $defs support
        ///
        /// Use Cases:
        /// - API documentation generation for response schemas
        /// - Dynamic result type validation
        /// - Code generation and template systems
        /// - AI-driven method understanding and invocation
        /// </summary>
        /// <param name="reflector">The Reflector instance used for type analysis and schema generation.</param>
        /// <param name="methodInfo">The MethodInfo for which to generate the return type schema.</param>
        /// <param name="justRef">Whether to use compact references for complex types. Default is false.</param>
        /// <returns>A JsonNode containing the JSON Schema for the method's return type, or null for void/Task/ValueTask.</returns>
        /// <exception cref="ArgumentNullException">Thrown when methodInfo parameter is null.</exception>
        public JsonNode? GetReturnSchema(Reflector reflector, MethodInfo methodInfo, bool justRef = false, JsonObject? defines = null)
        {
            if (methodInfo == null)
                throw new ArgumentNullException(nameof(methodInfo));

            var returnType = methodInfo.ReturnType;

            // Handle void, Task, and ValueTask - these have no return value
            if (returnType == typeof(void) ||
                returnType == typeof(Task) ||
                returnType == typeof(ValueTask))
                return null;

            // Check if return type is Task<T> or ValueTask<T>
            var isAsyncWrapper = returnType.IsGenericType &&
                (returnType.GetGenericTypeDefinition() == typeof(Task<>) ||
                 returnType.GetGenericTypeDefinition() == typeof(ValueTask<>));

            // Determine if the return type is nullable using MethodUtils
            var isNullable = MethodUtils.IsReturnTypeNullable(methodInfo);

            // Unwrap Task<T>/ValueTask<T> to get the inner T for type resolution
            var unwrappedType = isAsyncWrapper
                ? returnType.GetGenericArguments()[0]
                : returnType;

            // Unwrap Nullable<T> to get the underlying type for type resolution
            var nullableUnderlyingType = Nullable.GetUnderlyingType(unwrappedType);
            if (nullableUnderlyingType != null)
            {
                unwrappedType = nullableUnderlyingType;
            }

            var types = new (Type type, string name, string? description, bool required)[]
            {
                (
                    type: unwrappedType,
                    name: Result,
                    description: null,
                    required: isNullable == false
                )
            };
            return GenerateSchema(reflector, types, justRef, defines);
        }

        /// <summary>
        /// Generates a JSON Schema for a collection of types, typically representing method parameters.
        /// This method constructs a schema object with properties for each type, handling required fields,
        /// </summary>
        /// <param name="reflector"></param>
        /// <param name="types"></param>
        /// <param name="justRef"></param>
        /// <param name="defines">If it is not null, it will be used to fill new definitions without injecting it into the schema. Needed for recursive call case, when need to generate a single top level definitions object.</param>
        /// <returns></returns>
        public JsonNode GenerateSchema(
            Reflector reflector,
            IEnumerable<(Type type, string name, string? description, bool required)> types,
            bool justRef = false,
            JsonObject? defines = null)
            => GenerateSchema(
                reflector,
                types.Select(t => (t.type, t.name, t.description, t.required, attributeProvider: (ICustomAttributeProvider?)null)),
                justRef,
                defines);

        /// <summary>
        /// Overload of <see cref="GenerateSchema(Reflector, IEnumerable{ValueTuple{Type, string, string, bool}}, bool, JsonObject)"/>
        /// that additionally carries the originating <see cref="ICustomAttributeProvider"/> (typically a
        /// <see cref="ParameterInfo"/>) for each entry, so per-member schema attributes such as
        /// <see cref="com.IvanMurzak.ReflectorNet.Json.JsonStringOrObjectAttribute"/> can be honored during
        /// schema generation. Entries with a <c>null</c> attribute provider behave exactly as the 4-tuple overload.
        /// </summary>
        public JsonNode GenerateSchema(
            Reflector reflector,
            IEnumerable<(Type type, string name, string? description, bool required, ICustomAttributeProvider? attributeProvider)> types,
            bool justRef = false,
            JsonObject? defines = null)
        {
            var needToAddDefines = defines == null;
            defines ??= new();

            var properties = new JsonObject();
            var required = new JsonArray();

            // Create a schema object manually
            var schema = new JsonObject
            {
                // [SchemaDraft] = JsonValue.Create(SchemaDraftValue),
                [Type] = Object
            };

            foreach (var parameter in types)
            {
                var parameterSchema = default(JsonNode);
                var isPrimitive = TypeUtils.IsPrimitive(parameter.type);
                if (isPrimitive)
                {
                    // Opt-in: a `string` parameter annotated with [JsonStringOrObject] emits an anyOf of
                    // string + object so callers can pass either a JSON string or a raw JSON object.
                    if ((Nullable.GetUnderlyingType(parameter.type) ?? parameter.type) == typeof(string) &&
                        parameter.attributeProvider != null &&
                        parameter.attributeProvider
                            .GetCustomAttributes(typeof(com.IvanMurzak.ReflectorNet.Json.JsonStringOrObjectAttribute), inherit: true)
                            .Length > 0)
                    {
                        parameterSchema = com.IvanMurzak.ReflectorNet.Json.JsonStringOrObjectAttribute.Schema;
                    }
                    else
                    {
                        parameterSchema = GetSchema(reflector, parameter.type, defines: defines);
                    }
                }
                else
                {
                    parameterSchema = GetSchemaRef(reflector, parameter.type);

                    var typeId = parameter.type.GetSchemaTypeId();
                    if (!defines.ContainsKey(typeId))
                    {
                        var fullSchema = GetSchema(reflector, parameter.type, defines: defines);
                        if (fullSchema == null)
                            continue;
                        defines[typeId] = fullSchema;
                    }
                }

                if (parameterSchema == null)
                    continue;

                properties[parameter.name!] = parameterSchema;

                if (parameterSchema is JsonObject parameterSchemaObject)
                {
                    var propertyDescription = parameter.description;
                    if (!string.IsNullOrEmpty(propertyDescription))
                        parameterSchemaObject[Description] = JsonValue.Create(propertyDescription);
                }

                // Check if the parameter has a default value
                if (parameter.required)
                    required.Add(parameter.name!);

                // Add generic type parameters recursively if any
                foreach (var genericArgument in TypeUtils.GetGenericTypes(parameter.type))
                {
                    if (TypeUtils.IsPrimitive(genericArgument))
                        continue;

                    var typeId = genericArgument.GetSchemaTypeId();
                    if (defines.ContainsKey(typeId))
                        continue;

                    var genericSchema = GetSchema(reflector, genericArgument, defines: defines);
                    if (genericSchema != null)
                        defines[typeId] = genericSchema;
                }
            }

            if (properties.Count > 0)
                schema[Properties] = properties;

            if (defines.Count > 0 && needToAddDefines)
                schema[Defs] = defines;

            if (required.Count > 0)
                schema[Required] = required;

            return schema;
        }
    }
}
