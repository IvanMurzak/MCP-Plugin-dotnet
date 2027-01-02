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
using System.Collections.Generic;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Model;

namespace com.IvanMurzak.McpPlugin.Server.Tests.Infrastructure
{
    /// <summary>
    /// A SignalR client made of a bare WebSocket: it sends its calls in the same write as the handshake,
    /// ignores what the server asks (<c>ForceDisconnect</c>) and never closes the connection itself.
    /// </summary>
    sealed class RawHubClient : IDisposable
    {
        const char RecordSeparator = '\u001e';
        static readonly JsonSerializerOptions CamelCase = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        /// <summary>One call of every method a plugin can invoke, with the method name as invocation id.</summary>
        public static readonly (string Method, object[] Args)[] EveryMethod =
        {
            (nameof(McpServerHub.NotifyAboutUpdatedTools), new object[] { new RequestToolsUpdated() }),
            (nameof(McpServerHub.NotifyAboutUpdatedPrompts), new object[] { new RequestPromptsUpdated() }),
            (nameof(McpServerHub.NotifyAboutUpdatedResources), new object[] { new RequestResourcesUpdated() }),
            (nameof(McpServerHub.NotifyToolRequestCompleted), new object[] { new RequestToolCompletedData() }),
            (nameof(McpServerHub.PerformVersionHandshake), new object[] { new RequestVersionHandshake { ApiVersion = Consts.ApiVersion } }),
            (nameof(McpServerHub.GetMcpClientData), Array.Empty<object>()),
            (nameof(McpServerHub.GetMcpServerData), Array.Empty<object>()),
        };

        readonly ClientWebSocket _socket = new ClientWebSocket();
        readonly List<JsonElement> _messages = new List<JsonElement>();

        /// <summary>True when the server ended the connection while <see cref="ReadAsync"/> was reading.</summary>
        public bool ClosedByServer { get; private set; }

        public IEnumerable<string?> ForceDisconnectReasons => _messages
            .Where(m => Type(m) == 1 && m.GetProperty("target").GetString() == "ForceDisconnect")
            .Select(m => m.GetProperty("arguments")[0].GetString());

        /// <summary>The methods that returned something, so they ran.</summary>
        public string[] MethodsRun => _messages
            .Where(m => Type(m) == 3 && m.TryGetProperty("result", out var result) && result.ValueKind != JsonValueKind.Null)
            .Select(m => m.GetProperty("invocationId").GetString()!)
            .ToArray();

        public int Answers => _messages.Count(m => Type(m) == 3);

        public static async Task<RawHubClient> ConnectAndCallEveryMethodAsync(string baseUrl, string? token)
        {
            var client = new RawHubClient();
            if (token != null)
                client._socket.Options.SetRequestHeader("Authorization", "Bearer " + token);
            await client._socket.ConnectAsync(new Uri(baseUrl.Replace("http://", "ws://") + Consts.Hub.RemoteApp), CancellationToken.None);

            var text = new StringBuilder("{\"protocol\":\"json\",\"version\":1}").Append(RecordSeparator);
            foreach (var (method, args) in EveryMethod)
                text.Append(JsonSerializer.Serialize(new { type = 1, invocationId = method, target = method, arguments = args }, CamelCase)).Append(RecordSeparator);
            await client._socket.SendAsync(Encoding.UTF8.GetBytes(text.ToString()), WebSocketMessageType.Text, true, CancellationToken.None);
            return client;
        }

        /// <summary>Reads until the server closes the connection, every call is answered (when asked) or the time is up.</summary>
        public async Task ReadAsync(TimeSpan limit, bool untilAnswered = false)
        {
            using var timeout = new CancellationTokenSource(limit);
            var buffer = new byte[64 * 1024];
            var pending = new StringBuilder();
            try
            {
                while (!untilAnswered || Answers < EveryMethod.Length)
                {
                    var received = await _socket.ReceiveAsync(buffer, timeout.Token);
                    if (received.MessageType == WebSocketMessageType.Close)
                    {
                        ClosedByServer = true;
                        return;
                    }
                    pending.Append(Encoding.UTF8.GetString(buffer, 0, received.Count));
                    var records = pending.ToString().Split(RecordSeparator);
                    pending.Clear().Append(records[^1]);
                    foreach (var record in records.Take(records.Length - 1))
                        _messages.Add(JsonDocument.Parse(record).RootElement.Clone());
                }
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
            catch (WebSocketException)
            {
                ClosedByServer = true;
            }
        }

        static int Type(JsonElement message) => message.TryGetProperty("type", out var type) ? type.GetInt32() : 0;

        public void Dispose() => _socket.Dispose();
    }
}
