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
using com.IvanMurzak.ReflectorNet.OuterAssembly.Model;
using Xunit.Abstractions;

namespace com.IvanMurzak.ReflectorNet.Tests.ReflectorTests
{
    // ============================================================
    // CreateInstance Tests
    // ============================================================
    public class CreateInstanceTests : BaseTest
    {
        public interface INotInstantiable { }
        public abstract class NotInstantiable { }
        enum TestEnum { First = 0, Second = 1, Third = 2 }

        public CreateInstanceTests(ITestOutputHelper output) : base(output) { }

        [Fact]
        public void Int_ReturnsZero()
        {
            var reflector = new Reflector();
            Assert.Equal(0, reflector.CreateInstance(typeof(int)));
        }

        [Fact]
        public void Generic_Int_ReturnsZero()
        {
            var reflector = new Reflector();
            var result = reflector.CreateInstance<int>();
            Assert.Equal(0, (object)result);
        }

        [Fact]
        public void Bool_ReturnsFalse()
        {
            var reflector = new Reflector();
            Assert.Equal(false, reflector.CreateInstance(typeof(bool)));
        }

        [Fact]
        public void String_ReturnsEmptyString()
        {
            var reflector = new Reflector();
            Assert.Equal(string.Empty, reflector.CreateInstance(typeof(string)));
        }

        [Fact]
        public void DateTime_ReturnsMinValue()
        {
            var reflector = new Reflector();
            Assert.Equal(DateTime.MinValue, reflector.CreateInstance(typeof(DateTime)));
        }

        [Fact]
        public void Guid_ReturnsEmpty()
        {
            var reflector = new Reflector();
            Assert.Equal(Guid.Empty, reflector.CreateInstance(typeof(Guid)));
        }

        [Fact]
        public void CustomClass_ReturnsNewInstance()
        {
            var reflector = new Reflector();
            var result = reflector.CreateInstance(typeof(ParentClass.NestedClass));
            Assert.NotNull(result);
            Assert.IsType<ParentClass.NestedClass>(result);
        }

        [Fact]
        public void Generic_CustomClass_ReturnsNewInstance()
        {
            var reflector = new Reflector();
            var result = reflector.CreateInstance<ParentClass.NestedClass>();
            Assert.NotNull(result);
        }

        [Fact]
        public void NullableInt_UnwrapsToInt_ReturnsZero()
        {
            var reflector = new Reflector();
            // Nullable<T> is unwrapped to T before instance creation
            var result = reflector.CreateInstance(typeof(int?));
            Assert.Equal(0, result);
        }

        [Fact]
        public void Array_ReturnsEmptyArray()
        {
            var reflector = new Reflector();
            var result = reflector.CreateInstance(typeof(int[]));
            Assert.NotNull(result);
            var arr = Assert.IsType<int[]>(result);
            Assert.Empty(arr);
        }

        [Fact]
        public void ListOfString_ReturnsEmptyList()
        {
            var reflector = new Reflector();
            var result = reflector.CreateInstance(typeof(List<string>));
            Assert.NotNull(result);
            Assert.IsType<List<string>>(result);
        }

        [Fact]
        public void Enum_ReturnsFirstValue()
        {
            var reflector = new Reflector();
            var result = reflector.CreateInstance(typeof(TestEnum));
            Assert.Equal(TestEnum.First, result);
        }

        [Fact]
        public void Interface_ThrowsException()
        {
            var reflector = new Reflector();
            Assert.ThrowsAny<Exception>(() =>
                reflector.CreateInstance(typeof(INotInstantiable)));
        }

        [Fact]
        public void AbstractClass_ThrowsException()
        {
            var reflector = new Reflector();
            Assert.ThrowsAny<Exception>(() =>
                reflector.CreateInstance(typeof(NotInstantiable)));
        }

        [Fact]
        public void MultipleInstances_AreDistinctObjects()
        {
            var reflector = new Reflector();
            var a = reflector.CreateInstance<ParentClass.NestedClass>();
            var b = reflector.CreateInstance<ParentClass.NestedClass>();
            Assert.NotNull(a);
            Assert.NotNull(b);
            Assert.False(ReferenceEquals(a, b));
        }
    }

    // ============================================================
    // GetDefaultValue Tests
    // ============================================================
    public class GetDefaultValueTests : BaseTest
    {
        enum SampleEnum { Zero = 0, One = 1 }

        public GetDefaultValueTests(ITestOutputHelper output) : base(output) { }

        [Fact]
        public void Int_ReturnsZero()
        {
            var reflector = new Reflector();
            Assert.Equal(0, reflector.GetDefaultValue(typeof(int)));
        }

        [Fact]
        public void Generic_Int_ReturnsZero()
        {
            var reflector = new Reflector();
            var result = reflector.GetDefaultValue<int>();
            Assert.Equal(0, (object)result);
        }

