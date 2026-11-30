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
using com.IvanMurzak.ReflectorNet.Tests.Model;
using com.IvanMurzak.ReflectorNet.Model;
using com.IvanMurzak.ReflectorNet.Utils;
using Xunit.Abstractions;
using com.IvanMurzak.ReflectorNet.Json;

namespace com.IvanMurzak.ReflectorNet.Tests.SchemaTests
{
    public partial class TestDescription : BaseTest
    {
        public TestDescription(ITestOutputHelper output) : base(output) { }

        [Fact]
        public void PropertyDescriptionOfCustomType()
        {
            var reflector = new Reflector();

            TestClassMembersDescription(typeof(GameObjectRef), reflector);
            TestClassMembersDescription(typeof(GameObjectRefList), reflector);
            TestClassMembersDescription(typeof(List<GameObjectRef>), reflector);
            TestClassMembersDescription(typeof(GameObjectRef[]), reflector);
        }

        [Fact]
        public void PropertyDescriptionOfTestClassWithDescriptions()
        {
            var reflector = new Reflector();

            // Test a class with various types of members and descriptions
            TestClassMembersDescription(typeof(TestClassWithDescriptions), reflector);
        }

        [Fact]
        public void PropertyDescriptionOfCollectionWithDescriptions()
        {
            var reflector = new Reflector();

            // Test collection classes with descriptions - but only for complex types
            TestClassMembersDescription(typeof(TestCollectionWithDescription), reflector);

            // For List<TestClassWithDescriptions>, just test schema generation
            var listComplexSchema = reflector.GetSchema(typeof(List<TestClassWithDescriptions>));
            Assert.NotNull(listComplexSchema);
            _output.WriteLine($"List<TestClassWithDescriptions> schema: {listComplexSchema}");
        }

        [Fact]
        public void PropertyDescriptionOfReflectorNetModels()
        {
            var reflector = new Reflector();
            reflector.JsonSerializer.AddConverter(new MethodDataConverter());

            // Test MethodPointerRef and MethodDataRef which have Description attributes
            TestClassMembersDescription(typeof(MethodRef), reflector);
            TestClassMembersDescription(typeof(MethodData), reflector);

            // MethodRef and Logs use custom converters with descriptions
            // Let's test their schema generation separately
            var serializedMemberSchema = reflector.GetSchema(typeof(MethodRef));
            Assert.NotNull(serializedMemberSchema);
            _output.WriteLine($"MethodRef schema: {serializedMemberSchema}");

            var serializedMemberListSchema = reflector.GetSchema(typeof(Logs));
            Assert.NotNull(serializedMemberListSchema);
            _output.WriteLine($"Logs schema: {serializedMemberListSchema}");
        }

        [Fact]
        public void PropertyDescriptionOfArrayTypes()
        {
            var reflector = new Reflector();

            // Test complex array types that have members to inspect
            TestClassMembersDescription(typeof(GameObjectRef[]), reflector);
            TestClassMembersDescription(typeof(TestClassWithDescriptions[]), reflector);

            // For primitive arrays, just test schema generation
            var stringArraySchema = reflector.GetSchema(typeof(string[]));
            Assert.NotNull(stringArraySchema);
            _output.WriteLine($"string[] schema: {stringArraySchema}");

            var intArraySchema = reflector.GetSchema(typeof(int[]));
            Assert.NotNull(intArraySchema);
            _output.WriteLine($"int[] schema: {intArraySchema}");
        }

        [Fact]
        public void PropertyDescriptionOfGenericCollections()
        {
            var reflector = new Reflector();

            // Test generic collections - but only ones that contain complex types
            TestClassMembersDescription(typeof(List<GameObjectRef>), reflector);
            TestClassMembersDescription(typeof(List<TestClassWithDescriptions>), reflector);

            // For primitive collections, just test schema generation
            var listStringSchema = reflector.GetSchema(typeof(List<string>));
            Assert.NotNull(listStringSchema);
            _output.WriteLine($"List<string> schema: {listStringSchema}");

            var listIntSchema = reflector.GetSchema(typeof(List<int>));
            Assert.NotNull(listIntSchema);
            _output.WriteLine($"List<int> schema: {listIntSchema}");

            var dictionarySchema = reflector.GetSchema(typeof(Dictionary<string, int>));
            Assert.NotNull(dictionarySchema);
            _output.WriteLine($"Dictionary<string, int> schema: {dictionarySchema}");
        }

