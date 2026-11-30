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
using com.IvanMurzak.ReflectorNet;

namespace com.IvanMurzak.McpPlugin
{
    public class AiToolTypeAttribute : Attribute { }

    public class AiToolAttribute : Attribute
    {
        public AiToolAttribute(string name, string? title = null) { }
    }

    public class AiSkillTypeAttribute : Attribute { }

    public class AiSkillAttribute : Attribute
    {
        public AiSkillAttribute(string name, string? description = null) { }
    }

    public interface IReflectorModule
    {
        int Order { get; }
        void Configure(IReflectorModuleContext ctx);
    }

    public interface IReflectorModuleContext
    {
        Reflector Reflector { get; }
    }
}
