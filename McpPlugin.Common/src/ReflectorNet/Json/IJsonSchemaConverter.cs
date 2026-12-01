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
using System.Text.Json.Nodes;

namespace com.IvanMurzak.ReflectorNet.Json
{
    public interface IJsonSchemaConverter
    {
        string Id { get; }
        JsonNode GetSchema();
        JsonNode GetSchemaRef();
        IEnumerable<Type> GetDefinedTypes();
    }
}
