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
using com.IvanMurzak.McpPlugin.Common.Hub.Client;
using com.IvanMurzak.McpPlugin.Common.Model;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.McpPlugin
{
    public partial class McpManager
    {
        /// <summary>
        /// The hubs the MCP server calls: they forward to the managers and count each call, prompt get and
        /// resource read in <see cref="RequestActivity"/>. List requests pass through uncounted. A tool or
        /// system tool call whose request id is already running or just finished is not run again
        /// (see <see cref="DuplicateRequestGuard{T}"/>), unless it answered that it did not run
        /// (<see cref="ResponseCallTool.NotExecuted"/>): the server's re-send of that id runs. Each tool and system
        /// tool call, prompt get and resource read gets its own <see cref="ToolCallCancellation.Token"/>, which the
        /// server's <see cref="CancelCall"/> fires (see <see cref="CallCancellationRegistry"/>). The token is not passed as the managers' cancellation
        /// token: <see cref="RunTool"/> would stop awaiting the tool and answer while it still runs.
        /// </summary>
        sealed class TrackedHubs : IClientToolHub, IClientPromptHub, IClientResourceHub, IClientSystemToolHub, IClientCallCancellation
        {
            readonly McpManager _owner;
            readonly SemaphoreSlim _oneAtATime = new SemaphoreSlim(1, 1);
            readonly DuplicateRequestGuard<ResponseData<ResponseCallTool>> _toolCalls;
            readonly DuplicateRequestGuard<ResponseData<ResponseCallTool>> _systemToolCalls;

            public TrackedHubs(McpManager owner)
            {
                _owner = owner;
                _toolCalls = new(owner._logger, forget: ResponseCallTool.IsNotExecuted);
                _systemToolCalls = new(owner._logger, forget: ResponseCallTool.IsNotExecuted);
            }

            McpRequestActivity Activity => _owner.RequestActivity;
            CallCancellationRegistry Cancellations => _owner.CallCancellations;

            public Task<ResponseData<ResponseCallTool>> RunCallTool(RequestCallTool request)
                => _toolCalls.Run(request?.RequestID, () => Activity.Track(() => Cancellations.Run(request?.RequestID, default,
                    () => _owner._tools!.RunCallTool(request!))));

            public Task<ResponseData<ResponseListTool[]>> RunListTool(RequestListTool request, CancellationToken cancellationToken = default)
                => _owner._tools!.RunListTool(request, cancellationToken);

            public Task<ResponseData<ResponseGetPrompt>> RunGetPrompt(RequestGetPrompt request)
                => Activity.Track(() => Cancellations.Run(request?.RequestID, default,
                    () => Answer(request?.RequestID, "get the prompt", () => OneAtATime(() => _owner._prompts!.RunGetPrompt(request!))), cancelPrevious: true));

            public Task<ResponseData<ResponseListPrompts>> RunListPrompts(RequestListPrompts request, CancellationToken cancellationToken = default)
                => _owner._prompts!.RunListPrompts(request, cancellationToken);

            public Task<ResponseData<ResponseResourceContent[]>> RunResourceContent(RequestResourceContent request)
                => Activity.Track(() => Cancellations.Run(request?.RequestID, default,
                    () => Answer(request?.RequestID, "read the resource", () => OneAtATime(() => _owner._resources!.RunResourceContent(request!))), cancelPrevious: true));

            // Off the SignalR invocation loop the methods of prompts and resources would overlap; on it they never did
            // (up to their first await). One whose caller gives up stops waiting for one that hangs.
            async Task<T> OneAtATime<T>(Func<Task<T>> run)
            {
                await _oneAtATime.WaitAsync(ToolCallCancellation.Token).ConfigureAwait(false);
                Task<T> running;
                try
                {
                    running = run();
                }
                finally
                {
                    _oneAtATime.Release();
                }
                return await running.ConfigureAwait(false);
            }

            public Task<ResponseData<ResponseListResource[]>> RunListResources(RequestListResources request, CancellationToken cancellationToken = default)
                => Answer(request?.RequestID, "list the resources", () => _owner._resources!.RunListResources(request!, cancellationToken));

            // What the request threw becomes its answer with the reason. An exception would reach the server as a failed
            // invocation: without the reason when reflection wraps it, and repeated ten times by older servers.
            async Task<ResponseData<T>> Answer<T>(string? requestId, string what, Func<Task<ResponseData<T>>> run)
            {
                try
                {
                    return await run().ConfigureAwait(false);
                }
                catch (Exception ex) when (ToolCallCancellation.IsCallCancelled(ex))
                {
                    _owner._logger.LogInformation("Stopped to {what}: the caller cancelled the request.", what);
                    return ResponseData<T>.Error(requestId ?? string.Empty, $"Stopped to {what}: the caller went away.");
                }
                catch (Exception ex)
                {
                    return ResponseData<T>.Error(requestId ?? string.Empty, $"Failed to {what}: {RunTool.Unwrap(ex).Message}", ResponseErrorKind.Internal)
                        .Log(_owner._logger, ex: ex);
                }
            }

            public Task<ResponseData<ResponseResourceTemplate[]>> RunResourceTemplates(RequestListResourceTemplates request, CancellationToken cancellationToken = default)
                => _owner._resources!.RunResourceTemplates(request, cancellationToken);

            public Task<ResponseData<ResponseCallTool>> RunSystemTool(RequestCallTool request, CancellationToken cancellationToken = default)
                => _systemToolCalls.Run(request?.RequestID, () => Activity.Track(() => Cancellations.Run(request?.RequestID, cancellationToken,
                    () => _owner._systemTools!.RunSystemTool(request!, cancellationToken))));

            public Task<ResponseData<ResponseListTool[]>> RunListSystemTool(RequestListTool request, CancellationToken cancellationToken = default)
                => _owner._systemTools!.RunListSystemTool(request, cancellationToken);

            public void CancelCall(RequestCancelCall request)
                => Cancellations.Cancel(request?.RequestID);
        }
    }
}
