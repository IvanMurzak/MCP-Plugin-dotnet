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
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.McpPlugin.Common.Model;
using MissingAttributes;

#pragma warning disable CS0169, CS0414, CS0649

namespace Missing
{
    // Attributes of the plugin, with every kind of argument
    public enum Level : byte { Low = 1, High = 200 }

    [AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
    public class RichAttribute : Attribute
    {
        public RichAttribute(object? value, Type? type, string[]? texts, Level level) { Value = value; Type = type; Texts = texts; Level = level; }
        public object? Value { get; }
        public Type? Type { get; }
        public string[]? Texts { get; }
        public Level Level { get; }
        public object? Named;
        public double[]? Numbers { get; set; }
        public Type? Other { get; set; }
        public Level[]? Levels { get; set; }
    }

    [Miss]
    [Rich("é", typeof(List<Rich>), new[] { "a", null! }, Level.High, Named = Level.Low, Numbers = new[] { 1.5, -2 }, Other = typeof(Uri), Levels = new[] { Level.High })]
    [Rich(5L, null, null, Level.Low, Named = new object[] { 'c', true, (ushort)3 })]
    [Rich(MissingEnum.A, typeof(MissingType), null, Level.Low)]
    public class Rich { }

    [Description("a base")] public class DescribedBase { }
    [Miss] public class OnDerived : DescribedBase { }

    public class OverriddenBase { [JsonPropertyName("over")] public virtual int Value { get; set; } }
    public class Overriding : OverriddenBase { [Miss] public override int Value { get; set; } }

    [Miss, Description("a marked type")]
    public class OnType { public int X { get; set; } public OnType? Next { get; set; } }

    public class OnMembers
    {
        [Miss, Description("a marked property")] public int A { get; set; }
        [Miss, JsonPropertyName("renamed")] public int B { get; set; }
        [Miss, JsonIgnore] public int Ignored { get; set; }
        [Miss, Obsolete] public int Old { get; set; }
        [Miss, JsonRequired] public int Needed { get; set; }
        [Miss, Description("a marked field")] public string? Field;
        [Miss, JsonInclude] public int Kept { get; private set; }
        [Miss, JsonConverter(typeof(Doubled))] public int D { get; set; }
        [Miss, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Z { get; set; }
        [Miss] public int ReadOnly => 7;
        [Miss] public required string Must { get; set; }
        [Miss] public int? N { get; set; }
    }

    public class Doubled : JsonConverter<int>
    {
        public override int Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.GetInt32() * 2;
        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value / 2);
    }

    [Miss] public record OnRecord([Miss] int X, [property: Miss, JsonPropertyName("why")] string? Y = "none");

    public class OnConstructor
    {
        public OnConstructor() { }
        [Miss, JsonConstructor] public OnConstructor(int x) => X = x < 0 ? throw new ArgumentException("x is negative") : x;
        public int X { get; }
    }

    [Miss] public struct OnStruct { public int X; }

    [Miss, JsonConverter(typeof(OnConverterConverter))] public class OnConverter { public string? Text; }

    public class OnConverterConverter : JsonConverter<OnConverter>
    {
        public override OnConverter Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => new() { Text = reader.GetString() };
        public override void Write(Utf8JsonWriter writer, OnConverter value, JsonSerializerOptions options) => writer.WriteStringValue(value.Text);
    }

    // What System.Text.Json makes of them
    [Miss] public class WithRest { public int X { get; set; } [JsonExtensionData] public Dictionary<string, JsonElement>? Rest { get; set; } }
    [Miss] public record WithDefault(int X, OnEnum? Kind = OnEnum.Two);
    public class WithNullable { [Miss, JsonConverter(typeof(Doubled))] public int? D { get; set; } }
    public class Throwing { [Miss] public int X => throw new InvalidOperationException("boom"); }
    [Miss, JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)] public class Strict { public required int X { get; set; } }
    [Miss] public interface IBase { int A { get; } }
    [Miss] public interface IDerived : IBase { int B { get; } }
    public class Derived : IDerived { public int A => 1; public int B => 2; }
    public class Base { [JsonInclude] private int Secret = 9; public int B1 { get; set; } public int F1; }
    [Miss] public class Ordered : Base { public int D1 { get; set; } public int F2; }
    [Miss] public class Cyclic { public int X { get; set; } public Cyclic? Self { get; set; } public List<Cyclic>? All { get; set; } }
    public class WithMissingMember { public MissingType? Value { get; set; } }

