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
using System.Text.Json.Nodes;
using com.IvanMurzak.ReflectorNet.Json;
using com.IvanMurzak.ReflectorNet.Model;
using com.IvanMurzak.ReflectorNet.Tests.Model;
using com.IvanMurzak.ReflectorNet.Utils;
using Xunit.Abstractions;

namespace com.IvanMurzak.ReflectorNet.Tests.SchemaTests
{
    public class SchemaTests : SchemaTestBase
    {
        public SchemaTests(ITestOutputHelper output) : base(output) { }

        [Fact]
        public void Parameters_Object_Int_Bool()
        {
            var methodInfo = typeof(MethodHelper).GetMethod(nameof(MethodHelper.Object_Int_Bool))!;

            TestMethodInputs_Defines(
                reflector: null,
                methodInfo: methodInfo,
                expectedTypes: typeof(GameObjectRef));

            TestMethodInputs_PropertyRefs(
                reflector: null,
                methodInfo: methodInfo,
                parameterNames: "obj");
        }

        [Fact]
        public void Parameters_ListObject_ListObject()
        {
            var methodInfo = typeof(MethodHelper).GetMethod(nameof(MethodHelper.ListObject_ListObject))!;

            TestMethodInputs_Defines(
                reflector: null,
                methodInfo: methodInfo,
                typeof(GameObjectRef),
                typeof(GameObjectRefList),
                typeof(GameObjectRef),
                typeof(GameObjectRefList));

            TestMethodInputs_PropertyRefs(
                reflector: null,
                methodInfo: methodInfo,
                "obj1",
                "obj2");
        }

        [Fact]
        public void Parameters_StringArray()
        {
            var methodInfo = typeof(MethodHelper).GetMethod(nameof(MethodHelper.StringArray))!;

            TestMethodInputs_Defines(
                reflector: null,
                methodInfo: methodInfo,
                typeof(string[]));

            TestMethodInputs_PropertyRefs(
                reflector: null,
                methodInfo: methodInfo,
                "stringArray");
        }

        [Fact]
        void GameObjectRef()
        {
            var reflector = new Reflector();
            JsonSchemaValidation(typeof(GameObjectRef), reflector);

            reflector.JsonSerializer.AddConverter(new GameObjectRefConverter());
            JsonSchemaValidation(typeof(GameObjectRef), reflector);

            reflector.JsonSerializer.AddConverter(new ObjectRefConverter());
            JsonSchemaValidation(typeof(GameObjectRef), reflector);
        }

        [Fact]
        void MethodData()
        {
            var reflector = new Reflector();

            // it fails without MethodDataConverter
            // JsonSchemaValidation(typeof(MethodData), reflector);

            reflector.JsonSerializer.AddConverter(new MethodDataConverter());
            JsonSchemaValidation(typeof(MethodData), reflector);
        }

        [Fact]
        void ObjectRef()
        {
            var reflector = new Reflector();
            JsonSchemaValidation(typeof(ObjectRef), reflector);

            reflector.JsonSerializer.AddConverter(new ObjectRefConverter());
            JsonSchemaValidation(typeof(ObjectRef), reflector);
        }

        [Fact]
        void MethodInfo()
        {
            var reflector = new Reflector();
            JsonSchemaValidation(typeof(MethodInfo), reflector);

            reflector.JsonSerializer.AddConverter(new MethodInfoConverter());
            JsonSchemaValidation(typeof(MethodInfo), reflector);
        }

