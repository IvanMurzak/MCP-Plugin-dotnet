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
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.ReflectorNet.Utils;
using Xunit;
using Xunit.Abstractions;

namespace com.IvanMurzak.ReflectorNet.Tests.Utils
{
    public class MainThreadTests : BaseTest
    {
        static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        public MainThreadTests(ITestOutputHelper output) : base(output)
        {
        }

        [Fact]
        public void IsMainThread_OnMainContextThread_IsTrueRegardlessOfManagedThreadId()
        {
            using var loop = new SingleThreadContext();

            var result = loop.Invoke(() =>
            {
                var mainThread = new MainThread(SynchronizationContext.Current);
                return (mainThread.IsMainThread, Thread.CurrentThread.ManagedThreadId);
            });

            _output.WriteLine($"Main context thread id: {result.ManagedThreadId}");
            Assert.NotEqual(1, result.ManagedThreadId);
            Assert.True(result.IsMainThread);
        }

        [Fact]
        public void IsMainThread_OnOtherThread_IsFalse()
        {
            using var loop = new SingleThreadContext();
            var mainThread = new MainThread(loop);

            Assert.False(mainThread.IsMainThread);
        }

        [Fact]
        public void Run_OnMainContextThread_ExecutesInlineWithoutDeadlock()
        {
            using var loop = new SingleThreadContext();

            var result = loop.Invoke(() =>
            {
                var mainThread = new MainThread(SynchronizationContext.Current);
                var callerThreadId = Thread.CurrentThread.ManagedThreadId;
                return mainThread.Run(() => Thread.CurrentThread.ManagedThreadId == callerThreadId);
            });

            Assert.True(result);
        }

        [Fact]
        public async Task Run_FromOtherThread_ExecutesOnMainContextThread()
        {
            using var loop = new SingleThreadContext();
            var mainThread = new MainThread(loop);
            var callerThreadId = Thread.CurrentThread.ManagedThreadId;

            var task = mainThread.RunAsync(() => Thread.CurrentThread.ManagedThreadId);

            Assert.Same(task, await Task.WhenAny(task, Task.Delay(Timeout)));
            var executedOnThreadId = await task;
            Assert.Equal(loop.ThreadId, executedOnThreadId);
            Assert.NotEqual(callerThreadId, executedOnThreadId);
        }

        [Fact]
        public void DefaultConstructor_OnOtherContextThread_KeepsTypeInitContext()
        {
            // Make sure the type is initialized here, not on the loop thread below.
            _ = MainThread.Instance;
            using var loop = new SingleThreadContext();

            // Constructed on the loop thread, but the main context is the one captured at type initialization
            // (the test runner's), not the loop's: subclasses built on worker threads keep posting to it.
            var isMainOnLoop = loop.Invoke(() => new MainThread().IsMainThread);

            Assert.False(isMainOnLoop);
        }

        [Fact]
        public async Task RunAsync_WithoutMainContext_FromNonMainThread_ThrowsInvalidOperation()
        {
            var mainThread = new MainThread(null);

            // A thread-pool thread is never managed thread 1, so the fallback treats it as a non-main thread.
            var error = await Task.Run(() => Record.Exception(() => { mainThread.RunAsync(() => 0); }));

            Assert.IsType<InvalidOperationException>(error);
        }

        /// <summary>
        /// A dedicated thread that pumps this <see cref="SynchronizationContext"/>, like an engine main loop.
        /// </summary>
        sealed class SingleThreadContext : SynchronizationContext, IDisposable
        {
            readonly BlockingCollection<(SendOrPostCallback callback, object? state)> queue = new();
            readonly Thread thread;

            public int ThreadId => thread.ManagedThreadId;

            public SingleThreadContext()
            {
                thread = new Thread(Pump) { IsBackground = true, Name = nameof(SingleThreadContext) };
                thread.Start();
            }

            public override void Post(SendOrPostCallback d, object? state) => queue.Add((d, state));

            public T Invoke<T>(Func<T> func)
            {
                var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
                Post(_ =>
                {
                    try { tcs.SetResult(func()); }
                    catch (Exception e) { tcs.SetException(e); }
                }, null);
                if (!tcs.Task.Wait(Timeout))
                    throw new TimeoutException("Main context thread is blocked (deadlock).");
                return tcs.Task.Result;
            }

            void Pump()
            {
                SetSynchronizationContext(this);
                foreach (var (callback, state) in queue.GetConsumingEnumerable())
                    callback(state);
            }

            public void Dispose()
            {
                queue.CompleteAdding();
                // A deadlocked pump never exits: leave its queue alive rather than fault the test host.
                if (thread.Join(Timeout))
                    queue.Dispose();
            }
        }
    }
}
