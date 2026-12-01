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
using System.Threading;
using System.Threading.Tasks;

namespace com.IvanMurzak.ReflectorNet.Utils
{
    // ConfigureAwait(true): the continuations here stay on the caller's (engine main) thread, as they always did.
    public static class ExtensionsTask
    {
        public static async Task WithCancellation(this Task task, CancellationToken cancellationToken)
        {
            var tcs = new TaskCompletionSource<bool>();
            using (cancellationToken.Register(s => ((TaskCompletionSource<bool>)s!).TrySetResult(true), tcs))
            {
                if (task != await Task.WhenAny(task, tcs.Task).ConfigureAwait(true))
                    throw new OperationCanceledException(cancellationToken);
            }
            await task.ConfigureAwait(true); // propagate exceptions
        }

        public static async Task<T> WithCancellation<T>(this Task<T> task, CancellationToken cancellationToken)
        {
            var tcs = new TaskCompletionSource<T>();
            using (cancellationToken.Register(s => ((TaskCompletionSource<T>)s!).TrySetResult(default!), tcs))
            {
                if (task != await Task.WhenAny(task, tcs.Task).ConfigureAwait(true))
                    throw new OperationCanceledException(cancellationToken);
            }
            return await task.ConfigureAwait(true); // propagate exceptions and result
        }
    }
}
