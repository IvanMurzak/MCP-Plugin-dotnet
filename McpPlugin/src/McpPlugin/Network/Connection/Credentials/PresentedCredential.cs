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
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR.Client;

namespace com.IvanMurzak.McpPlugin
{
    /// <summary>
    /// The credential ONE hub connection presents: wraps <see cref="ConnectionConfig.CredentialProvider"/> and
    /// remembers the last answer, so the connection can tell that it is out of date (<see cref="IsOutdatedAsync"/>)
    /// — the server never tells a plugin that it joined without an account.
    /// <para>
    /// The host's callback is opaque (it picks a token by connection mode), so the
    /// <see cref="PluginCredentialProvider"/> behind it reports itself through <see cref="Note"/>: hosts need no
    /// wiring of their own, and a token from anywhere else (a fixed string) is never seen as outdated.
    /// </para>
    /// </summary>
    internal sealed class PresentedCredential
    {
        sealed class Answer
        {
            public string? Token;
            public PluginCredentialProvider? Provider;
            public string? Account;
            public bool Dead;
        }

        static readonly AsyncLocal<Answer?> _resolving = new AsyncLocal<Answer?>();

        static readonly ConditionalWeakTable<HubConnection, PresentedCredential> _byConnection = new ConditionalWeakTable<HubConnection, PresentedCredential>();

        readonly Func<Task<string?>> _source;
        Answer? _presented;

        public PresentedCredential(Func<Task<string?>> source)
            => _source = source ?? throw new ArgumentNullException(nameof(source));

        internal static void Attach(HubConnection connection, PresentedCredential credential) => _byConnection.Add(connection, credential);

        /// <summary>The credential <paramref name="connection"/> presents, or null for one built without a credential provider.</summary>
        internal static PresentedCredential? Of(HubConnection connection)
            => _byConnection.TryGetValue(connection, out var credential) ? credential : null;

        /// <summary>
        /// Called by a provider that hands out <paramref name="token"/>, inside the host's callback. <paramref name="dead"/>:
        /// it already knows that the user must sign in again.
        /// </summary>
        internal static void Note(PluginCredentialProvider provider, string token, string? account, bool dead)
        {
            var answer = _resolving.Value;
            if (answer == null)
                return; // asked for by something other than a connection
            answer.Token = token;
            answer.Provider = provider;
            answer.Account = account;
            answer.Dead = dead;
        }

        /// <summary>The connection's access-token callback.</summary>
        public async Task<string?> PresentAsync()
        {
            var answer = await ResolveAsync().ConfigureAwait(false);
            Volatile.Write(ref _presented, answer);
            return answer.Token;
        }

        /// <summary>
        /// True when a new connection would sign in differently: this one presented no credential and there is one
        /// now, or the provider moved to another account. After the server denied the credential
        /// (<paramref name="denied"/>), or when the token was dead already (a local server keeps such a connection open,
        /// unregistered), any other token counts, also the same account's. No I/O: the callback runs
        /// again only for a connection without a credential, or once after the host replaced its provider.
        /// </summary>
        public async Task<bool> IsOutdatedAsync(bool denied = false)
        {
            var presented = Volatile.Read(ref _presented);
            if (presented == null)
                return false;
            denied |= presented.Dead;

            if (!string.IsNullOrEmpty(presented.Token))
            {
                if (presented.Provider == null)
                    return false;
                if (!presented.Provider.IsDisposed)
                    return denied
                        ? presented.Provider.CurrentToken is { } token && token != presented.Token
                        : IsAnotherAccount(presented.Account, presented.Provider.Account);
            }

            var now = await ResolveAsync().ConfigureAwait(false);
            if (string.IsNullOrEmpty(now.Token))
            {
                // Signed out: the open connection stays as it is, and the next sign-in is a change.
                Interlocked.CompareExchange(ref _presented, now, presented);
                return false;
            }
            if (string.IsNullOrEmpty(presented.Token) || IsAnotherAccount(presented.Account, now.Account)
                || (denied && now.Token != presented.Token))
                return true;
            Interlocked.CompareExchange(ref _presented, now, presented);
            return false;
        }

        /// <summary>An account that is not known (an old server's opaque token) never counts as another one.</summary>
        internal static bool IsAnotherAccount(string? before, string? now)
            => before != null && now != null && !string.Equals(before, now, StringComparison.Ordinal);

        async Task<Answer> ResolveAsync()
        {
            var answer = new Answer();
            _resolving.Value = answer; // flows into the callback only: an async method restores it for its caller
            var token = await _source().ConfigureAwait(false);
            if (!string.Equals(token, answer.Token, StringComparison.Ordinal))
            {
                // The host chose another token than the provider's.
                answer.Provider = null;
                answer.Account = null;
                answer.Dead = false;
            }
            answer.Token = token;
            return answer;
        }
    }
}