        [Fact]
        void JsonPropertyName_Attribute()
        {
            var reflector = new Reflector();
            var schema = JsonSchemaValidation(typeof(ModelWithDifferentFieldsAndProperties), reflector);

            // Validate schema structure
            Assert.NotNull(schema);
            Assert.True(schema.AsObject().ContainsKey(JsonSchema.Properties),
                $"Schema should contain '{JsonSchema.Properties}' property. Available properties: {string.Join(", ", schema.AsObject().Select(x => x.Key))}");

            var properties = schema[JsonSchema.Properties];
            Assert.NotNull(properties);

            // Test each expected property with custom JSON property names
            ValidateIntegerProperty(properties, ModelWithDifferentFieldsAndProperties.IntField);
            ValidateIntegerProperty(properties, ModelWithDifferentFieldsAndProperties.IntFieldNullable);
            ValidateIntegerProperty(properties, ModelWithDifferentFieldsAndProperties.IntProperty);
            ValidateIntegerProperty(properties, ModelWithDifferentFieldsAndProperties.IntPropertyNullable);

            // Test that ignored properties are not present in the schema
            ValidatePropertyNotExists(properties, ModelWithDifferentFieldsAndProperties.IntFieldIgnored);
            ValidatePropertyNotExists(properties, ModelWithDifferentFieldsAndProperties.IntPropertyIgnored);
            ValidatePropertyNotExists(properties, ModelWithDifferentFieldsAndProperties.IntPropertyIgnoredReadOnly);
        }

        private static void ValidateIntegerProperty(JsonNode properties, string propertyName)
        {
            // Validate property exists
            Assert.True(properties.AsObject().ContainsKey(propertyName),
                $"Properties should contain '{propertyName}' property. Available properties: {string.Join(", ", properties.AsObject().Select(x => x.Key))}");

            var propertySchema = properties[propertyName];
            Assert.NotNull(propertySchema);

            // Validate property has type field
            Assert.True(propertySchema.AsObject().ContainsKey(JsonSchema.Type),
                $"Property '{propertyName}' schema should contain '{JsonSchema.Type}' field. Available fields: {string.Join(", ", propertySchema.AsObject().Select(x => x.Key))}");

            var propertyType = propertySchema[JsonSchema.Type];
            Assert.NotNull(propertyType);
            Assert.Equal(JsonSchema.Integer, propertyType.ToString());
        }

        private static void ValidatePropertyNotExists(JsonNode properties, string propertyName)
        {
            // Validate property does not exist
            Assert.False(properties.AsObject().ContainsKey(propertyName),
                $"Properties should NOT contain '{propertyName}' property (it should be ignored). Available properties: {string.Join(", ", properties.AsObject().Select(x => x.Key))}");
        }

        [Fact]
        public void Enum_Schema_Should_Include_All_Enum_Values()
        {
            var reflector = new Reflector();
            var schema = JsonSchemaValidation(typeof(TestEnumWithDescriptions), reflector);

            // Validate that the schema has the correct structure for enums
            Assert.NotNull(schema);
            Assert.True(schema.AsObject().ContainsKey(JsonSchema.Type),
                $"Enum schema should contain '{JsonSchema.Type}' property. Available properties: {string.Join(", ", schema.AsObject().Select(x => x.Key))}");

            // Validate that type is "string"
            var schemaType = schema[JsonSchema.Type];
            Assert.NotNull(schemaType);
            Assert.Equal(JsonSchema.String, schemaType.ToString());

            // Validate that the schema contains an "enum" property
            Assert.True(schema.AsObject().ContainsKey("enum"),
                $"Enum schema should contain 'enum' property. Available properties: {string.Join(", ", schema.AsObject().Select(x => x.Key))}");

            var enumValues = schema["enum"];
            Assert.NotNull(enumValues);
            Assert.True(enumValues is JsonArray, "Enum values should be a JSON array");

            var enumArray = enumValues.AsArray();
            
            // Validate that all enum values are present
            var expectedValues = new[] { "Option1", "Option2", "Option3", "Option4" };
            Assert.Equal(expectedValues.Length, enumArray.Count);

            foreach (var expectedValue in expectedValues)
            {
                var hasValue = enumArray.Any(v => v?.ToString() == expectedValue);
                Assert.True(hasValue, $"Enum schema should contain value '{expectedValue}'. Actual values: {string.Join(", ", enumArray.Select(v => v?.ToString()))}");
            }
        }
    }
}
