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
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Hub.Client;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Common.Utils;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NLog;

namespace com.IvanMurzak.McpPlugin.Server
{
    public static partial class PromptRouter
    {
        /// <summary>
        /// Gets a prompt. A prompt result cannot say that it is an error, so a failure is a JSON-RPC error with the reason
        /// (a result with no messages would reach the user as an empty prompt).
        /// </summary>
        /// <exception cref="McpProtocolException">The prompt was not got; the message is the reason.</exception>
        public static async ValueTask<GetPromptResult> Get(RequestContext<GetPromptRequestParams> request, CancellationToken cancellationToken)
        {
            var logger = LogManager.GetCurrentClassLogger();
            logger.Trace("{0}.Get", nameof(PromptRouter));

            if (request == null)
                throw Failed("[Error] Request is null");

            if (request.Params == null)
                throw Failed("[Error] Request.Params is null");

            if (request.Services == null)
                throw Failed("[Error] Request.Services is null");

            var promptRunner = request.Services.GetService<IClientPromptHub>();
            if (promptRunner == null)
                throw Failed($"[Error] '{nameof(promptRunner)}' is null");

            logger.Trace("Using PromptRunner: {0}", promptRunner.GetType().GetTypeShortName());

            var argumentsDict = request.Params.Arguments as IReadOnlyDictionary<string, JsonElement>
                ?? new Dictionary<string, JsonElement>();

            var requestData = new RequestGetPrompt(request.Params.Name, argumentsDict);
            if (logger.IsTraceEnabled)
                logger.Trace("Get remote prompt '{0}':\n{1}", request.Params.Name, requestData.ToPrettyJson());

            var response = await (promptRunner is RemotePromptRunner remote
                ? remote.RunGetPrompt(requestData, cancellationToken)
                : promptRunner.RunGetPrompt(requestData));
            if (response == null)
                throw Failed($"[Error] '{nameof(response)}' is null");

            if (logger.IsTraceEnabled)
                logger.Trace("Get prompt response:\n{0}", response.ToPrettyJson());

            if (response.Status == ResponseStatus.Error)
                throw Failed(string.IsNullOrWhiteSpace(response.Message) ? "[Error] Got an error during getting the prompt" : response.Message,
                    response.Value?.ErrorKind ?? (response.ErrorKind == ResponseErrorKind.BadRequest ? response.ErrorKind : null));

            if (response.Value == null)
                throw Failed("[Error] Prompt returned null value");

            try
            {
                return response.Value.ToGetPromptResult();
            }
            catch (Exception ex)
            {
                throw Failed($"[Error] The answer of prompt '{request.Params.Name}' cannot be sent: {ex.Message}");
            }
        }

        // errorKind: the prompt's own, or the server's BadRequest (arguments nested too deep). Another kind of the response
        // may be the server's and says nothing about the params (no plugin of the pinned project: NotFound).
        static McpProtocolException Failed(string message, ResponseErrorKind? errorKind = null)
            => new McpProtocolException(message, errorKind is ResponseErrorKind.BadRequest or ResponseErrorKind.NotFound
                ? McpErrorCode.InvalidParams
                : McpErrorCode.InternalError);
    }
}
