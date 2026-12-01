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
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using com.IvanMurzak.McpPlugin.Tests;
using com.IvanMurzak.ReflectorNet.Utils;

namespace com.IvanMurzak.ReflectorNet.Tests.Utils
{
    public class LoadedAttributesTests
    {
        const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        [Fact]
        public void BesideAMissingOne_EveryKindOfArgumentIsRead()
        {
            foreach (var assembly in new[] { MissingAttributePlugin.Load(), MissingAttributePlugin.LoadFromBytes() })
            {
                var type = assembly.GetType("Missing.Rich")!;
                Assert.ThrowsAny<IOException>(() => type.GetCustomAttributes(false));

                var read = LoadedAttributes.All<Attribute>(type).Where(x => x.GetType().Name == "RichAttribute").ToArray();
                Assert.Equal(2, read.Length); // the third one's arguments are missing
                object? Of(int index, string name) => read[index].GetType().GetProperty(name) is { } property ? property.GetValue(read[index]) : read[index].GetType().GetField(name)!.GetValue(read[index]);

                Assert.Equal("é", Of(0, "Value"));
                Assert.Equal(typeof(List<>).MakeGenericType(type), Of(0, "Type"));
                Assert.Equal(new[] { "a", null }, (string?[])Of(0, "Texts")!);
                Assert.Equal("High", Of(0, "Level")!.ToString());
                Assert.Equal("Low", Of(0, "Named")!.ToString());
                Assert.Equal(new[] { 1.5, -2 }, (double[])Of(0, "Numbers")!);
                Assert.Equal(typeof(Uri), Of(0, "Other"));
                Assert.Equal("High", Assert.Single((Array)Of(0, "Levels")!)!.ToString());

                Assert.Equal(5L, Of(1, "Value"));
                Assert.Null(Of(1, "Type"));
                Assert.Null(Of(1, "Texts"));
                Assert.Equal(new object[] { 'c', true, (ushort)3 }, (object[])Of(1, "Named")!);
            }
        }

        [Fact]
        public void BesideAMissingOne_AttributesAreInherited()
        {
            var assembly = MissingAttributePlugin.Load();
            Assert.Equal("a base", LoadedAttributes.Get<DescriptionAttribute>(assembly.GetType("Missing.OnDerived")!)?.Description);
            Assert.Null(LoadedAttributes.Get<DescriptionAttribute>(assembly.GetType("Missing.OnDerived")!, inherit: false));
            Assert.Equal("over", LoadedAttributes.Get<JsonPropertyNameAttribute>(assembly.GetType("Missing.Overriding")!.GetProperty("Value")!)?.Name);
        }

        [Fact]
        public void BesideAMissingOne_AnEnumIsWhatItIs()
        {
            var assembly = MissingAttributePlugin.Load();
            var one = assembly.GetType("Missing.OnEnum")!;
            var flags = assembly.GetType("Missing.OnFlags")!;
            Assert.ThrowsAny<IOException>(() => Enum.GetNames(one));

            foreach (var (type, like) in new[] { (one, typeof(LikeOne)), (flags, typeof(LikeFlags)) })
            {
                Assert.Equal(Enum.GetNames(like), EnumUtils.Names(type));
                Assert.Equal(Enum.GetValues(like).Cast<object>().Select(x => (int)x), EnumUtils.Values(type).Select(x => (int)x));
                for (var i = -2; i < 10; i++)
                {
                    Assert.Equal(Enum.ToObject(like, i).ToString(), EnumUtils.Text(Enum.ToObject(type, i)));
                    Assert.Equal(Enum.IsDefined(like, i), EnumUtils.IsDefined(type, Enum.ToObject(type, i)));
                }
                foreach (var text in new[] { "one", "TWO", " Minus ", "a, C", "2", "-1", "x", "", "A,", "99999999999", "A, 4" })
                {
                    var expected = Enum.TryParse(like, text, ignoreCase: true, out var value);
                    Assert.Equal((text, expected), (text, EnumUtils.TryParse(type, text, out var read)));
                    if (expected)
                        Assert.Equal((int)value!, (int)read!);
                }
            }
        }

        enum LikeOne { One = 1, Two, Minus = -1 }
        [Flags] enum LikeFlags { None, A, B, C = 4 }

        // The metadata read here against the runtime's own, for everything that is in some assemblies.
        [Fact]
        public void TheMetadataHasTheAttributesOfTheRuntime()
        {
            var compared = 0;
            foreach (var assembly in new[] { typeof(Reflector).Assembly, typeof(McpPlugin.McpPluginBuilder).Assembly, typeof(LoadedAttributesTests).Assembly, typeof(Uri).Assembly, typeof(object).Assembly })
                foreach (var element in assembly.GetTypes().SelectMany(Elements))
                {
                    var expected = (element is ParameterInfo parameter ? parameter.GetCustomAttributesData() : ((MemberInfo)element).GetCustomAttributesData())
                        .Where(x => !IsPseudo(x.AttributeType)).Select(x => x.AttributeType).ToArray();
                    var records = AttributeMetadata.Read(element);
                    Assert.Equal(expected, records.Select(x => x.Type).ToArray());
                    compared += expected.Length;
                }
            Assert.True(compared > 10000, $"{compared}");
        }

        [Fact]
        public void TheMetadataOfAFileIsThatOfTheAssembly()
        {
            var assembly = typeof(Reflector).Assembly;
            var module = assembly.ManifestModule;
            var data = AttributeMetadata.MetadataOf(File.ReadAllBytes(assembly.Location));
            Assert.Equal(0x424A5342, BitConverter.ToInt32(data, 0));
            Assert.NotEqual(0, new AttributeMetadata(data, module.ModuleVersionId).Count);
            Assert.Equal(0, new AttributeMetadata(data, Guid.NewGuid()).Count); // built again since
        }

        static IEnumerable<ICustomAttributeProvider> Elements(Type type)
        {
            yield return type;
            foreach (var member in type.GetMembers(All))
            {
                if (member is Type)
                    continue;
                yield return member;
                if (member is MethodBase method)
                    foreach (var parameter in method.GetParameters())
                        yield return parameter;
            }
        }

        // In the metadata they are flags.
        static bool IsPseudo(Type type) => type.Namespace == "System.Runtime.InteropServices"
                && type.Name is "InAttribute" or "OutAttribute" or "OptionalAttribute" or "DllImportAttribute" or "PreserveSigAttribute" or "FieldOffsetAttribute" or "MarshalAsAttribute" or "StructLayoutAttribute" or "ComImportAttribute"
            || type.FullName is "System.SerializableAttribute" or "System.NonSerializedAttribute" or "System.Runtime.CompilerServices.TypeForwardedToAttribute";
    }
}
