/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

using System.Reflection;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.ReflectorNet
{
    public partial class MethodWrapper
    {
        public static MethodWrapper Create(Reflector reflector, ILogger? logger, MethodInfo methodInfo)
        {
            return methodInfo.IsStatic
                ? new MethodWrapper(reflector, logger, methodInfo)
                : new MethodWrapper(reflector, logger, methodInfo.DeclaringType!, methodInfo);
        }
        public static MethodWrapper CreateFromInstance(Reflector reflector, ILogger? logger, object targetInstance, MethodInfo methodInfo)
        {
            return methodInfo.IsStatic
                ? new MethodWrapper(reflector, logger, methodInfo)
                : new MethodWrapper(reflector, logger, targetInstance, methodInfo);
        }
    }
}
