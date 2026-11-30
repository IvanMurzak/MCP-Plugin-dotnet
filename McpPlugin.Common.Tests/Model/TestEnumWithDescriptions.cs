/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

using System.ComponentModel;

namespace com.IvanMurzak.ReflectorNet.Tests.Model
{
    [Description("A test enum with descriptions for each value.")]
    public enum TestEnumWithDescriptions
    {
        [Description("The first option.")]
        Option1 = 1,

        [Description("The second option.")]
        Option2 = 2,

        [Description("The third option with a longer description that spans multiple words.")]
        Option3 = 3,

        // No description for this one
        Option4 = 4
    }
}
