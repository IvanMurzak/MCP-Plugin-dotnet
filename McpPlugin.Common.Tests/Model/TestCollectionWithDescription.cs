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
using System.ComponentModel;

namespace com.IvanMurzak.ReflectorNet.Tests.Model
{
    [Description("A collection class that inherits from List for description testing.")]
    public class TestCollectionWithDescription : List<string>
    {
        [Description("Additional metadata field for this collection.")]
        public string CollectionName { get; set; } = "TestCollection";

        [Description("Maximum capacity for this collection.")]
        public int MaxCapacity = 100;
    }
}
