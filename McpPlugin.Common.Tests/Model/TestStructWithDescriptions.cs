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
using System.ComponentModel;

namespace com.IvanMurzak.ReflectorNet.Tests.Model
{
    /// <summary>
    /// Test struct with Description attributes for testing schema generation.
    /// </summary>
    [Description("A test struct with various member types and descriptions.")]
    public struct TestStructWithDescriptions
    {
        [Description("X coordinate of the point.")]
        public float X;

        [Description("Y coordinate of the point.")]
        public float Y;

        [Description("Whether this point is valid.")]
        public bool IsValid { get; set; }

        // Constructor
        public TestStructWithDescriptions(float x, float y)
        {
            X = x;
            Y = y;
            IsValid = true;
        }
    }
}
