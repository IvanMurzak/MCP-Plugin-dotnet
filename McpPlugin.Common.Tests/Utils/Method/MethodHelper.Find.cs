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
using com.IvanMurzak.ReflectorNet.Tests.Model;

namespace com.IvanMurzak.ReflectorNet.Tests
{
    public static partial class MethodHelper
    {
        public static string Object_Int_Bool
        (
            [Description("GameObject reference.")]
            GameObjectRef obj,
            [Description("Integer parameter.")]
            int integer = 0,
            [Description("Boolean parameter.")]
            bool boolean = false
        )
        {
            return string.Empty;
        }
    }
}