        [Fact]
        public void PropertyDescriptionOfPrimitiveTypes()
        {
            var reflector = new Reflector();

            // Primitive types don't have members to test, but we can test schema generation
            var stringSchema = reflector.GetSchema(typeof(string));
            Assert.NotNull(stringSchema);
            _output.WriteLine($"String schema: {stringSchema}");

            var intSchema = reflector.GetSchema(typeof(int));
            Assert.NotNull(intSchema);
            _output.WriteLine($"Int schema: {intSchema}");

            var boolSchema = reflector.GetSchema(typeof(bool));
            Assert.NotNull(boolSchema);
            _output.WriteLine($"Bool schema: {boolSchema}");

            var doubleSchema = reflector.GetSchema(typeof(double));
            Assert.NotNull(doubleSchema);
            _output.WriteLine($"Double schema: {doubleSchema}");
        }

        [Fact]
        public void PropertyDescriptionOfNullableTypes()
        {
            var reflector = new Reflector();

            // Nullable types also don't have members to test, but we can test schema generation
            var nullableIntSchema = reflector.GetSchema(typeof(int?));
            Assert.NotNull(nullableIntSchema);
            _output.WriteLine($"Nullable int schema: {nullableIntSchema}");

            var nullableBoolSchema = reflector.GetSchema(typeof(bool?));
            Assert.NotNull(nullableBoolSchema);
            _output.WriteLine($"Nullable bool schema: {nullableBoolSchema}");

            var nullableDateTimeSchema = reflector.GetSchema(typeof(DateTime?));
            Assert.NotNull(nullableDateTimeSchema);
            _output.WriteLine($"Nullable DateTime schema: {nullableDateTimeSchema}");
        }

        [Fact]
        public void ClassLevelDescription()
        {
            var reflector = new Reflector();

            // Test that class-level descriptions are properly captured
            var schema = reflector.GetSchema(typeof(GameObjectRef));
            Assert.NotNull(schema);

            var description = schema[JsonSchema.Description]?.ToString();
            Assert.NotNull(description);
            Assert.Contains("Find GameObject", description);

            _output.WriteLine($"GameObjectRef class description: {description}");
        }

        [Fact]
        public void ClassLevelDescriptionForTestClass()
        {
            var reflector = new Reflector();

            // Test class-level description for our test class
            var schema = reflector.GetSchema(typeof(TestClassWithDescriptions));
            Assert.NotNull(schema);

            var description = schema[JsonSchema.Description]?.ToString();
            Assert.NotNull(description);
            Assert.Contains("Test class with various member types", description);

            _output.WriteLine($"TestClassWithDescriptions class description: {description}");
        }

        [Fact]
        public void MissingDescriptionsHandledGracefully()
        {
            var reflector = new Reflector();

            // Create a simple class without descriptions to test graceful handling
            var schema = reflector.GetSchema(typeof(string));
            Assert.NotNull(schema);

            // Primitive types might not have descriptions, that's OK
            _output.WriteLine($"String schema: {schema}");
        }

        [Fact]
        public void PropertyDescriptionOfStructTypes()
        {
            var reflector = new Reflector();

            // Test struct types with descriptions
            TestClassMembersDescription(typeof(TestStructWithDescriptions), reflector);
            TestClassMembersDescription(typeof(TestStructWithDescriptions[]), reflector);
            TestClassMembersDescription(typeof(List<TestStructWithDescriptions>), reflector);
        }

        [Fact]
        public void PropertyDescriptionOfEnumTypes()
        {
            var reflector = new Reflector();

            // Test enum types with descriptions
            TestClassMembersDescription(typeof(TestEnumWithDescriptions), reflector);
            TestClassMembersDescription(typeof(TestEnumWithDescriptions[]), reflector);
        }

