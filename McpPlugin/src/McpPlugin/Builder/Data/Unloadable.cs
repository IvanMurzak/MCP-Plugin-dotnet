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
using com.IvanMurzak.ReflectorNet.Utils;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.McpPlugin
{
    internal static class Unloadable
    {
        /// <summary>Registers one tool, prompt or resource; one that needs a type that cannot be loaded does not take the others with it.</summary>
        public static void Skip(ILogger? logger, string name, Action register)
        {
            try
            {
                register();
            }
            catch (Exception ex) when (AssemblyUtils.IsLoadFailure(ex))
            {
                logger?.LogWarning("'{Name}' is not registered: it needs '{Missing}', which cannot be loaded.", name, AssemblyUtils.MissingName(ex));
            }
        }
    }
}
