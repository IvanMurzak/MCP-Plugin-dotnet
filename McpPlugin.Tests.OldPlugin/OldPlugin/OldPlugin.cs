/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

using System.Collections.Generic;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.ReflectorNet;
using com.IvanMurzak.ReflectorNet.Converter;
using com.IvanMurzak.ReflectorNet.Model;

#pragma warning disable CS0169, CS0649, CS8618

namespace Old
{
    // Types that cannot load without the object layer
    public class Money { }
    public class MoneyConverter : GenericReflectionConverter<Money> { }
    public class RicherMoneyConverter : MoneyConverter { public class Nested { } }
    public class ConverterByInterface : IReflectionConverter { }
    public class MemberList : List<SerializedMember> { }
    public class MatrixList : List<SerializedMember[,]> { }
    public class NestedList : Dictionary<int, List<SerializedMember[]>> { }
    public unsafe class FunctionList : List<delegate*<int, SerializedMember>[]> { }
    public class Constrained<T> where T : SerializedMember { }

    // Types that need each other
    public class WithDto : GenericReflectionConverter<WithDto.Dto> { public class Dto { } }
    public class OtherDto : WithDto.Dto { }
    public class CycleA : GenericReflectionConverter<CycleB> { }
    public class CycleB : List<CycleA> { }
    public class CycleC : CycleB { }
    // A removed type nested in one that is still there
    public class RegistryBase : Reflector.Registry { }
    public class RegistryDerived : RegistryBase { }

    // Types that can
    public class SelfReferring : List<SelfReferring> { }
    public class OtherMatrixList<T> : Dictionary<int[,], T[]> { }
    public unsafe class OtherFunctionList : List<delegate*<int, string>[]> { }
    public class WithFields { public SerializedMember Member; public List<SerializedMember> Members; }
    public struct StructWithField { public SerializedMember Member; }
    public class Outer { public class NestedConverter : GenericReflectionConverter<Money> { } }

    [AiToolType]
    public class Tools
    {
        SerializedMember _member;
        static SerializedMember s_member;
        class NestedConverter : GenericReflectionConverter<Money> { }

        [AiTool("old-clean", "t")] public string Clean(int a) => "clean " + a;
        [AiTool("old-static", "t")] public static string Static() => "static";
        [AiTool("old-removed-parameter", "t")] public string RemovedParameter(SerializedMember member) => "";
        [AiTool("old-removed-result", "t")] public SerializedMember? RemovedResult() => null;
        [AiTool("old-removed-argument", "t")] public string RemovedArgument(List<SerializedMember> members) => "";
        [AiTool("old-removed-body", "t")] public string RemovedBody() { new Reflector().Converters.Add(new MoneyConverter()); return "body"; }
        [AiTool("old-removed-member", "t")] public string RemovedMember(WithFields value) => "deep";
    }

    [AiToolType]
    public class AttributeTools
    {
        [AiTool("old-removed-attribute", "t")] public string Attribute([Mark] int a) => "a";
        [AiTool("old-beside-attribute", "t")] public string Beside() => "b";
    }

    public class NoDefaultConstructorModule : IReflectorModule
    {
        public NoDefaultConstructorModule(int _) { }
        public int Order => 3;
        public void Configure(IReflectorModuleContext ctx) { }
    }

    public class NoFileModule : IReflectorModule
    {
        public int Order => 4;
        public void Configure(IReflectorModuleContext ctx) => System.IO.File.ReadAllText("no-such-file.json");
    }

    [AiToolType]
    public class ToolsOfRemovedBase : GenericReflectionConverter<Money>
    {
        [AiTool("old-removed-base", "t")] public string Base() => "base";
    }

    [AiSkillType]
    public static class Skills
    {
        [AiSkill("old-skill", "d")] public const string Text = "text";
        [AiSkill("old-removed-skill", "d")] public static string Removed => Make();
        static string Make() { new Reflector().Converters.Add(new MoneyConverter()); return "made"; }
    }

    public class RemovedMemberModule : IReflectorModule
    {
        public int Order => 1;
        public void Configure(IReflectorModuleContext ctx) => ctx.Reflector.Converters.Add(new MoneyConverter());
    }

    public class JsonModule : IReflectorModule
    {
        public int Order => 2;
        public static string? Ran;
        public void Configure(IReflectorModuleContext ctx) => Ran = ctx.Reflector.JsonSerializer.Serialize(5);
    }
}
