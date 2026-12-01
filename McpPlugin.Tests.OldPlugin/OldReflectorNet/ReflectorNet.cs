/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

namespace com.IvanMurzak.ReflectorNet
{
    public class Reflector
    {
        public Registry Converters { get; } = new Registry();
        public Utils.JsonSerializer JsonSerializer { get; } = new Utils.JsonSerializer();

        public class Registry
        {
            public void Add(Converter.IReflectionConverter converter) { }
        }
    }
}

namespace com.IvanMurzak.ReflectorNet.Utils
{
    public class JsonSerializer
    {
        public string Serialize(object? data, System.Text.Json.JsonSerializerOptions? options = null) => "old";
    }
}

namespace com.IvanMurzak.ReflectorNet.Converter
{
    public interface IReflectionConverter { }
    public class GenericReflectionConverter<T> : IReflectionConverter { }
}

namespace com.IvanMurzak.ReflectorNet.Model
{
    public class SerializedMember { }
    public class MarkAttribute : System.Attribute { }
}
