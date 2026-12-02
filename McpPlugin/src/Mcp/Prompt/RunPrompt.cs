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
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using com.IvanMurzak.ReflectorNet.Utils;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.McpPlugin
{
    /// <summary>
    /// Provides functionality to execute methods dynamically, supporting both static and instance methods.
    /// Allows for parameter passing by position or by name, with support for default parameter values.
    /// </summary>
    public partial class RunPrompt : MethodWrapper, IRunPrompt
    {
        public bool Enabled { get; set; } = true;
        public string Name { get; protected set; }
        public string? Title { get; protected set; }
        public Role Role { get; protected set; }
        public MethodInfo Method => _methodInfo;

        private readonly AsyncLocal<string?> _requestId = new AsyncLocal<string?>();

        /// <summary>The id of the request that runs on the current async flow (one runner runs several at once).</summary>
        protected string? RequestID { get => _requestId.Value; set => _requestId.Value = value; }

        /// <summary>
        /// Initializes the Prompt with the target method information.
        /// </summary>
        /// <param name="type">The type containing the static method.</param>
        public static RunPrompt CreateFromStaticMethod(Reflector reflector, string name, ILogger? logger, MethodInfo methodInfo, string? title = null, bool? enabled = null)
            => new RunPrompt(reflector, name, logger, methodInfo)
            {
                Title = title,
                Enabled = enabled ?? true
            };

        /// <summary>
        /// Initializes the Prompt with the target instance method information.
        /// </summary>
        /// <param name="targetInstance">The instance of the object containing the method.</param>
        /// <param name="methodInfo">The MethodInfo of the instance method to execute.</param>
        public static RunPrompt CreateFromInstanceMethod(Reflector reflector, ILogger? logger, string name, object targetInstance, MethodInfo methodInfo, string? title = null, bool? enabled = null)
            => new RunPrompt(reflector, name, logger, targetInstance, methodInfo)
            {
                Title = title,
                Enabled = enabled ?? true
            };

        /// <summary>
        /// Initializes the Prompt with the target instance method information.
        /// </summary>
        /// <param name="targetInstance">The instance of the object containing the method.</param>
        /// <param name="methodInfo">The MethodInfo of the instance method to execute.</param>
        public static RunPrompt CreateFromClassMethod(Reflector reflector, string name, ILogger? logger, Type classType, MethodInfo methodInfo, string? title = null, bool? enabled = null)
            => new RunPrompt(reflector, name, logger, classType, methodInfo)
            {
                Title = title,
                Enabled = enabled ?? true
            };

        public RunPrompt(Reflector reflector, string name, ILogger? logger, MethodInfo methodInfo) : base(reflector, logger, methodInfo)
        {
            Name = name;
            Role = GetFirstAiPromptAttribute(methodInfo)?.Role ?? Role.User;
        }

        public RunPrompt(Reflector reflector, string name, ILogger? logger, object targetInstance, MethodInfo methodInfo) : base(reflector, logger, targetInstance, methodInfo)
        {
            Name = name;
            Role = GetFirstAiPromptAttribute(methodInfo)?.Role ?? Role.User;
        }

        public RunPrompt(Reflector reflector, string name, ILogger? logger, Type classType, MethodInfo methodInfo) : base(reflector, logger, classType, methodInfo)
        {
            Name = name;
            Role = GetFirstAiPromptAttribute(methodInfo)?.Role ?? Role.User;
        }

        // Plural overload: tolerates methods carrying BOTH [AiPrompt] and the legacy [McpPluginPrompt]
        // subclass alias without raising AmbiguousMatchException, returning the first instance found.
        private static AiPromptAttribute? GetFirstAiPromptAttribute(MethodInfo methodInfo)
            => LoadedAttributes.Get<AiPromptAttribute>(methodInfo, inherit: false);

        protected override object? GetParameterValue(Reflector reflector, ParameterInfo paramInfo, object? value)
        {
            if (LoadedAttributes.Has<RequestIDAttribute>(paramInfo))
            {
                _logger?.LogTrace("Injecting RequestID parameter: {RequestID}", RequestID);
                return RequestID;
            }
            return FixEnumConversion(paramInfo, base.GetParameterValue(reflector, paramInfo, value));
        }
        protected override object? GetParameterValue(Reflector reflector, ParameterInfo paramInfo, IReadOnlyDictionary<string, object?>? namedParameters)
        {
            if (LoadedAttributes.Has<RequestIDAttribute>(paramInfo))
            {
                _logger?.LogTrace("Injecting RequestID parameter: {RequestID}", RequestID);
                return RequestID;
            }
            return FixEnumConversion(paramInfo, base.GetParameterValue(reflector, paramInfo, namedParameters));
        }
        protected override object? GetDefaultParameterValue(Reflector reflector, ParameterInfo methodParameter)
        {
            if (LoadedAttributes.Has<RequestIDAttribute>(methodParameter))
            {
                _logger?.LogTrace("Injecting RequestID parameter: {RequestID}", RequestID);
                return RequestID;
            }
            return FixEnumConversion(methodParameter, base.GetDefaultParameterValue(reflector, methodParameter));
        }

        // What was sent for the parameters, told from an ArgumentException of the method itself, which an async one throws unwrapped.
        private sealed class InvalidArgumentsException : ArgumentException
        {
            public InvalidArgumentsException(ArgumentException refusal) : base(refusal.Message, refusal) { }
        }

        protected override object?[]? BuildParameters(object?[]? parameters)
        {
            try { return base.BuildParameters(parameters); }
            catch (ArgumentException ex) { throw new InvalidArgumentsException(ex); }
        }

        protected override object?[]? BuildParameters(Reflector reflector, IReadOnlyDictionary<string, object?>? namedParameters)
        {
            try { return base.BuildParameters(reflector, namedParameters); }
            catch (ArgumentException ex) { throw new InvalidArgumentsException(ex); }
        }

        private object? FixEnumConversion(ParameterInfo paramInfo, object? value)
        {
            if (value != null)
            {
                var paramType = paramInfo.ParameterType;
                var underlyingType = Nullable.GetUnderlyingType(paramType) ?? paramType;

                if (underlyingType.IsEnum && value.GetType() != underlyingType)
                {
                    return Enum.ToObject(underlyingType, value);
                }
            }
            return value;
        }

        /// <summary>
        /// Executes the target static method with the provided arguments.
        /// </summary>
        /// <param name="requestId">The unique identifier for this request.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <param name="parameters">The arguments to pass to the method.</param>
        /// <returns>The result of the method execution, or null if the method is void.</returns>
        public async Task<ResponseGetPrompt> Run(string requestId, CancellationToken cancellationToken = default, params object?[] parameters)
        {
            var validationResult = ValidateRunParameters(requestId, parameters);
            if (validationResult != null)
                return validationResult;

            RequestID = requestId;
            try
            {
                var description = LoadedAttributes.Get<DescriptionAttribute>(Method)?.Description;

                // Invoke the method (static or instance)
                // ConfigureAwait(true): keeps the previous behaviour for a host that calls this directly from its (engine) main thread,
                // where the result processing after host code may need that thread. Hub calls arrive without a context.
                var result = await Invoke(cancellationToken, parameters).ConfigureAwait(true);
                if (result == null)
                    return ResponseGetPrompt.Error($"[Error] No result returned").SetRequestID(requestId);

                if (result is ResponseGetPrompt response)
                    return response.SetRequestID(requestId);

                return ResponseGetPrompt.Success(
                    PromptResultText.From(result, _reflector, _logger),
                    role: Role.Assistant,
                    description: description).SetRequestID(requestId);
            }
            catch (InvalidArgumentsException ex)
            {
                var errorMessage = $"Parameter validation failed for prompt '{Name ?? Method?.Name}': {ex.Message}";
                _logger?.LogWarning(ex, errorMessage);
                return ResponseGetPrompt.Error(errorMessage, ResponseErrorKind.BadRequest).SetRequestID(requestId);
            }
            catch (TargetParameterCountException ex)
            {
                var errorMessage = $"Parameter count mismatch for prompt '{Name ?? Method?.Name}'. Expected {Method?.GetParameters().Length} parameters, but received {parameters?.Length}";
                _logger?.LogWarning(ex, errorMessage);
                return ResponseGetPrompt.Error(errorMessage, ResponseErrorKind.BadRequest).SetRequestID(requestId);
            }
            catch (Exception ex) when (ToolCallCancellation.IsCallCancelled(ex))
            {
                return Cancelled(requestId);
            }
            catch (Exception ex)
            {
                var errorMessage = $"Prompt execution failed for '{Name ?? Method?.Name}': {(ex.InnerException ?? ex).Message}";
                _logger?.LogError(ex, $"{errorMessage}\n{ex.StackTrace}");
                return ResponseGetPrompt.Error(errorMessage, ResponseErrorKind.Internal).SetRequestID(requestId);
            }
        }

        /// <summary>
        /// Executes the target method with named parameters.
        /// Missing parameters will be filled with their default values or the type's default value if no default is defined.
        /// </summary>
        /// <param name="requestId">The unique identifier for this request.</param>
        /// <param name="namedParameters">A dictionary mapping parameter names to their values.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>The result of the method execution, or null if the method is void.</returns>
        public async Task<ResponseGetPrompt> Run(string requestId, IReadOnlyDictionary<string, JsonElement>? namedParameters, CancellationToken cancellationToken = default)
        {
            var validationResult = ValidateRunParameters(requestId, namedParameters);
            if (validationResult != null)
                return validationResult;

            RequestID = requestId;
            try
            {
                var finalParameters = ConvertNamedParameters(namedParameters);
                var description = LoadedAttributes.Get<DescriptionAttribute>(Method)?.Description;

                // Invoke the method (static or instance)
                // ConfigureAwait(true): keeps the previous behaviour for a host that calls this directly from its (engine) main thread,
                // where the result processing after host code may need that thread. Hub calls arrive without a context.
                var result = await InvokeDict(finalParameters, cancellationToken).ConfigureAwait(true);
                if (result == null)
                    return ResponseGetPrompt.Error($"[Error] No result returned").SetRequestID(requestId);

                if (result is ResponseGetPrompt response)
                    return response.SetRequestID(requestId);

                return ResponseGetPrompt.Success(
                        PromptResultText.From(result, _reflector, _logger),
                        role: GetFirstAiPromptAttribute(Method)?.Role ?? Role.User,
                        description: description)
                    .SetRequestID(requestId);
            }
            catch (InvalidArgumentsException ex)
            {
                var errorMessage = $"Parameter validation failed for prompt '{Name ?? Method?.Name}': {ex.Message}";
                _logger?.LogWarning(ex, errorMessage);
                return ResponseGetPrompt.Error(errorMessage, ResponseErrorKind.BadRequest).SetRequestID(requestId);
            }
            catch (Exception ex) when (ToolCallCancellation.IsCallCancelled(ex))
            {
                return Cancelled(requestId);
            }
            catch (Exception ex)
            {
                var errorMessage = $"Prompt execution failed for '{Name ?? Method?.Name}': {(ex.InnerException ?? ex).Message}";
                _logger?.LogError(ex, $"{errorMessage}\n{ex.StackTrace}");
                return ResponseGetPrompt.Error(errorMessage, ResponseErrorKind.Internal).SetRequestID(requestId);
            }
        }

        private ResponseGetPrompt Cancelled(string requestId)
        {
            _logger?.LogInformation("Prompt '{prompt}' stopped: its caller cancelled the request.", Name);
            // BadRequest, as a cancelled tool call: not our fault, so the manager logs it as a warning, not an error.
            return ResponseGetPrompt.Error($"Prompt '{Name}' was cancelled: the caller went away.", ResponseErrorKind.BadRequest).SetRequestID(requestId);
        }

        /// <summary>
        /// Validates common parameters for prompt execution.
        /// </summary>
        /// <param name="requestId">The request identifier to validate.</param>
        /// <param name="parameters">Additional parameters for context.</param>
        /// <returns>An error response if validation fails, null if validation passes.</returns>
        private ResponseGetPrompt? ValidateRunParameters(string requestId, object? parameters = null)
        {
            if (string.IsNullOrWhiteSpace(requestId))
            {
                var errorMessage = $"Request ID cannot be null or empty for prompt '{Name ?? Method?.Name}'";
                _logger?.LogWarning(errorMessage);
                return ResponseGetPrompt.Error(errorMessage, ResponseErrorKind.BadRequest);
            }

            if (Method == null)
            {
                var errorMessage = $"Method information is not available for prompt '{Name}'";
                _logger?.LogError(errorMessage);
                return ResponseGetPrompt.Error(errorMessage).SetRequestID(requestId);
            }

            // Validate method is accessible
            if (!Method.IsPublic && !Method.IsFamily)
            {
                var errorMessage = $"Method '{Method.Name}' in prompt '{Name}' is not accessible (must be public or protected)";
                _logger?.LogError(errorMessage);
                return ResponseGetPrompt.Error(errorMessage).SetRequestID(requestId);
            }

            return null; // Validation passed
        }

        /// <summary>
        /// Converts named parameters from JsonElement dictionary to object dictionary with improved error handling.
        /// </summary>
        /// <param name="namedParameters">The named parameters to convert.</param>
        /// <returns>A dictionary with object values.</returns>
        private Dictionary<string, object?>? ConvertNamedParameters(IReadOnlyDictionary<string, JsonElement>? namedParameters)
        {
            if (namedParameters == null)
                return null;

            try
            {
                return namedParameters.ToDictionary(
                    keySelector: kvp => kvp.Key,
                    elementSelector: kvp => (object?)kvp.Value);
            }
            catch (Exception ex)
            {
                throw new InvalidArgumentsException(new ArgumentException($"Failed to convert named parameters: {ex.Message}", ex));
            }
        }
    }
}
