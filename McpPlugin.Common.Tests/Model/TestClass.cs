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
    public class TestClass
    {
        public const string CustomDescriptionA = "CustomDescriptionA";
        public const string CustomDescriptionB = "CustomDescriptionB";

        public void NoParameters_ReturnVoid()
        {
            // This method does nothing
        }

        public bool NoParameters_ReturnBool()
        {
            return true;
        }

        public string ListOfRefs_ReturnString
        (
            [Description(CustomDescriptionA)]
            GameObjectRefList gameObjectDiffs
        )
        {
            return "GameObjectRefList";
        }
    }
}
