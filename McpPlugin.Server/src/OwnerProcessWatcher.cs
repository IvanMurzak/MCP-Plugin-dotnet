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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.McpPlugin.Server
{
    /// <summary>
    /// Stops the server when the process that owns it
    /// (<see cref="com.IvanMurzak.McpPlugin.Common.Utils.DataArguments.OwnerProcessId"/>) is gone. Registered only
    /// when an owner is given.
    /// </summary>
    internal sealed class OwnerProcessWatcher : BackgroundService
    {
        internal static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(1);

        /// <summary>How long the graceful stop may take (open connections can hold it) before the process exits anyway.</summary>
        internal static readonly TimeSpan DefaultStopTimeout = TimeSpan.FromSeconds(10);

        readonly int _ownerPid;
        readonly IHostApplicationLifetime _lifetime;
        readonly ILogger? _logger;
        readonly TimeSpan _pollInterval;
        readonly TimeSpan _stopTimeout;
        readonly Action _exit;

        public OwnerProcessWatcher(int ownerPid, IHostApplicationLifetime lifetime, ILogger? logger,
            TimeSpan? pollInterval = null, TimeSpan? stopTimeout = null, Action? exit = null)
        {
            _ownerPid = ownerPid;
            _lifetime = lifetime ?? throw new ArgumentNullException(nameof(lifetime));
            _logger = logger;
            _pollInterval = pollInterval ?? DefaultPollInterval;
            _stopTimeout = stopTimeout ?? DefaultStopTimeout;
            _exit = exit ?? (() => Environment.Exit(0));
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger?.LogInformation("The server stops when its owner process {pid} ends.", _ownerPid);
            using var owner = new OwnerProcess(_ownerPid);
            try
            {
                // The first look comes at once, while the id is most surely the owner's.
                var gone = owner.IsGone();
                await WaitForStartAsync(stoppingToken); // a stop during the start fails the start
                while (!gone)
                {
                    await Task.Delay(_pollInterval, stoppingToken);
                    gone = owner.IsGone();
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            _logger?.LogWarning("Owner process {pid} is gone. Stopping the server.", _ownerPid);
            _ = ExitIfStopHangsAsync(); // not awaited: the host waits for this method while it stops
            _lifetime.StopApplication();
        }

        async Task WaitForStartAsync(CancellationToken stoppingToken)
        {
            var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var onStarted = _lifetime.ApplicationStarted.Register(() => started.TrySetResult(true));
            using var onStopping = stoppingToken.Register(() => started.TrySetCanceled(stoppingToken));
            await started.Task;
        }

        async Task ExitIfStopHangsAsync()
        {
            try
            {
                await Task.Delay(_stopTimeout, _lifetime.ApplicationStopped);
            }
            catch (OperationCanceledException)
            {
                return; // stopped in time
            }
            _logger?.LogWarning("The server did not stop within {seconds} s. Exiting.", _stopTimeout.TotalSeconds);
            _exit();
        }
    }
}
