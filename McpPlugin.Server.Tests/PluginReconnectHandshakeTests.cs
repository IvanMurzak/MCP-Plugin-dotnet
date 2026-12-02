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
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Server.Tests.Infrastructure;
using com.IvanMurzak.ReflectorNet;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;
using Xunit;
using Version = com.IvanMurzak.McpPlugin.Common.Version;

namespace com.IvanMurzak.McpPlugin.Server.Tests
{
    /// <summary>
    /// DEV-367: the version handshake runs on every (re)connection. A server that dies without closing
    /// its connections (killed, crashed) sends the plugin through SignalR's auto-reconnect, which lands
    /// on the NEW server instance on the same port. That reconnect must perform the handshake there too:
    /// without it the new server has no McpPlugin version for the connection, so its call guard treats
    /// the plugin as pre-8.14.0 (no argument validation, no whole-call deadline).
    /// The plugin connected with a short-lived token (a connect timeout, as the NullEngine host and the
    /// engine hosts pass one); its cancellation used to cancel every later reconnect's handshake.
    /// </summary>
    [Collection("McpPlugin.Server")]
    public sealed class PluginReconnectHandshakeTests
    {
        const string HandshakeLogLine = "Version handshake successful";

        [Fact]
        public async Task AutoReconnectToANewServerInstance_PerformsTheVersionHandshakeThere()
        {
            var logsA = new HandshakeLogProvider();
            var logsB = new HandshakeLogProvider();
            await using var hostA = await NoneAuthMcpHost.StartAsync(services => services.AddSingleton<ILoggerProvider>(logsA));
            await using var hostB = await NoneAuthMcpHost.StartAsync(services => services.AddSingleton<ILoggerProvider>(logsB));
            using var proxy = new ResettableTcpProxy(hostA.BaseUrl);
            var projectRoot = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mcpplugin-reconnect-handshake-" + Guid.NewGuid().ToString("N"))).FullName;

            using var plugin = new McpPluginBuilder(new Version { Api = Consts.ApiVersion, Plugin = "0.0.0-test", Environment = "test-engine" })
                .WithConfig(config =>
                {
                    config.Host = proxy.BaseUrl;
                    config.ProjectRootPath = projectRoot;
                    config.GenerateSkillFiles = false;
                })
                .Build(new Reflector());
            try
            {
                using (var connectTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                {
                    (await plugin.Connect(connectTimeout.Token)).ShouldBeTrue();
                    await WaitUntil(() => logsA.Handshakes > 0 && plugin.ConnectionState.CurrentValue == HubConnectionState.Connected,
                        "the first handshake with server A");
                    // The connect call is over; its timeout token ends, as a host's connect timeout does.
                    connectTimeout.Cancel();
                }

                // Server A "dies": its connections are reset (no close message), and a new server
                // instance answers on the same address.
                proxy.SwitchUpstream(hostB.BaseUrl);
                proxy.ResetAll();

                await WaitUntil(() => logsB.Handshakes > 0, "the handshake with the new server after the auto-reconnect");
                await WaitUntil(() => plugin.ConnectionState.CurrentValue == HubConnectionState.Connected,
                    "the plugin to report Connected after the reconnect handshake");
                logsA.Handshakes.ShouldBe(1);
            }
            finally
            {
                await plugin.Disconnect();
                try { Directory.Delete(projectRoot, recursive: true); } catch (IOException) { }
            }
        }

        static async Task WaitUntil(Func<bool> condition, string what)
        {
            var until = DateTime.UtcNow + TimeSpan.FromSeconds(30);
            while (!condition() && DateTime.UtcNow < until)
                await Task.Delay(50);
            condition().ShouldBeTrue($"timed out waiting for {what}");
        }

        /// <summary>Counts the server's "Version handshake successful" records (the test host clears every provider).</summary>
        sealed class HandshakeLogProvider : ILoggerProvider
        {
            int _handshakes;

            public int Handshakes => Volatile.Read(ref _handshakes);

            public ILogger CreateLogger(string categoryName) => new Logger(this);
            public void Dispose() { }

            sealed class Logger : ILogger
            {
                readonly HandshakeLogProvider _owner;
                public Logger(HandshakeLogProvider owner) => _owner = owner;
                public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
                public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;
                public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                {
                    if (formatter(state, exception).Contains(HandshakeLogLine, StringComparison.Ordinal))
                        Interlocked.Increment(ref _owner._handshakes);
                }
            }
        }

        /// <summary>
        /// A loopback TCP forwarder standing in for "the server's address": <see cref="ResetAll"/>
        /// aborts every forwarded connection with a TCP reset, as a killed server process does, and
        /// <see cref="SwitchUpstream"/> points new connections at another server instance.
        /// </summary>
        sealed class ResettableTcpProxy : IDisposable
        {
            readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            readonly ConcurrentDictionary<TcpClient, byte> _sockets = new ConcurrentDictionary<TcpClient, byte>();
            volatile Uri _upstream;

            public ResettableTcpProxy(string upstream)
            {
                _upstream = new Uri(upstream);
                _listener.Start();
                _ = AcceptLoop();
            }

            public string BaseUrl => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

            public void SwitchUpstream(string upstream) => _upstream = new Uri(upstream);

            public void ResetAll()
            {
                foreach (var socket in _sockets.Keys.ToArray())
                {
                    try
                    {
                        socket.LingerState = new LingerOption(true, 0); // close with RST, no FIN
                        socket.Close();
                    }
                    catch (Exception) { }
                }
            }

            async Task AcceptLoop()
            {
                while (true)
                {
                    TcpClient client;
                    try { client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false); }
                    catch (Exception) { return; } // listener stopped
                    _ = Forward(client);
                }
            }

            async Task Forward(TcpClient client)
            {
                using var upstream = new TcpClient();
                _sockets.TryAdd(client, 0);
                _sockets.TryAdd(upstream, 0);
                try
                {
                    var target = _upstream;
                    await upstream.ConnectAsync(target.Host, target.Port).ConfigureAwait(false);
                    var down = client.GetStream();
                    var up = upstream.GetStream();
                    var toUpstream = down.CopyToAsync(up);
                    var toClient = up.CopyToAsync(down);
                    await Task.WhenAny(toUpstream, toClient).ConfigureAwait(false);
                    _sockets.TryRemove(client, out _);
                    _sockets.TryRemove(upstream, out _);
                    client.Dispose();
                    upstream.Dispose();
                    try { await Task.WhenAll(toUpstream, toClient).ConfigureAwait(false); } catch (Exception) { } // observe the losing copy
                }
                catch (Exception) { } // reset or closed by either side
                finally
                {
                    _sockets.TryRemove(client, out _);
                    _sockets.TryRemove(upstream, out _);
                    client.Dispose();
                }
            }

            public void Dispose()
            {
                _listener.Stop();
                ResetAll();
            }
        }
    }
}
