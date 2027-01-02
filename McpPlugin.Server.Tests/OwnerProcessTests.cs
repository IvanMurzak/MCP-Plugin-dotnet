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
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Utils;
using com.IvanMurzak.McpPlugin.Server.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Server.Tests
{
    /// <summary>The server that stops with the process that owns it (<c>owner-pid</c>).</summary>
    [Collection("McpPlugin.Server")]
    public sealed class OwnerProcessTests : IDisposable
    {
        static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(50);
        static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

        readonly string? _originalPid = Environment.GetEnvironmentVariable(Consts.MCP.Server.Env.OwnerPid);

        public OwnerProcessTests() => Environment.SetEnvironmentVariable(Consts.MCP.Server.Env.OwnerPid, null);
        public void Dispose() => Environment.SetEnvironmentVariable(Consts.MCP.Server.Env.OwnerPid, _originalPid);

        // ---- the argument ----

        [Fact]
        public void Argument_IsUnsetByDefault_ReadFromTheEnvironment_AndCliWins()
        {
            new DataArguments(Array.Empty<string>()).OwnerProcessId.ShouldBeNull();

            Environment.SetEnvironmentVariable(Consts.MCP.Server.Env.OwnerPid, "41");
            new DataArguments(Array.Empty<string>()).OwnerProcessId.ShouldBe(41);
            new DataArguments(new[] { "owner-pid=42" }).OwnerProcessId.ShouldBe(42);
        }

        [Theory]
        [InlineData("owner-pid=0")]
        [InlineData("owner-pid=-5")]
        [InlineData("owner-pid=abc")]
        [InlineData("owner-pid=99999999999999")]
        [InlineData("owner-pid=")]
        public void Argument_Invalid_IsIgnored(string arg)
            => new DataArguments(new[] { arg }).OwnerProcessId.ShouldBeNull();

        [Fact]
        public async Task TheHost_WatchesOnlyWhenAnOwnerIsGiven()
        {
            await using (var host = await NoneAuthMcpHost.StartAsync())
                host.Services.GetServices<IHostedService>().OfType<OwnerProcessWatcher>().ShouldBeEmpty();

            await using (var host = await NoneAuthMcpHost.StartAsync(null, "owner-pid=" + Environment.ProcessId))
                host.Services.GetServices<IHostedService>().OfType<OwnerProcessWatcher>().ShouldHaveSingleItem();
        }

        // ---- the process ----

        [Fact]
        public void Process_Running_IsNotGone_AndKilled_IsGone()
        {
            using var child = StartSleeper();
            using var running = new OwnerProcess(child.Id);
            using var self = new OwnerProcess(Environment.ProcessId);
            self.IsGone().ShouldBeFalse();
            if (!OperatingSystem.IsLinux()) // there it is seen to be younger than this process, see the next tests
                running.IsGone().ShouldBeFalse();

            Kill(child);

            running.IsGone().ShouldBeTrue();
            new OwnerProcess(child.Id).IsGone().ShouldBeTrue("an owner gone before the first look is gone");
        }

        [Theory]
        [InlineData("S", 100, false)]
        [InlineData("Z", 100, true)]
        [InlineData("S", 101, true)] // another process has the id now
        public void LinuxProcess_SeenRunning_IsLookedAtAgain(string laterState, int laterStart, bool gone)
        {
            var (state, start) = ("S", 100);
            using var owner = new OwnerProcess(77, (string pid, out LinuxProcessStat stat)
                => LinuxProcessStat.TryParse(pid == "self" ? StatText("S", 1, 200) : StatText(state, 1, start), out stat));
            owner.IsGoneOnLinux().ShouldBeFalse();
            owner.IsGoneOnLinux().ShouldBeFalse();

            (state, start) = (laterState, laterStart);

            owner.IsGoneOnLinux().ShouldBe(gone);
        }

        [Fact]
        public void LinuxProcess_SeenRunning_ThenKilled_IsGone()
        {
            if (!OperatingSystem.IsLinux())
                return;
            using var child = StartSleeper();
            // The real stat of the child, and a server that started after it.
            using var owner = new OwnerProcess(child.Id, (string pid, out LinuxProcessStat stat)
                => pid == "self"
                    ? LinuxProcessStat.TryParse(StatText("S", 1, long.MaxValue), out stat)
                    : LinuxProcessStat.TryRead(pid, out stat));
            var goneWhileRunning = owner.IsGone();

            Kill(child);

            goneWhileRunning.ShouldBeFalse();
            owner.IsGone().ShouldBeTrue();
        }

        [Fact]
        public void Process_StartedAfterTheServer_IsNotTheOwner()
        {
            if (!OperatingSystem.IsLinux())
                return;
            Thread.Sleep(50); // start times are counted in 10 ms ticks
            using var child = StartSleeper();
            try
            {
                new OwnerProcess(child.Id).IsGone().ShouldBeTrue();
            }
            finally
            {
                Kill(child);
            }
        }

        [Fact]
        public void Process_OfAnotherUser_IsNotGone()
        {
            if (OperatingSystem.IsWindows())
                return;
            new OwnerProcess(1).IsGone().ShouldBeFalse();
        }

        [Theory]
        [InlineData("R", 1, false)]
        [InlineData("S", 40, false)]
        [InlineData("T", 1, false)]
        [InlineData("Z", 1, true)]
        [InlineData("Z", 7, false)] // only the main thread ended
        [InlineData("X", 1, true)]
        public void LinuxStat_TellsAnEndedProcess(string state, int threads, bool ended)
        {
            LinuxProcessStat.TryParse(StatText(state, threads, 123456), out var stat).ShouldBeTrue();

            stat.HasEnded.ShouldBe(ended);
            stat.StartTicks.ShouldBe(123456UL);
        }

        [Theory]
        [InlineData("")]
        [InlineData("77 (x) S 1 2")]
        public void LinuxStat_Unreadable_IsNotParsed(string text) => LinuxProcessStat.TryParse(text, out _).ShouldBeFalse();

        // ---- the watcher ----

        [Fact]
        public async Task Watcher_OwnerAlive_KeepsTheServer()
        {
            var lifetime = new FakeLifetime();
            using var watcher = new OwnerProcessWatcher(Environment.ProcessId, lifetime, null, Poll);
            await watcher.StartAsync(default);
            lifetime.Started.Cancel();

            await Task.Delay(Poll * 10);

            lifetime.ApplicationStopping.IsCancellationRequested.ShouldBeFalse();
            await watcher.StopAsync(default).WaitAsync(Soon);
        }

        [Fact]
        public async Task Watcher_OwnerGone_StopsTheServer_ButNotBeforeItStarted()
        {
            var lifetime = new FakeLifetime();
            using var child = StartSleeper();
            Kill(child);
            var exited = false;
            using var watcher = new OwnerProcessWatcher(child.Id, lifetime, null, Poll, TimeSpan.FromSeconds(2), () => exited = true);
            await watcher.StartAsync(default);
            await Task.Delay(Poll * 4);
            lifetime.ApplicationStopping.IsCancellationRequested.ShouldBeFalse();

            lifetime.Started.Cancel();
            await WaitAsync(lifetime.ApplicationStopping);
            lifetime.Stopped.Cancel();

            await Task.Delay(2500);
            exited.ShouldBeFalse("the host stopped in time");
        }

        [Fact]
        public async Task Watcher_StopHangs_ExitsTheProcess()
        {
            var lifetime = new FakeLifetime();
            lifetime.Started.Cancel();
            using var child = StartSleeper();
            Kill(child);
            var exited = new CancellationTokenSource();
            using var watcher = new OwnerProcessWatcher(child.Id, lifetime, null, Poll, TimeSpan.FromMilliseconds(300), exited.Cancel);

            await watcher.StartAsync(default);

            await WaitAsync(exited.Token);
            lifetime.ApplicationStopping.IsCancellationRequested.ShouldBeTrue("the graceful stop comes first");
        }

        static async Task WaitAsync(CancellationToken signal)
        {
            var reached = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = signal.Register(() => reached.TrySetResult(true));
            await reached.Task.WaitAsync(Soon);
        }

        static string StatText(string state, int threads, long startTicks)
            => $"77 (a ) Z (b) {state} 1 77 77 0 -1 4194560 1 2 3 4 5 6 7 8 20 0 {threads} 0 {startTicks} 1000 20 18446744073709551615 0\n";

        static Process StartSleeper()
            => Process.Start(OperatingSystem.IsWindows()
                ? new ProcessStartInfo("ping", "-n 120 127.0.0.1") { UseShellExecute = false, RedirectStandardOutput = true }
                : new ProcessStartInfo("sleep", "120") { UseShellExecute = false })!;

        static void Kill(Process process)
        {
            process.Kill();
            process.WaitForExit();
        }

        sealed class FakeLifetime : IHostApplicationLifetime
        {
            readonly CancellationTokenSource _stopping = new CancellationTokenSource();
            public CancellationTokenSource Started { get; } = new CancellationTokenSource();
            public CancellationTokenSource Stopped { get; } = new CancellationTokenSource();
            public CancellationToken ApplicationStarted => Started.Token;
            public CancellationToken ApplicationStopping => _stopping.Token;
            public CancellationToken ApplicationStopped => Stopped.Token;
            public void StopApplication() => _stopping.Cancel();
        }
    }
}
