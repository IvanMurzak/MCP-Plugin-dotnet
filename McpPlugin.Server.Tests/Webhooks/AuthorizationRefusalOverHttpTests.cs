/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

#nullable enable
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Server.Auth;
using com.IvanMurzak.McpPlugin.Server.Tests.Infrastructure;
using com.IvanMurzak.McpPlugin.Server.Webhooks.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Server.Tests.Webhooks
{
    /// <summary>
    /// The <c>refusal</c> of the authorization webhook reaches the agent's client as HTTP 451 on every authorized
    /// route, over the production wiring and a real webhook endpoint. Every other denial stays a plain 401.
    /// </summary>
    [Collection("McpPlugin.Server")]
    public sealed class AuthorizationRefusalOverHttpTests
    {
        const string Url = "https://example.com/accept?a=1&b=2";
        const string Message = "Accept the new terms first: " + Url + " (TERMS_NOT_ACCEPTED)";
        const string Allowed = "{\"allowed\":true}";
        const string Denied = "{\"allowed\":false,\"reason\":\"internal detail\"}";
        const string Refused = "{\"allowed\":false,\"reason\":\"internal detail\",\"refusal\":{\"code\":\"TERMS_NOT_ACCEPTED\",\"message\":\""
            + Message + "\",\"url\":\"" + Url + "\"}}";
        const string Initialize = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\","
            + "\"capabilities\":{},\"clientInfo\":{\"name\":\"refusal-test\",\"version\":\"1.0.0\"}}}";

        /// <summary>The backend: answers every authorization request with <see cref="Answer"/>.</summary>
        sealed class WebhookEndpoint : IAsyncDisposable
        {
            readonly WebApplication _app;
            public string Answer = Refused;
            public string Url => _app.Urls.First() + "/authorize";

            WebhookEndpoint(WebApplication app) => _app = app;

            public static async Task<WebhookEndpoint> StartAsync()
            {
                var builder = WebApplication.CreateBuilder();
                builder.Logging.ClearProviders();
                var app = builder.Build();
                app.Urls.Add("http://127.0.0.1:0");
                var endpoint = new WebhookEndpoint(app);
                app.MapPost("/authorize", () => Results.Text(endpoint.Answer, "application/json"));
                await app.StartAsync();
                return endpoint;
            }

            public ValueTask DisposeAsync() => _app.DisposeAsync();
        }

        static Task<OAuthMcpHost> StartHostAsync(WebhookEndpoint webhook, bool failOpen = false)
            => OAuthMcpHost.StartAsync(extraArgs: new[]
            {
                "webhook-authorization-url=" + webhook.Url,
                "webhook-authorization-fail-open=" + (failOpen ? "true" : "false"),
            });

        static async Task<HttpResponseMessage> SendAsync(OAuthMcpHost host, HttpClient client, string method, string route,
            string token, string? sessionId = null)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), host.BaseUrl + route);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.Accept.ParseAdd("text/event-stream");
            if (sessionId != null)
                request.Headers.Add("Mcp-Session-Id", sessionId);
            if (method == "POST")
                request.Content = new StringContent(route.Contains("/api/") ? "{}" : Initialize, Encoding.UTF8, "application/json");
            return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        }

        static async Task ShouldBeRefusalAsync(HttpResponseMessage response, string? url = Url)
        {
            var body = await response.Content.ReadAsStringAsync();
            ((int)response.StatusCode).ShouldBe(451, body);
            response.Headers.WwwAuthenticate.ShouldBeEmpty();
            response.Headers.GetValues("x-should-retry").ShouldBe(new[] { "false" });
            response.Headers.CacheControl!.NoStore.ShouldBeTrue();
            using var json = JsonDocument.Parse(body);
            json.RootElement.EnumerateObject().Select(p => p.Name).ShouldBe(new[] { "error", "code", "url" });
            json.RootElement.GetProperty("error").GetString().ShouldBe(Message);
            json.RootElement.GetProperty("code").GetString().ShouldBe("TERMS_NOT_ACCEPTED");
            json.RootElement.GetProperty("url").GetString().ShouldBe(url);
        }

        [Theory]
        [InlineData("POST", "/mcp")]
        [InlineData("GET", "/mcp")]
        [InlineData("POST", "/")]
        [InlineData("POST", "/mcp/p/aabbccdd")]
        [InlineData("POST", "/p/aabbccdd")]
        [InlineData("GET", "/api/tools")]
        [InlineData("POST", "/api/tools/some-tool")]
        [InlineData("GET", "/p/aabbccdd/api/tools")]
        [InlineData("POST", "/p/aabbccdd/api/tools/some-tool")]
        [InlineData("GET", "/api/system-tools")]
        [InlineData("POST", "/api/system-tools/ping")]
        [InlineData("GET", "/p/aabbccdd/api/system-tools")]
        [InlineData("POST", "/p/aabbccdd/api/system-tools/ping")]
        public async Task EveryAgentRoute_AnswersARefusalWith451_AndADenialWith401(string method, string route)
        {
            await using var webhook = await WebhookEndpoint.StartAsync();
            await using var host = await StartHostAsync(webhook);
            using var client = new HttpClient();
            var token = host.TokenForAccount("some-account");

            using (var refused = await SendAsync(host, client, method, route, token))
                await ShouldBeRefusalAsync(refused);

            webhook.Answer = Denied;
            using (var denied = await SendAsync(host, client, method, route, token))
                await ShouldBePlainDenialAsync(denied);
        }

        [Fact]
        public async Task LiftedRefusal_LetsTheSameTokenInAtOnce()
        {
            await using var webhook = await WebhookEndpoint.StartAsync();
            await using var host = await StartHostAsync(webhook);
            using var client = new HttpClient();
            var token = host.TokenForAccount("some-account");

            using (var refused = await SendAsync(host, client, "POST", "/mcp", token))
                await ShouldBeRefusalAsync(refused);

            webhook.Answer = Allowed;
            using (var allowed = await SendAsync(host, client, "POST", "/mcp", token))
                allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        static async Task ShouldBePlainDenialAsync(HttpResponseMessage response)
        {
            var body = await response.Content.ReadAsStringAsync();
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, body);
            response.Headers.WwwAuthenticate.ShouldNotBeEmpty();
            response.Headers.Contains("x-should-retry").ShouldBeFalse();
            body.ShouldContain("invalid_token");
            body.ShouldNotContain("internal detail");
        }

        [Theory]
        [InlineData("null")]
        [InlineData("\"TERMS_NOT_ACCEPTED\"")]
        [InlineData("[]")]
        [InlineData("{}")]
        [InlineData("{\"message\":\"no code\"}")]
        [InlineData("{\"code\":\"NO_MESSAGE\",\"url\":\"https://example.com\"}")]
        [InlineData("{\"code\":\" \",\"message\":\"blank code\"}")]
        [InlineData("{\"code\":5,\"message\":\"code is no text\"}")]
        [InlineData("{\"code\":\"X\",\"message\":\"unpaired surrogate \\ud800\"}")]
        public async Task MalformedRefusal_IsAPlainDenial_AlsoWithFailOpen(string refusal)
        {
            await using var webhook = await WebhookEndpoint.StartAsync();
            webhook.Answer = "{\"allowed\":false,\"reason\":\"internal detail\",\"refusal\":" + refusal + "}";
            await using var host = await StartHostAsync(webhook, failOpen: true);
            using var client = new HttpClient();

            using var response = await SendAsync(host, client, "GET", "/api/tools", host.TokenForAccount("some-account"));
            await ShouldBePlainDenialAsync(response);
        }

        [Theory]
        [InlineData("\"javascript:alert(1)\"")]
        [InlineData("\"/accept\"")]
        [InlineData("\"https://example.com/\\ud800\"")]
        [InlineData("7")]
        [InlineData("null")]
        public async Task UrlThatIsNotHttp_IsNotPassedOn(string url)
        {
            await using var webhook = await WebhookEndpoint.StartAsync();
            webhook.Answer = Refused.Replace("\"url\":\"" + Url + "\"", "\"url\":" + url);
            webhook.Answer.ShouldNotBe(Refused);
            await using var host = await StartHostAsync(webhook);
            using var client = new HttpClient();

            using var response = await SendAsync(host, client, "GET", "/api/tools", host.TokenForAccount("some-account"));
            await ShouldBeRefusalAsync(response, url: null);
        }

        [Fact]
        public async Task FailOpen_DoesNotLetARefusedAgentIn()
        {
            await using var webhook = await WebhookEndpoint.StartAsync();
            await using var host = await StartHostAsync(webhook, failOpen: true);
            using var client = new HttpClient();

            using var response = await SendAsync(host, client, "GET", "/api/tools", host.TokenForAccount("some-account"));
            await ShouldBeRefusalAsync(response);
        }

        [Fact]
        public async Task RefusalOnALiveSession_AnswersPostAndEventStreamWith451()
        {
            await using var webhook = await WebhookEndpoint.StartAsync();
            webhook.Answer = Allowed;
            await using var host = await StartHostAsync(webhook);
            using var client = new HttpClient();
            var sessionId = await host.HandshakeAsync(client);

            webhook.Answer = Refused;
            // A refreshed token of the same account: the allow of the first one is cached for 30 s.
            var refreshed = host.TokenForAccount(host.AccountId);
            foreach (var method in new[] { "POST", "GET", "DELETE" })
            {
                using var response = await SendAsync(host, client, method, "/mcp", refreshed, sessionId);
                await ShouldBeRefusalAsync(response);
            }
        }

        [Fact]
        public async Task PluginPlane_NeverSeesTheRefusal()
        {
            await using var webhook = await WebhookEndpoint.StartAsync();
            await using var host = await StartHostAsync(webhook);
            using var client = new HttpClient();
            var token = host.TokenForAccount("some-account", scope: ConnectionIdentity.ScopePlugin);

            var service = host.Services.GetRequiredService<IAuthorizationWebhookService>();
            (await service.AuthorizePluginAsync("connection", token, null, null)).ShouldBeFalse();
            await Should.ThrowAsync<AuthorizationRefusedException>(
                () => service.AuthorizeAiAgentAsync("connection", token, null, null, null));

            // The HTTP side of the hub stays open as before: BaseHub decides once the connection is up.
            using var negotiate = await SendAsync(host, client, "POST", "/hub/mcp-server/negotiate?negotiateVersion=1", token);
            negotiate.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
    }
}
