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
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.McpPlugin
{
    /// <summary>
    /// Provides functionality to execute methods dynamically, supporting both static and instance methods.
    /// Allows for parameter passing by position or by name, with support for default parameter values.
    /// </summary>
    public partial class RunResourceContent : MethodWrapper, IRunResourceContent
    {
        /// <summary>
        /// Initializes the Command with the target method information.
        /// </summary>
        /// <param name="type">The type containing the static method.</param>
        public static RunResourceContent CreateFromStaticMethod(Reflector reflector, ILogger? logger, MethodInfo methodInfo)
            => new RunResourceContent(reflector, logger, methodInfo);

        /// <summary>
        /// Initializes the Command with the target instance method information.
        /// </summary>
        /// <param name="targetInstance">The instance of the object containing the method.</param>
        /// <param name="methodInfo">The MethodInfo of the instance method to execute.</param>
        public static RunResourceContent CreateFromInstanceMethod(Reflector reflector, ILogger? logger, object targetInstance, MethodInfo methodInfo)
            => new RunResourceContent(reflector, logger, targetInstance, methodInfo);

        /// <summary>
        /// Initializes the Command with the target instance method information.
        /// </summary>
        /// <param name="targetInstance">The instance of the object containing the method.</param>
        /// <param name="methodInfo">The MethodInfo of the instance method to execute.</param>
        public static RunResourceContent CreateFromClassMethod(Reflector reflector, ILogger? logger, Type targetType, MethodInfo methodInfo)
            => new RunResourceContent(reflector, logger, targetType, methodInfo);

        public RunResourceContent(Reflector reflector, ILogger? logger, MethodInfo methodInfo) : base(reflector, logger, methodInfo) { }
        public RunResourceContent(Reflector reflector, ILogger? logger, object targetInstance, MethodInfo methodInfo) : base(reflector, logger, targetInstance, methodInfo) { }
        public RunResourceContent(Reflector reflector, ILogger? logger, Type targetType, MethodInfo methodInfo) : base(reflector, logger, targetType, methodInfo) { }

        /// <summary>
        /// Executes the target static method with the provided arguments.
        /// </summary>
        /// <param name="parameters">The arguments to pass to the method.</param>
        /// <returns>The result of the method execution, or null if the method is void.</returns>
        public async Task<ResponseResourceContent[]> Run(params object?[] parameters)
        {
            // ConfigureAwait(true): keeps the previous behaviour for a host that calls this directly from its (engine) main thread,
            // where the result processing after host code may need that thread. Hub calls arrive without a context.
            var result = await Invoke(parameters).ConfigureAwait(true);

            if (_logger?.IsEnabled(LogLevel.Trace) ?? false)
                _logger.LogTrace("Result: {result}", result.ToJson(_reflector));

            return result as ResponseResourceContent[] ?? throw new InvalidOperationException($"The method did not return a valid {nameof(ResponseResourceContent)}[]. Instead returned {result?.GetType().GetTypeShortName()}.");
        }

        /// <summary>
        /// Executes the target method with named parameters.
        /// Missing parameters will be filled with their default values or the type's default value if no default is defined.
        /// </summary>
        /// <param name="namedParameters">A dictionary mapping parameter names to their values.</param>
        /// <returns>The result of the method execution, or null if the method is void.</returns>
        public Task<ResponseResourceContent[]> Run(IDictionary<string, object?>? namedParameters) => RunWith(default, namedParameters);

        /// <summary><see cref="Run(IDictionary{string, object?}?)"/> with the token of the request.</summary>
        internal async Task<ResponseResourceContent[]> RunWith(CancellationToken cancellationToken, IDictionary<string, object?>? namedParameters)
        {
            // ConfigureAwait(true): keeps the previous behaviour for a host that calls this directly from its (engine) main thread,
            // where the result processing after host code may need that thread. Hub calls arrive without a context.
            var result = await InvokeDict((IReadOnlyDictionary<string, object?>?)namedParameters, cancellationToken).ConfigureAwait(true);

            if (_logger?.IsEnabled(LogLevel.Trace) ?? false)
                _logger.LogTrace("Result: {result}", result.ToJson(_reflector));

            return result as ResponseResourceContent[] ?? throw new InvalidOperationException($"The method did not return a valid {nameof(ResponseResourceContent)}[]. Instead returned {result?.GetType().GetTypeShortName()}.");
        }
    }
}
