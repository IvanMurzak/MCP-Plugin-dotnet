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
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Hub.Client;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Common.Utils;
using com.IvanMurzak.McpPlugin.Server.Api;
using com.IvanMurzak.McpPlugin.Server.Webhooks.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Server.Tests
{
    [Collection("McpPlugin.Server")]
    public sealed class DirectToolEndpointErrorStatusTests
    {
        [Theory]
        [InlineData(ResponseErrorKind.BadRequest, HttpStatusCode.BadRequest)]
        [InlineData(ResponseErrorKind.NotFound, HttpStatusCode.NotFound)]
        [InlineData(ResponseErrorKind.Conflict, HttpStatusCode.Conflict)]
        [InlineData(ResponseErrorKind.Unavailable, HttpStatusCode.ServiceUnavailable)]
        [InlineData(ResponseErrorKind.Timeout, HttpStatusCode.GatewayTimeout)]
        [InlineData(ResponseErrorKind.Internal, HttpStatusCode.InternalServerError)]
        public async Task ToolCall_MapsErrorKindToHttpStatus(ResponseErrorKind errorKind, HttpStatusCode expectedStatus)
        {
            var toolResponse = ResponseData<ResponseCallTool>.Error("request-1", "mapped error", errorKind)
                .SetData(ResponseCallTool.Error("mapped error", errorKind));
            await using var host = await StartHostAsync(toolResponse: toolResponse);
            using var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl) };

            var response = await PostJsonAsync(client, "/api/tools/test");

            response.StatusCode.ShouldBe(expectedStatus);
        }

        [Fact]
        public async Task ToolCall_ExplicitHttpStatusOverridesErrorKind()
        {
            var toolResponse = ResponseData<ResponseCallTool>.Error("request-1", "legal restriction", ResponseErrorKind.BadRequest, 451)
                .SetData(ResponseCallTool.Error("legal restriction", ResponseErrorKind.BadRequest, 451));
            await using var host = await StartHostAsync(toolResponse: toolResponse);
            using var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl) };

            var response = await PostJsonAsync(client, "/api/tools/test");

            response.StatusCode.ShouldBe((HttpStatusCode)451);
        }

        [Fact]
        public async Task ToolCall_ToolOwnErrorMessage_Is400WithErrorBody()
        {
            // A tool that declines a request with its own message, built the way a plugin builds it:
            // ResponseCallTool.Error(message) with no explicit kind, packed the way McpToolManager packs it.
            var toolResponse = ResponseCallTool.Error("No Renderers found").Pack("request-1");
            await using var host = await StartHostAsync(toolResponse: toolResponse);
            using var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl) };

            var response = await PostJsonAsync(client, "/api/tools/test");

            await AssertErrorBodyAsync(response, HttpStatusCode.BadRequest, "No Renderers found");
        }

        [Fact]
        public async Task SystemToolCall_ToolOwnErrorMessage_Is400WithErrorBody()
        {
            var toolResponse = ResponseCallTool.Error("No Renderers found").Pack("request-1");
            await using var host = await StartHostAsync(systemToolResponse: toolResponse);
            using var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl) };

            var response = await PostJsonAsync(client, "/api/system-tools/test");

            await AssertErrorBodyAsync(response, HttpStatusCode.BadRequest, "No Renderers found");
        }

        [Fact]
        public async Task ToolCall_NullHubResponse_ReturnsBadGateway()
        {
            await using var host = await StartHostAsync(toolHubReturnsNull: true);
            using var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl) };

            var response = await PostJsonAsync(client, "/api/tools/test");

            response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        }

        [Theory]
        [InlineData(ResponseErrorKind.BadRequest, HttpStatusCode.BadRequest)]
        [InlineData(ResponseErrorKind.NotFound, HttpStatusCode.NotFound)]
        [InlineData(ResponseErrorKind.Conflict, HttpStatusCode.Conflict)]
        [InlineData(ResponseErrorKind.Unavailable, HttpStatusCode.ServiceUnavailable)]
        [InlineData(ResponseErrorKind.Timeout, HttpStatusCode.GatewayTimeout)]
        [InlineData(ResponseErrorKind.Internal, HttpStatusCode.InternalServerError)]
        public async Task SystemToolCall_MapsErrorKindToHttpStatus(ResponseErrorKind errorKind, HttpStatusCode expectedStatus)
        {
            var toolResponse = ResponseData<ResponseCallTool>.Error("request-1", "mapped error", errorKind)
                .SetData(ResponseCallTool.Error("mapped error", errorKind));
            await using var host = await StartHostAsync(systemToolResponse: toolResponse);
            using var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl) };

            var response = await PostJsonAsync(client, "/api/system-tools/test");

            response.StatusCode.ShouldBe(expectedStatus);
        }

        [Fact]
        public async Task SystemToolCall_NullHubResponse_ReturnsBadGateway()
        {
            await using var host = await StartHostAsync(systemToolHubReturnsNull: true);
            using var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl) };

            var response = await PostJsonAsync(client, "/api/system-tools/test");

            response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        }

        [Theory]
        [InlineData("/api/tools")]
        [InlineData("/api/system-tools")]
        public async Task ToolList_CarriesBehaviourHints_OmitsUndeclaredOnes(string route)
        {
            var schema = JsonDocument.Parse("{\"type\":\"object\"}").RootElement;
            var listed = new[]
            {
                new ResponseListTool { Name = "reader", InputSchema = schema, ReadOnlyHint = true, DestructiveHint = false, IdempotentHint = true, OpenWorldHint = false },
                new ResponseListTool { Name = "deleter", InputSchema = schema, ReadOnlyHint = false, DestructiveHint = true },
                new ResponseListTool { Name = "plain", InputSchema = schema }
            };
            await using var host = await StartHostAsync(listedTools: listed);
            using var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl) };

            var response = await client.GetAsync(route);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var tools = body.RootElement.EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);

            var reader = tools["reader"];
            reader.GetProperty("readOnlyHint").GetBoolean().ShouldBeTrue();
            reader.GetProperty("destructiveHint").GetBoolean().ShouldBeFalse();
            reader.GetProperty("idempotentHint").GetBoolean().ShouldBeTrue();
            reader.GetProperty("openWorldHint").GetBoolean().ShouldBeFalse();

            var deleter = tools["deleter"];
            deleter.GetProperty("readOnlyHint").GetBoolean().ShouldBeFalse();
            deleter.GetProperty("destructiveHint").GetBoolean().ShouldBeTrue();
            deleter.TryGetProperty("idempotentHint", out _).ShouldBeFalse();
            deleter.TryGetProperty("openWorldHint", out _).ShouldBeFalse();

            tools["plain"].EnumerateObject().Select(p => p.Name).ShouldBe(new[] { "name", "enabled", "inputSchema" }, ignoreOrder: true);
        }

        static async Task AssertErrorBodyAsync(HttpResponseMessage response, HttpStatusCode expectedStatus, string expectedError)
        {
            response.StatusCode.ShouldBe(expectedStatus);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            body.RootElement.EnumerateObject().Select(p => p.Name).ShouldBe(new[] { "error" });
            body.RootElement.GetProperty("error").GetString().ShouldBe(expectedError);
        }

        static Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string route)
            => client.PostAsync(route, new StringContent("{}", Encoding.UTF8, "application/json"));

        static async Task<RunningHost> StartHostAsync(
            ResponseData<ResponseCallTool>? toolResponse = null,
            ResponseData<ResponseCallTool>? systemToolResponse = null,
            bool toolHubReturnsNull = false,
            bool systemToolHubReturnsNull = false,
            ResponseListTool[]? listedTools = null)
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();

            var dataArguments = Mock.Of<IDataArguments>(d => d.Authorization == Consts.MCP.Server.AuthOption.none);
            builder.Services.AddSingleton(dataArguments);
            builder.Services.AddSingleton<IClientToolHub>(new StubToolHub(toolResponse, toolHubReturnsNull, listedTools));
            builder.Services.AddSingleton<IClientSystemToolHub>(new StubSystemToolHub(systemToolResponse, systemToolHubReturnsNull, listedTools));
            builder.Services.AddSingleton(Mock.Of<IAuthorizationWebhookService>());

            var app = builder.Build();
            app.Urls.Add("http://127.0.0.1:0");
            app.MapDirectToolCallApi(dataArguments);
            app.MapSystemToolApi(dataArguments);

            await app.StartAsync();
            return new RunningHost(app, app.Urls.First());
        }

        sealed class RunningHost : IAsyncDisposable
        {
            readonly WebApplication _app;
            public string BaseUrl { get; }

            public RunningHost(WebApplication app, string baseUrl)
            {
                _app = app;
                BaseUrl = baseUrl;
            }

            public async ValueTask DisposeAsync()
            {
                await _app.StopAsync();
                await _app.DisposeAsync();
            }
        }

        sealed class StubToolHub : IClientToolHub
        {
            readonly ResponseData<ResponseCallTool>? _toolResponse;
            readonly ResponseListTool[] _listedTools;

            public StubToolHub(ResponseData<ResponseCallTool>? toolResponse, bool returnsNull, ResponseListTool[]? listedTools)
            {
                _listedTools = listedTools ?? Array.Empty<ResponseListTool>();
                _toolResponse = returnsNull
                    ? null
                    : toolResponse ?? ResponseData<ResponseCallTool>.Success("request-1")
                        .SetData(ResponseCallTool.Success("ok"));
            }

            public Task<ResponseData<ResponseCallTool>> RunCallTool(RequestCallTool request)
                => Task.FromResult(_toolResponse!);

            public Task<ResponseData<ResponseListTool[]>> RunListTool(RequestListTool request, CancellationToken cancellationToken = default)
                => Task.FromResult(ResponseData<ResponseListTool[]>.Success(request.RequestID)
                    .SetData(_listedTools));
        }

        sealed class StubSystemToolHub : IClientSystemToolHub
        {
            readonly ResponseData<ResponseCallTool>? _toolResponse;
            readonly ResponseListTool[] _listedTools;

            public StubSystemToolHub(ResponseData<ResponseCallTool>? toolResponse, bool returnsNull, ResponseListTool[]? listedTools)
            {
                _listedTools = listedTools ?? Array.Empty<ResponseListTool>();
                _toolResponse = returnsNull
                    ? null
                    : toolResponse ?? ResponseData<ResponseCallTool>.Success("request-1")
                        .SetData(ResponseCallTool.Success("ok"));
            }

            public Task<ResponseData<ResponseCallTool>> RunSystemTool(RequestCallTool request, CancellationToken cancellationToken = default)
                => Task.FromResult(_toolResponse!);

            public Task<ResponseData<ResponseListTool[]>> RunListSystemTool(RequestListTool request, CancellationToken cancellationToken = default)
                => Task.FromResult(ResponseData<ResponseListTool[]>.Success(request.RequestID)
                    .SetData(_listedTools));
        }
    }
}
