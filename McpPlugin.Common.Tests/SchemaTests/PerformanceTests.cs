/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

using com.IvanMurzak.ReflectorNet.Tests.Model;
using Xunit.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;
using com.IvanMurzak.ReflectorNet.Utils;
using com.IvanMurzak.ReflectorNet.Model;

namespace com.IvanMurzak.ReflectorNet.Tests.SchemaTests
{
    public class PerformanceTests : BaseTest
    {
        public PerformanceTests(ITestOutputHelper output) : base(output) { }

        [Fact]
        public void Reflector_Introspection_Tests()
        {
            // Arrange
            var reflector = new Reflector();
            var testType = typeof(GameObjectRef);

            // Act - Test introspection capabilities
            var schema = testType.GetSchema(reflector);
            var typeId = testType.GetTypeId();

            // Assert
            Assert.NotNull(schema);
            Assert.NotNull(typeId);
            Assert.Equal("com.IvanMurzak.ReflectorNet.Tests.Model.GameObjectRef", typeId);

            _output.WriteLine($"Type: {testType.GetTypeId()}");
            _output.WriteLine($"Schema: {schema}");
            _output.WriteLine($"TypeId: {typeId}");
        }

        [Fact]
        public void TypeUtils_Integration_Tests()
        {
            var reflector = new Reflector();

            // Test type resolution
            var stringType = TypeUtils.GetType("System.String");
            Assert.Equal(typeof(string), stringType);

            var gameObjectRefType = TypeUtils.GetType(typeof(GameObjectRef).GetTypeId()!);
            Assert.Equal(typeof(GameObjectRef), gameObjectRefType);

            // Test default value generation
            var defaultInt = reflector.GetDefaultValue(typeof(int));
            Assert.Equal(0, defaultInt);

            var defaultString = reflector.GetDefaultValue(typeof(string));
            Assert.Null(defaultString);

            _output.WriteLine("TypeUtils integration tests passed");
        }

        [Fact]
        public void JsonUtils_Comprehensive_Tests()
        {
            var reflector = new Reflector();

            // Arrange
            var testObject = new GameObjectRefList
            {
                new GameObjectRef { instanceID = 1, name = "Test1" },
                new GameObjectRef { instanceID = 2, name = "Test2" }
            };

            // Act - Test JsonUtils functionality
            var serializedJson = reflector.JsonSerializer.Serialize(testObject);
            var deserializedObject = reflector.JsonSerializer.Deserialize<GameObjectRefList>(serializedJson);

            var schema = reflector.GetSchema(typeof(GameObjectRefList));
            var argumentsSchema = reflector.GetArgumentsSchema(
                typeof(MethodHelper).GetMethod(nameof(MethodHelper.ListObject_ListObject))!);

            // Assert
            Assert.NotNull(serializedJson);
            Assert.NotNull(deserializedObject);
            Assert.Equal(testObject.Count, deserializedObject.Count);
            Assert.NotNull(schema);
            Assert.NotNull(argumentsSchema);

            _output.WriteLine($"Serialized JSON length: {serializedJson.Length}");
            _output.WriteLine($"Schema properties count: {schema.AsObject().Count}");
            _output.WriteLine($"Arguments schema: {argumentsSchema}");
        }

        [Fact]
        public void MethodDataRef_Construction_From_MethodInfo()
        {
            var reflector = new Reflector();

            // Arrange
            var methodInfo = typeof(TestClass).GetMethod(nameof(TestClass.ListOfRefs_ReturnString))!;

            // Act
            var methodDataRef = new MethodData(reflector, methodInfo);

            // Assert
            Assert.Equal(typeof(TestClass).Namespace, methodDataRef.Namespace);
            Assert.Equal(nameof(TestClass), methodDataRef.TypeName);
            Assert.Equal(nameof(TestClass.ListOfRefs_ReturnString), methodDataRef.MethodName);
            Assert.Equal(methodInfo.IsPublic, methodDataRef.IsPublic);
            Assert.Equal(methodInfo.IsStatic, methodDataRef.IsStatic);
            Assert.Equal(methodInfo.ReturnType.GetTypeId(), methodDataRef.ReturnType);
            Assert.NotNull(methodDataRef.ReturnSchema);
            Assert.NotNull(methodDataRef.InputParametersSchema);
            Assert.Single(methodDataRef.InputParametersSchema); // Logs parameter

            _output.WriteLine($"MethodDataRef created for: {methodDataRef}");
        }
    }
}
