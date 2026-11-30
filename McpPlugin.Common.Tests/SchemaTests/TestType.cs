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
using com.IvanMurzak.ReflectorNet.Model;
using com.IvanMurzak.ReflectorNet.Utils;
using Xunit.Abstractions;

namespace com.IvanMurzak.ReflectorNet.Tests.SchemaTests
{
    public partial class TestType : BaseTest
    {
        public TestType(ITestOutputHelper output) : base(output) { }

        [Fact]
        public void Generic_Logs()
        {
            var type = typeof(Logs);
            var genericTypes = TypeUtils.GetGenericTypes(type).ToList();

            _output.WriteLine($"Generic types for {type.GetTypeId()}: {string.Join(", ", genericTypes.Select(t => t.GetTypeId()))}");

            Assert.NotEmpty(genericTypes);

            Assert.Contains(typeof(LogEntry), genericTypes);

            Assert.Equal(1, genericTypes.Count(x => x == typeof(LogEntry)));
        }
        [Fact]
        public void Generic_List_Logs()
        {
            var type = typeof(List<Logs>);
            var genericTypes = TypeUtils.GetGenericTypes(type).ToList();

            _output.WriteLine($"Generic types for {type.GetTypeId()}: {string.Join(", ", genericTypes.Select(t => t.GetTypeId()))}");

            Assert.NotEmpty(genericTypes);

            Assert.Contains(typeof(Logs), genericTypes);
            Assert.Contains(typeof(LogEntry), genericTypes);

            Assert.Equal(1, genericTypes.Count(x => x == typeof(Logs)));
            Assert.Equal(1, genericTypes.Count(x => x == typeof(LogEntry)));
        }

        [Fact]
        public void Generic_List_LogEntry()
        {
            var type = typeof(List<LogEntry>);
            var genericTypes = TypeUtils.GetGenericTypes(type).ToList();

            _output.WriteLine($"Generic types for {type.GetTypeId()}: {string.Join(", ", genericTypes.Select(t => t.GetTypeId()))}");

            Assert.NotEmpty(genericTypes);

            Assert.Contains(typeof(LogEntry), genericTypes);

            Assert.Equal(1, genericTypes.Count(x => x == typeof(LogEntry)));
        }

        void TestTypeSanitize(Type type)
        {
            var typeName = TypeUtils.Sanitize(type);
            Assert.Equal(type, TypeUtils.GetType(typeName));
        }

        [Fact]
        public void GetTypeName_OuterAssembly()
        {
            TestTypeSanitize(typeof(OuterAssembly.Model.ParentClass));
            TestTypeSanitize(typeof(OuterAssembly.Model.ParentClass.NestedClass));
        }
    }
}
