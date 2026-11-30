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
using com.IvanMurzak.ReflectorNet.Model;
using com.IvanMurzak.ReflectorNet.Tests.Model;
using com.IvanMurzak.ReflectorNet.Utils;
using Xunit.Abstractions;

namespace com.IvanMurzak.ReflectorNet.Tests.SchemaTests
{
    public class SchemaCustomJsonConverterTests : SchemaTestBase
    {
        public SchemaCustomJsonConverterTests(ITestOutputHelper output) : base(output)
        {
        }

        [Fact]
        void GameObjectRef()
        {
            var reflector = new Reflector();
            reflector.JsonSerializer.AddConverter(new GameObjectRefConverter());
            reflector.JsonSerializer.AddConverter(new ObjectRefConverter());

            JsonSchemaValidation(typeof(GameObjectRef), reflector);

            // JsonUtils.RemoveConverter<GameObjectRefConverter>();
            // JsonUtils.RemoveConverter<ObjectRefConverter>();
        }
    }
}
