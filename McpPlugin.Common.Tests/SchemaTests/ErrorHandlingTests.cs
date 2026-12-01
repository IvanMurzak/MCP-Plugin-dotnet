/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

using com.IvanMurzak.ReflectorNet.Model;
using com.IvanMurzak.ReflectorNet.Tests.Model;
using Xunit.Abstractions;
using System;
using System.Text.Json;

namespace com.IvanMurzak.ReflectorNet.Tests.SchemaTests
{
    public class ErrorHandlingTests : BaseTest
    {
        public ErrorHandlingTests(ITestOutputHelper output) : base(output) { }

        [Fact]
        public void MethodPointerRef_ToString_Formatting()
        {
            // Test without namespace
            var methodRef1 = new MethodRef
            {
                TypeName = "TestClass",
                MethodName = "TestMethod"
            };
            var toString1 = methodRef1.ToString();
            Assert.Equal("TestClass.TestMethod()", toString1);

            // Test with namespace
            var methodRef2 = new MethodRef
            {
                Namespace = "TestNamespace",
                TypeName = "TestClass",
                MethodName = "TestMethod"
            };
            var toString2 = methodRef2.ToString();
            Assert.Equal("TestNamespace.TestClass.TestMethod()", toString2);

            // Test with parameters
            var methodRef3 = new MethodRef
            {
                Namespace = "TestNamespace",
                TypeName = "TestClass",
                MethodName = "TestMethod",
                InputParameters = new System.Collections.Generic.List<MethodRef.Parameter>
                {
                    new() { TypeName = "System.String", Name = "param1" },
                    new() { TypeName = "System.Int32", Name = "param2" }
                }
            };
            var toString3 = methodRef3.ToString();
            Assert.Contains("TestNamespace.TestClass.TestMethod(", toString3);
            Assert.Contains("System.String param1", toString3);
            Assert.Contains("System.Int32 param2", toString3);

            _output.WriteLine("MethodPointerRef ToString formatting tests passed");
        }
    }
}