        [Fact]
        public void StructLevelDescription()
        {
            var reflector = new Reflector();

            // Test that struct-level descriptions are properly captured
            var schema = reflector.GetSchema(typeof(TestStructWithDescriptions));
            Assert.NotNull(schema);

            var description = schema[JsonSchema.Description]?.ToString();
            Assert.NotNull(description);
            Assert.Contains("test struct", description);

            _output.WriteLine($"TestStructWithDescriptions description: {description}");
        }

        [Fact]
        public void EnumLevelDescription()
        {
            var reflector = new Reflector();

            // Test that enum-level descriptions are properly captured
            var schema = reflector.GetSchema(typeof(TestEnumWithDescriptions));
            Assert.NotNull(schema);

            // For enums, the schema might be different - let's just verify it generates
            _output.WriteLine($"TestEnumWithDescriptions schema: {schema}");
        }

        [Fact]
        public void NestedTypesWithDescriptions()
        {
            var reflector = new Reflector();

            // Test nested complex types
            TestClassMembersDescription(typeof(List<List<GameObjectRef>>), reflector);
            TestClassMembersDescription(typeof(Dictionary<string, GameObjectRef>), reflector);
            TestClassMembersDescription(typeof(Dictionary<string, List<TestClassWithDescriptions>>), reflector);
        }

        [Fact]
        public void PropertyDescriptionWithBindingFlags()
        {
            var reflector = new Reflector();

            // Test with different binding flags to include non-public members
            TestClassMembersDescription(
                type: typeof(TestClassWithDescriptions),
                reflector: reflector,
                bindingFlags: System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        }

        [Fact]
        public void ValidateSpecificDescriptionContent()
        {
            var reflector = new Reflector();

            // Test that specific descriptions are correctly applied to schema properties
            var schema = reflector.GetSchema(typeof(GameObjectRef));
            Assert.NotNull(schema);

            var properties = schema[JsonSchema.Properties]?.AsObject();
            Assert.NotNull(properties);

            // Check instanceID property description
            var instanceIdProperty = properties["instanceID"];
            Assert.NotNull(instanceIdProperty);
            var instanceIdDescription = instanceIdProperty[JsonSchema.Description]?.ToString();
            Assert.NotNull(instanceIdDescription);
            Assert.Contains("instanceID", instanceIdDescription);
            Assert.Contains("Priority: 1", instanceIdDescription);

            // Check path property description
            var pathProperty = properties["path"];
            Assert.NotNull(pathProperty);
            var pathDescription = pathProperty[JsonSchema.Description]?.ToString();
            Assert.NotNull(pathDescription);
            Assert.Contains("path", pathDescription);
            Assert.Contains("Priority: 2", pathDescription);

            _output.WriteLine($"instanceID description: {instanceIdDescription}");
            _output.WriteLine($"path description: {pathDescription}");
        }

        [Fact]
        public void DescriptionInheritanceFromBaseType()
        {
            var reflector = new Reflector();

            // Test that descriptions work with inheritance
            TestClassMembersDescription(typeof(MethodData), reflector); // inherits from MethodPointerRef
        }

        void NoEmptyOrNullDescriptions(Reflector reflector, IEnumerable<Type> types)
        {
            foreach (var type in types)
            {
                var schema = reflector.GetSchema(type);

                var descriptions = JsonSchema.FindAllProperties(schema, JsonSchema.Description);

                if (descriptions.Count == 0)
                    continue;

                _output.WriteLine($"Check type: {type.GetTypeShortName()}");
                _output.WriteLine($"Found {descriptions.Count} description(s) in the schema:");

                foreach (var property in descriptions)
                {
                    _output.WriteLine($"- Path: {property?.GetPath()}\n        {property}\n");
                    Assert.NotNull(property);
                    Assert.NotNull(property.ToString());
                    Assert.NotEmpty(property.ToString());
                }
            }
        }

        [Fact]
        public void NoEmptyOrNullDescriptions_AllNonStaticReflectorModelTypes()
        {
            var reflector = new Reflector();
            NoEmptyOrNullDescriptions(reflector, TestUtils.Types.AllNonStaticReflectorModelTypes);
        }
        [Fact]
        public void NoEmptyOrNullDescriptions_AllBaseNonStaticTypes()
        {
            var reflector = new Reflector();
            NoEmptyOrNullDescriptions(reflector, TestUtils.Types.AllBaseNonStaticTypes);
        }
    }
}
