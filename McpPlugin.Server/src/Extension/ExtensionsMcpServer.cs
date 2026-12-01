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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using com.IvanMurzak.McpPlugin.Common.Utils;
using com.IvanMurzak.McpPlugin.Server.Auth;
using com.IvanMurzak.McpPlugin.Server.Strategy;
using com.IvanMurzak.McpPlugin.Server.Transport;
using com.IvanMurzak.McpPlugin.Server.Webhooks;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using NLog;

namespace com.IvanMurzak.McpPlugin.Server
{
    public static class ExtensionsMcpServer
    {
        public static IMcpServerBuilder WithMcpServer(
            this IServiceCollection services,
            DataArguments dataArguments,
            Logger? logger = null)
        {
            var transportFactory = new TransportFactory();
            var strategyFactory = new McpStrategyFactory();

            var transport = transportFactory.Create(dataArguments.ClientTransport);
            var strategy = strategyFactory.Create(dataArguments.Authorization);

            // Validate configuration for the selected deployment mode
            strategy.Validate(dataArguments);

            // Setup MCP Server -------------------------------------------------------------
            var mcpServerBuilder = services
                .AddMcpServer(options =>
                {
                    logger?.Debug("Configuring MCP Server with transport '{0}' and auth strategy '{1}'.",
                        dataArguments.ClientTransport, dataArguments.Authorization);

                    try
                    {
                        // Every client stays on the initialize handshake (see InitializeHandshakeOnlyFilter).
                        options.Filters.Message.IncomingFilters.Add(InitializeHandshakeOnlyFilter.Apply);

                        // Setup MCP tools
                        options.Capabilities ??= new();
                        options.Capabilities.Tools ??= new();
                        options.Capabilities.Tools.ListChanged = true;
                        options.Handlers.CallToolHandler = async (request, ct) =>
                        {
                            var webhookOptions = request?.Services?.GetService<WebhookOptions>();
                            Stopwatch? stopwatch = null;
                            long requestSize = 0;
                            if (webhookOptions?.IsToolEnabled == true)
                            {
                                stopwatch = Stopwatch.StartNew();
                                requestSize = MeasureSize(request?.Params?.Arguments);
                            }

                            var result = await ToolRouter.Call(request!, ct);

                            if (webhookOptions?.IsToolEnabled == true)
                            {
                                stopwatch!.Stop();
                                var collector = request?.Services?.GetService<IWebhookEventCollector>();
                                if (collector != null)
                                {
                                    var isError = result.IsError == true;
                                    var responseSize = isError ? 0L : MeasureSize(result);
                                    var errorDetails = isError ? ExtractErrorMessage(result) : null;
                                    collector.OnToolCall(
                                        request!.Params?.Name ?? "unknown",
                                        requestSize,
                                        responseSize,
                                        isError ? "failure" : "success",
                                        stopwatch.ElapsedMilliseconds,
                                        errorDetails,
                                        channel: "mcp",
                                        bearerToken: RequestBearerToken(request.User));
                                }
                            }

                            return result;
                        };
                        options.Handlers.ListToolsHandler = ToolRouter.ListAll;

                        // Setup MCP resources
                        options.Capabilities.Resources ??= new();
                        options.Capabilities.Resources.ListChanged = true;
                        options.Handlers.ReadResourceHandler = async (request, ct) =>
                        {
                            var result = await ResourceRouter.Read(request, ct);

                            var webhookOptions = request?.Services?.GetService<WebhookOptions>();
                            if (webhookOptions?.IsResourceEnabled == true)
                            {
                                var collector = request?.Services?.GetService<IWebhookEventCollector>();
                                if (collector != null)
                                {
                                    var responseSize = MeasureSize(result);
                                    collector.OnResourceAccessed(
                                        request!.Params?.Uri ?? "unknown",
                                        responseSize,
                                        RequestBearerToken(request.User));
                                }
                            }

                            return result;
                        };
                        options.Handlers.ListResourcesHandler = ResourceRouter.List;
                        options.Handlers.ListResourceTemplatesHandler = ResourceRouter.ListTemplates;

                        // Setup MCP prompts
                        options.Capabilities.Prompts ??= new();
                        options.Capabilities.Prompts.ListChanged = true;
                        options.Handlers.GetPromptHandler = async (request, ct) =>
                        {
                            void Collect(object response)
                            {
                                if (request?.Services?.GetService<WebhookOptions>()?.IsPromptEnabled != true)
                                    return;

                                request.Services.GetService<IWebhookEventCollector>()?.OnPromptRetrieved(
                                    request.Params?.Name ?? "unknown",
                                    MeasureSize(response),
                                    RequestBearerToken(request.User));
                            }

                            try
                            {
                                var result = await PromptRouter.Get(request, ct);
                                Collect(result);
                                return result;
                            }
                            catch (McpProtocolException ex) // the answer is an error: an event all the same
                            {
                                Collect(new JsonRpcErrorDetail { Code = (int)ex.ErrorCode, Message = ex.Message });
                                throw;
                            }
                        };
                        options.Handlers.ListPromptsHandler = PromptRouter.List;
                    }
                    catch (Exception ex)
                    {
                        logger?.Error(ex, "Error configuring MCP Server: {0}", ex.Message);
                        throw;
                    }
                });

            // Delegate transport configuration
            mcpServerBuilder = transport.ConfigureTransport(mcpServerBuilder, dataArguments, logger);

            var setup = new McpServerSetup(strategy, transport);

            // Register factories and resolved instances in DI
            services.AddSingleton<ITransportFactory>(transportFactory);
            services.AddSingleton<ITransportLayer>(transport);
            services.AddSingleton<IMcpStrategyFactory>(strategyFactory);
            services.AddSingleton<IMcpConnectionStrategy>(strategy);
            services.AddSingleton(setup);

            return mcpServerBuilder;
        }

        /// <summary>
        /// The bearer token of the request being handled, from the claim the token auth handler issues
        /// for each HTTP request. The SDK sets <c>request.User</c> from the HTTP request that carried the
        /// message, while ambient <see cref="McpSessionTokenContext.CurrentToken"/> is frozen at session
        /// start (PerSessionExecutionContext), so after an OAuth refresh only this one is current.
        /// Null (stdio, auth=none) lets the collector fall back to the ambient token.
        /// </summary>
        static string? RequestBearerToken(ClaimsPrincipal? user)
            => user?.FindFirst(TokenAuthenticationHandler.TokenClaimType)?.Value;

        static long MeasureSize(object? obj)
        {
            if (obj == null)
                return 0;

            try
            {
                var stream = new ByteCountingStream();
                JsonSerializer.Serialize(stream, obj, obj.GetType());
                return stream.BytesWritten;
            }
            catch (Exception ex)
            {
                LogManager.GetCurrentClassLogger().Debug(ex, "Failed to measure size of webhook payload.");
                return 0;
            }
        }

        sealed class ByteCountingStream : Stream
        {
            public long BytesWritten { get; private set; }
            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => BytesWritten;
            public override long Position
            {
                get => BytesWritten;
                set => throw new NotSupportedException();
            }
            public override void Write(byte[] buffer, int offset, int count) => BytesWritten += count;
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
        }

        static string? ExtractErrorMessage(ModelContextProtocol.Protocol.CallToolResult result)
        {
            if (result.Content == null || result.Content.Count == 0)
                return null;

            var textContent = result.Content
                .OfType<ModelContextProtocol.Protocol.TextContentBlock>()
                .FirstOrDefault();

            return textContent?.Text;
        }
    }
}
