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
        public static string ListObject_ListObject
        (
            [Description("List of objects 1.")]
            GameObjectRefList obj1,
            [Description("List of objects 2.")]
            GameObjectRefList obj2
        )
        {
            return string.Empty;
        }
    }
}
