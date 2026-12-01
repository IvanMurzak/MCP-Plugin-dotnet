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
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet.Utils;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.ReflectorNet
{
    public partial class MethodWrapper
    {
        protected readonly Reflector _reflector;
        protected readonly MethodInfo _methodInfo;
        protected readonly object? _targetInstance;
        protected readonly Type? _classType;

        protected readonly string? _description;
        protected readonly ILogger? _logger;
        protected readonly JsonNode? _inputSchema;
        protected readonly JsonNode? _outputSchema;

        public JsonNode? InputSchema => _inputSchema;
        public JsonNode? OutputSchema => _outputSchema;
        public string? Description => _description;

        public MethodWrapper(Reflector reflector, ILogger? logger, MethodInfo methodInfo)
        {
            _logger = logger;
            _reflector = reflector ?? throw new ArgumentNullException(nameof(reflector));
            _methodInfo = methodInfo ?? throw new ArgumentNullException(nameof(methodInfo));

            if (!methodInfo.IsStatic)
                throw new ArgumentException("The provided method must be static.");

            _description = CreateDescription(reflector, methodInfo);
            _inputSchema = CreateInputSchema(reflector, methodInfo);
            _outputSchema = CreateOutputSchema(reflector, methodInfo);
        }

        public MethodWrapper(Reflector reflector, ILogger? logger, object targetInstance, MethodInfo methodInfo)
        {
            _logger = logger;
            _reflector = reflector ?? throw new ArgumentNullException(nameof(reflector));
            _targetInstance = targetInstance ?? throw new ArgumentNullException(nameof(targetInstance));
            _methodInfo = methodInfo ?? throw new ArgumentNullException(nameof(methodInfo));

            if (methodInfo.IsStatic)
                throw new ArgumentException("The provided method must be an instance method. Use the other constructor for static methods.");

            _description = CreateDescription(reflector, methodInfo);
            _inputSchema = CreateInputSchema(reflector, methodInfo);
            _outputSchema = CreateOutputSchema(reflector, methodInfo);
        }

        public MethodWrapper(Reflector reflector, ILogger? logger, Type classType, MethodInfo methodInfo)
        {
            _logger = logger;
            _reflector = reflector ?? throw new ArgumentNullException(nameof(reflector));
            _classType = classType ?? throw new ArgumentNullException(nameof(classType));
            _methodInfo = methodInfo ?? throw new ArgumentNullException(nameof(methodInfo));

            if (methodInfo.IsStatic)
                throw new ArgumentException("The provided method must be an instance method. Use the other constructor for static methods.");

            _description = CreateDescription(reflector, methodInfo);
            _inputSchema = CreateInputSchema(reflector, methodInfo);
            _outputSchema = CreateOutputSchema(reflector, methodInfo);
        }

        protected virtual string? CreateDescription(Reflector reflector, MethodInfo methodInfo)
        {
            return LoadedAttributes.Get<DescriptionAttribute>(methodInfo)?.Description;
        }

        protected virtual JsonNode? CreateInputSchema(Reflector reflector, MethodInfo methodInfo)
        {
            return reflector.GetArgumentsSchema(methodInfo);
        }

        protected virtual JsonNode? CreateOutputSchema(Reflector reflector, MethodInfo methodInfo)
        {
            return reflector.GetReturnSchema(methodInfo);
        }

        public virtual Task<object?> Invoke(params object?[] parameters) => Invoke(CancellationToken.None, parameters);
        public virtual async Task<object?> Invoke(CancellationToken cancellationToken, params object?[] parameters)
        {
            // If _targetInstance is null and _targetType is set, create an instance of the target type
            var instance = _targetInstance ?? (_classType != null ? Activator.CreateInstance(_classType) : null); // TODO: replace with Reflector.CreateInstance

            // Build the final parameters array, filling in default values where necessary
            var finalParameters = BuildParameters(parameters);

            // _if (_logger?.IsEnabled(LogLevel.Debug) ?? false)
            //     ? $"Invoke method: {_methodInfo.ReturnType.Name} {_methodInfo.Name}({string.Join(", ", namedParameters!.Select(x => $"{x.Value?.GetType()?.Name ?? StringUtils.Null} {x.Key}"))})"
            //     : $"Invoke method: {_methodInfo.ReturnType.Name} {_methodInfo.Name}()");

            return await InvokeMethod(instance, finalParameters, cancellationToken).ConfigureAwait(false);
        }

        public virtual async Task<object?> InvokeDict(IReadOnlyDictionary<string, object?>? namedParameters, CancellationToken cancellationToken = default)
        {
            // If _targetInstance is null and _targetType is set, create an instance of the target type
            var instance = _targetInstance ?? (_classType != null ? _reflector.CreateInstance(_classType) : null);

            // Build the final parameters array, filling in default values where necessary
            var finalParameters = BuildParameters(_reflector, namedParameters);

            // if (_logger?.IsEnabled(LogLevel.Debug) ?? false)
            //     _logger.LogTrace((namedParameters?.Count ?? 0) > 0
            //         ? $"Invoke method: {_methodInfo.ReturnType.Name} {_methodInfo.Name}({string.Join(", ", namedParameters!.Select(x => $"{x.Value?.GetType()?.Name ?? "null"} {x.Key}"))})"
            //         : $"Invoke method: {_methodInfo.ReturnType.Name} {_methodInfo.Name}()");

            return await InvokeMethod(instance, finalParameters, cancellationToken).ConfigureAwait(false);
        }

        private async Task<object?> InvokeMethod(object? instance, object?[]? parameters, CancellationToken cancellationToken)
        {
            var linked = PassCancellationToken(parameters, cancellationToken);
            Task? task = null;
            object? value = null;
            try
            {
                PrintParameters(parameters);

                var result = _methodInfo.Invoke(instance, parameters);
                task = AsTask(result);
                if (task == null)
                    return value = result;

                await task
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(continueOnCapturedContext: false);

                // A ValueTask has no result, though its task may be a Task<VoidTaskResult>
                return value = result is ValueTask
                    ? null
                    : task.GetType().GetProperty(nameof(Task<int>.Result))?.GetValue(task);
            }
            finally
            {
                // A method whose wait was cancelled, or a tool that answered Processing, still runs with its token.
                if (linked != null && !(value is ResponseCallTool { Status: ResponseStatus.Processing }))
                    _ = (task ?? Task.CompletedTask).ContinueWith(static (_, source) => ((CancellationTokenSource)source!).Dispose(), linked,
                        CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }

        private static Task? AsTask(object? result)
        {
            if (result is Task task)
                return task;
            if (result is ValueTask valueTask)
                return valueTask.AsTask();
            var type = result?.GetType();
            return type is { IsGenericType: true } && type.GetGenericTypeDefinition() == typeof(ValueTask<>)
                ? (Task)type.GetMethod(nameof(ValueTask<int>.AsTask))!.Invoke(result, null)!
                : null;
        }

        /// <summary>
        /// Fills the method's <see cref="CancellationToken"/> parameters with the token of the request: the one passed to
        /// <c>Invoke</c>, the one of the running call (<see cref="ToolCallCancellation.Token"/>), or both, linked in the
        /// returned source. A token that code passed as an argument stays.
        /// </summary>
        private CancellationTokenSource? PassCancellationToken(object?[]? parameters, CancellationToken cancellationToken)
        {
            CancellationTokenSource? linked = null;
            var methodParameters = _methodInfo.GetParameters();
            for (int i = 0; i < methodParameters.Length && i < (parameters?.Length ?? 0); i++)
            {
                if (!MethodUtils.IsCancellationToken(methodParameters[i]) || parameters![i] is CancellationToken { CanBeCanceled: true })
                    continue;

                var call = ToolCallCancellation.Token;
                if (call != cancellationToken && call.CanBeCanceled && cancellationToken.CanBeCanceled)
                    linked ??= CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, call);

                parameters[i] = linked?.Token ?? (cancellationToken.CanBeCanceled ? cancellationToken : call);
            }
            return linked;
        }

        public virtual bool VerifyParameters(IReadOnlyDictionary<string, object?>? namedParameters, out string? error)
        {
            var methodParameters = _methodInfo.GetParameters().Where(p => !MethodUtils.IsCancellationToken(p)).ToArray();
            if (methodParameters.Length == 0)
            {
                if ((namedParameters?.Count ?? 0) == 0)
                {
                    error = null;
                    return true;
                }
                else
                {
                    error = $"Method '{_methodInfo.Name}' does not accept any parameters, but {namedParameters?.Count} were provided.";
                    return false;
                }
            }

            if (namedParameters == null)
            {
                error = $"Method '{_methodInfo.Name}' requires parameters, but none were provided.";
                return false;
            }

            foreach (var parameter in namedParameters)
            {
                var methodParameter = methodParameters.FirstOrDefault(p => p.Name == parameter.Key);
                if (methodParameter == null)
                {
                    error = $"Method '{_methodInfo.Name}' does not have a parameter named '{parameter.Key}'.";
                    return false;
                }

                if (parameter.Value == null)
                    continue;

                if (!methodParameter.ParameterType.IsInstanceOfType(parameter.Value))
                {
                    error = $"Parameter '{parameter.Key}' type mismatch. Expected '{methodParameter.ParameterType.GetTypeId()}', but got '{parameter.Value.GetType()}'.";
                    return false;
                }
            }
            error = null;
            return true;
        }

        protected virtual object?[]? BuildParameters(object?[]? parameters)
        {
            var methodParameters = _methodInfo.GetParameters();

            // Prepare the final arguments array, filling in default values where necessary
            var finalParameters = new object?[methodParameters.Length];
            for (int i = 0; i < methodParameters.Length; i++)
            {
                if (parameters != null && i < parameters.Length)
                {
                    finalParameters[i] = GetParameterValue(_reflector, methodParameters[i], parameters[i]);
                }
                else
                {
                    finalParameters[i] = GetDefaultParameterValue(_reflector, methodParameters[i]);
                }
            }

            // Validate parameters
            for (int i = 0; i < methodParameters.Length; i++)
            {
                var parameter = methodParameters[i];
                if (finalParameters[i] == null)
                    continue;

                if (!parameter.ParameterType.IsInstanceOfType(finalParameters[i]))
                    throw new ArgumentException(TypeMismatch(parameter, finalParameters[i]));
            }

            return finalParameters;
        }

        // The default of a nullable enum is reported as its underlying number.
        private static object? DefaultValue(ParameterInfo parameter)
        {
            var value = LoadedAttributes.DefaultValue(parameter);
            var type = Nullable.GetUnderlyingType(parameter.ParameterType);
            return value != null && type is { IsEnum: true } && !type.IsInstanceOfType(value) ? Enum.ToObject(type, value) : value;
        }

        protected virtual object? GetDefaultParameterValue(Reflector reflector, ParameterInfo methodParameter)
        {
            if (LoadedAttributes.HasDefaultValue(methodParameter))
            {
                // Use the default value if no value is provided
                return DefaultValue(methodParameter);
            }
            else if (MethodUtils.IsCancellationToken(methodParameter))
            {
                return null; // see PassCancellationToken
            }
            else if (MethodUtils.IsParameterNullable(methodParameter))
            {
                // Optional in the arguments schema (see JsonSchema.GetArgumentsSchema): a missing nullable parameter is null.
                return null;
            }
            else
            {
                throw new ArgumentException($"No value provided for parameter '{methodParameter.Name}' and no default value is defined.");
            }
        }

        protected virtual object? GetParameterValue(Reflector reflector, ParameterInfo methodParameter, object? value)
            => IsNotGiven(methodParameter, value)
                ? GetDefaultParameterValue(reflector, methodParameter)
                : ConvertParameterValue(methodParameter, value);

        /// <summary>
        /// Whether an argument counts as left out: an undefined JSON value; JSON null for an optional parameter, unless it is a
        /// <see cref="JsonElement"/> (null is a value of it); for a <see cref="CancellationToken"/>, null and any JSON.
        /// </summary>
        private protected static bool IsNotGiven(ParameterInfo parameter, object? value)
        {
            if (MethodUtils.IsCancellationToken(parameter))
                return value is null || value is JsonElement;

            return value is JsonElement { ValueKind: var kind }
                && (kind == JsonValueKind.Undefined
                    || kind == JsonValueKind.Null
                        && (LoadedAttributes.HasDefaultValue(parameter) || parameter.IsOptional)
                        && parameter.ParameterType != typeof(JsonElement));
        }

        // The conversion both GetParameterValue overloads share. Not virtual: a subclass overrides both overloads, so one must
        // not reach the other's override.
        private object? ConvertParameterValue(ParameterInfo parameter, object? value)
        {
            var underlyingType = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;

            if (!(value is JsonElement jsonElement))
            {
                if (underlyingType.IsInstanceOfType(value))
                    return value;

                if (value == null)
                    return !parameter.ParameterType.IsByRef && (!parameter.ParameterType.IsValueType || underlyingType != parameter.ParameterType)
                        ? null
                        : throw new ArgumentException(TypeMismatch(parameter, value));

                // Enum names keep their own error message
                if (underlyingType.IsEnum && value is string)
                    return StringUtils.ConvertParameterStringToEnum(value, underlyingType, parameter.Name!);

                // Other raw data (a resource URI parameter's text, float[] for a vector): the value an agent would send as JSON
                jsonElement = RawToJson(parameter, value);
            }

            // Coerce a raw JSON object/array into its raw JSON text when the target is `string`.
            // This lets a `string` parameter that carries a "stringified JSON blob" (e.g. jsonPatch)
            // accept BOTH a JSON string and a raw JSON object/array transparently. Without this,
            // jsonElement.Deserialize<string>(...) throws on an object/array.
            if (underlyingType == typeof(string) &&
                (jsonElement.ValueKind == JsonValueKind.Object || jsonElement.ValueKind == JsonValueKind.Array))
            {
                return jsonElement.GetRawText();
            }

            // Handle stringified json
            if (!TypeUtils.IsPrimitive(underlyingType) && JsonUtils.TryUnstringifyJson(jsonElement, out var unstringifiedJson))
                jsonElement = unstringifiedJson!.Value;

            try
            {
                return jsonElement.Deserialize(
                    returnType: parameter.ParameterType,
                    options: _reflector.JsonSerializerOptions);
            }
            catch (Exception ex)
            {
                throw new ArgumentException($"Invalid value for parameter '{parameter.Name}': {ex.Message}", ex);
            }
        }

        // Text, primitives, collections and JSON. An object of another class is not data: JSON would give the parameter's class
        // just the members that happen to have the same name.
        private JsonElement RawToJson(ParameterInfo parameter, object value)
        {
            if (!(TypeUtils.IsPrimitive(value.GetType()) || value is IEnumerable || value is JsonNode || value is JsonDocument))
                throw new ArgumentException(TypeMismatch(parameter, value));

            try
            {
                return System.Text.Json.JsonSerializer.SerializeToElement(value, value.GetType(), _reflector.JsonSerializerOptions);
            }
            catch (Exception ex)
            {
                throw new ArgumentException(TypeMismatch(parameter, value), ex);
            }
        }

        private static string TypeMismatch(ParameterInfo parameter, object? value)
            => $"Parameter '{parameter.Name}' type mismatch. Expected '{parameter.ParameterType.GetTypeId()}', but got '{value?.GetType()}'.";

        protected virtual object?[]? BuildParameters(Reflector reflector, IReadOnlyDictionary<string, object?>? namedParameters)
        {
            var methodParameters = _methodInfo.GetParameters();

            // Prepare the final arguments array
            var finalParameters = new object?[methodParameters.Length];
            for (int i = 0; i < methodParameters.Length; i++)
            {
                var parameter = methodParameters[i];
                finalParameters[i] = GetParameterValue(reflector, parameter, namedParameters);
            }

            // Validate parameters
            for (int i = 0; i < methodParameters.Length; i++)
            {
                var parameter = methodParameters[i];
                if (finalParameters[i] == null)
                    continue;

                if (!parameter.ParameterType.IsInstanceOfType(finalParameters[i]))
                    throw new ArgumentException(TypeMismatch(parameter, finalParameters[i]));
            }

            return finalParameters;
        }

        protected virtual object? GetParameterValue(Reflector reflector, ParameterInfo parameter, IReadOnlyDictionary<string, object?>? namedParameters)
        {
            if (namedParameters != null && namedParameters.TryGetValue(parameter.Name!, out var value) && !IsNotGiven(parameter, value))
            {
                return ConvertParameterValue(parameter, value);
            }
            else if (LoadedAttributes.HasDefaultValue(parameter))
            {
                // Use the default value if no value is provided
                return DefaultValue(parameter);
            }
            else
            {
                // Use the type's default value if no value is provided
                return parameter.ParameterType.IsValueType
                    ? Activator.CreateInstance(parameter.ParameterType) // TODO: replace with Reflector.CreateInstance
                    : null;
            }
        }

        protected virtual void PrintParameters(object?[]? parameters)
        {
            if (!(_logger?.IsEnabled(LogLevel.Debug) ?? false))
                return;

            _logger.LogDebug((parameters?.Length ?? 0) > 0
                ? $"Invoke method: {_methodInfo.ReturnType.Name} {_methodInfo.Name}({string.Join(", ", parameters!.Select(x => $"{x?.GetType()?.Name.ValueOrNull()}"))})"
                : $"Invoke method: {_methodInfo.ReturnType.Name} {_methodInfo.Name}()");

            var methodParameters = _methodInfo.GetParameters();
            var maxLength = Math.Max(methodParameters.Length, parameters?.Length ?? 0);
            var result = new string[maxLength];

            for (var i = 0; i < maxLength; i++)
            {
                var parameterType = i < methodParameters.Length ? methodParameters[i].ParameterType.ToString() : StringUtils.NA;
                var parameterName = i < methodParameters.Length ? methodParameters[i].Name : StringUtils.NA;
                var parameterValue = i < (parameters?.Length ?? 0) ? (parameters?[i] is Enum value ? EnumUtils.Text(value) : parameters?[i]?.ToString()).ValueOrNull() : StringUtils.Null;

                result[i] = $"{parameterType} {parameterName} = {parameterValue}";
            }

            var parameterLogs = string.Join(Environment.NewLine, result);

            _logger?.LogDebug(parameterLogs.Length > 0
                    ? "Invoke method: Input: {0}, Provided: {1}\n{2}"
                    : "Invoke method: Input: {0}, Provided: {1}{2}",
                methodParameters.Length,
                parameters?.Length,
                parameterLogs);
        }
    }
}