    [Miss]
    public class Told : IJsonOnDeserializing, IJsonOnDeserialized, IJsonOnSerializing, IJsonOnSerialized
    {
        public string Log { get; set; } = "";
        public void OnDeserializing() => Log += "a";
        public void OnDeserialized() => Log += "b";
        public void OnSerializing() => Log += "c";
        public void OnSerialized() => Log += "d";
    }

    [Miss] public enum OnEnum { One = 1, [Miss] Two, Minus = -1 }
    [Miss, Flags] public enum OnFlags { None, A, B, C = 4 }

    public class Holder { public OnType? Inner { get; set; } public List<OnRecord>? Records { get; set; } public OnEnum Enum { get; set; } }

    [Miss, AiToolType]
    public class Tools
    {
        [AiTool("on-type")] public string OnType(OnType value) => $"{value.X} {value.Next?.X}";
        [AiTool("on-members")] public string OnMembers(OnMembers value) => $"{value.A} {value.B} {value.Ignored} {value.Needed} {value.Field} {value.Kept} {value.D} {value.Must} {value.N}";
        [AiTool("on-record")] public string OnRecord(OnRecord value) => $"{value.X} {value.Y}";
        [AiTool("on-constructor")] public string OnConstructor(OnConstructor value) => $"{value.X}";
        [AiTool("on-struct")] public string OnStruct(OnStruct? value) => $"{value?.X}";
        [AiTool("on-converter")] public string OnConverter(OnConverter value) => value.Text!;
        [AiTool("on-enum")] public string OnEnum(OnEnum value, OnFlags flags = OnFlags.B) => $"{(int)value} {(int)flags}";
        [AiTool("holder")] public string Holder(Holder value) => $"{value.Inner!.X} {value.Records![0].X} {(int)value.Enum}";
        [AiTool("results")] public Holder Results() => new() { Inner = new OnType { X = 1 }, Records = new() { new OnRecord(2, null) }, Enum = Missing.OnEnum.Two };
        [AiTool("result-members")] public OnMembers ResultMembers() => new() { A = 1, B = 2, Ignored = 3, Needed = 4, D = 10, Must = "m" };
        [AiTool("flags")] public OnFlags Flags() => OnFlags.A | OnFlags.C;

        [Miss, AiTool("on-method"), Description("a marked method")]
        [AiSkillBody("the body"), AiSkillDescription("of the skill")]
        public string OnMethod(
            [Miss, Description("a marked parameter")] int a,
            [Miss, RequestID] string requestId,
            [Miss] string? nullable,
            [Miss] decimal price = 1.5m,
            [Miss] OnEnum e = Missing.OnEnum.Two,
            [Miss] string text = "x")
            => $"{a} {requestId} {nullable ?? "null"} {price.ToString(System.Globalization.CultureInfo.InvariantCulture)} {(int)e} {text}";

        [Miss, AiTool("nullable-result")] public string? NullableResult() => null;
        [Miss, AiTool("nullable-async")] public Task<string?> NullableAsync() => Task.FromResult<string?>(null);

        // These need it themselves
        [AiTool("needs-parameter")] public string NeedsParameter(MissingType value) => "";
        [AiTool("needs-result")] public MissingType? NeedsResult() => null;
        [Miss, AiTool("needs-list")] public string NeedsList(List<MissingType> value) => "";
    }

    [Miss, AiPromptType]
    public class Prompts
    {
        [Miss, AiPrompt(Name = "prompt"), Description("a marked prompt")]
        public string Prompt([Miss, Description("what")] OnType value, [Miss] int count = 2) => $"{value.X} {count}";
    }

    [Miss, AiResourceType]
    public class Resources
    {
        [Miss, AiResource(Name = "resource", Route = "missing://{id}", ListResources = nameof(List))]
        public ResponseResourceContent[] Get(string uri, [Miss] string id) => new[] { ResponseResourceContent.CreateText(uri, id) };
        [Miss] public ResponseListResource[] List() => Array.Empty<ResponseListResource>();
    }

    [Miss, AiSkillType]
    public static class Skills
    {
        [Miss, AiSkill("missing-skill", "d")] public const string Text = "text";
        [Miss, AiSkill("missing-skill-property", "d")] public static string Property => "made";
    }
}