        [Fact]
        public void Bool_ReturnsFalse()
        {
            var reflector = new Reflector();
            Assert.Equal(false, reflector.GetDefaultValue(typeof(bool)));
        }

        [Fact]
        public void Float_ReturnsZero()
        {
            var reflector = new Reflector();
            Assert.Equal(0f, reflector.GetDefaultValue(typeof(float)));
        }

        [Fact]
        public void Long_ReturnsZero()
        {
            var reflector = new Reflector();
            Assert.Equal(0L, reflector.GetDefaultValue(typeof(long)));
        }

        [Fact]
        public void String_ReturnsNull()
        {
            var reflector = new Reflector();
            Assert.Null(reflector.GetDefaultValue(typeof(string)));
        }

        [Fact]
        public void CustomClass_ReturnsNull()
        {
            var reflector = new Reflector();
            Assert.Null(reflector.GetDefaultValue(typeof(ParentClass.NestedClass)));
        }

        [Fact]
        public void NullableInt_UnwrapsAndReturnsDefaultInt()
        {
            var reflector = new Reflector();
            // Nullable<int> is unwrapped to int, then default(int) = 0
            Assert.Equal(0, reflector.GetDefaultValue(typeof(int?)));
        }

        [Fact]
        public void Enum_ReturnsDefaultEnumValue()
        {
            var reflector = new Reflector();
            // Enum is a value type → Activator.CreateInstance → default (first = 0)
            var result = reflector.GetDefaultValue(typeof(SampleEnum));
            Assert.Equal((object)(SampleEnum)0, result);
        }

        [Fact]
        public void Generic_String_ReturnsNull()
        {
            var reflector = new Reflector();
            Assert.Null(reflector.GetDefaultValue<string>());
        }
    }

    // ============================================================
    // GetSerializableFields / GetSerializableProperties via Reflector Tests
    // ============================================================
    public class GetSerializableMembersViaReflectorTests : BaseTest
    {
        public GetSerializableMembersViaReflectorTests(ITestOutputHelper output) : base(output) { }

        [Fact]
        public void GetSerializableFields_CustomClass_ContainsPublicField()
        {
            var reflector = new Reflector();
            var fields = reflector.GetSerializableFields(typeof(ParentClass.NestedClass))?.ToList();
            Assert.NotNull(fields);
            Assert.Contains(fields, f => f.Name == nameof(ParentClass.NestedClass.NestedField));
        }

        [Fact]
        public void GetSerializableProperties_CustomClass_ContainsPublicProperty()
        {
            var reflector = new Reflector();
            var props = reflector.GetSerializableProperties(typeof(ParentClass.NestedClass))?.ToList();
            Assert.NotNull(props);
            Assert.Contains(props, p => p.Name == nameof(ParentClass.NestedClass.NestedProperty));
        }

        [Fact]
        public void GetSerializableFields_PrimitiveType_ReturnsNull()
        {
            var reflector = new Reflector();
            // PrimitiveReflectionConverter returns null for fields
            var fields = reflector.GetSerializableFields(typeof(int));
            Assert.Null(fields);
        }

        [Fact]
        public void GetSerializableProperties_PrimitiveType_ReturnsNull()
        {
            var reflector = new Reflector();
            // PrimitiveReflectionConverter returns null for properties
            var props = reflector.GetSerializableProperties(typeof(int));
            Assert.Null(props);
        }

        [Fact]
        public void GetSerializableFields_PublicOnly_FewerThanAllFields()
        {
            var reflector = new Reflector();
            var all = reflector.GetSerializableFields(typeof(ParentClass.NestedClass),
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.ToList();
            var pubOnly = reflector.GetSerializableFields(typeof(ParentClass.NestedClass),
                BindingFlags.Public | BindingFlags.Instance)?.ToList();

            Assert.NotNull(all);
            Assert.NotNull(pubOnly);
            Assert.True(pubOnly.Count <= all.Count);
        }

        [Fact]
        public void GetSerializableProperties_PublicOnly_FewerOrEqualThanAll()
        {
            var reflector = new Reflector();
            var all = reflector.GetSerializableProperties(typeof(ParentClass.NestedClass),
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.ToList();
            var pubOnly = reflector.GetSerializableProperties(typeof(ParentClass.NestedClass),
                BindingFlags.Public | BindingFlags.Instance)?.ToList();

            Assert.NotNull(all);
            Assert.NotNull(pubOnly);
            Assert.True(pubOnly.Count <= all.Count);
        }

        [Fact]
        public void GetSerializableFields_String_ReturnsNull()
        {
            var reflector = new Reflector();
            var fields = reflector.GetSerializableFields(typeof(string));
            Assert.Null(fields);
        }

        [Fact]
        public void GetSerializableProperties_String_ReturnsNull()
        {
            var reflector = new Reflector();
            var props = reflector.GetSerializableProperties(typeof(string));
            Assert.Null(props);
        }
    }
}
