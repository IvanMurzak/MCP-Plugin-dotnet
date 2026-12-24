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
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.AgentConfig;
using com.IvanMurzak.McpPlugin.Tests.Infrastructure;
using R3;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Tests.Network.Connection.Credentials
{
    /// <summary>
    /// DEV-849: a provider constructed before the computer signed in, or under another account, follows the machine
    /// store by itself (<see cref="PluginCredentialProvider"/>), and a connection knows when the credential it
    /// presented is out of date (<see cref="PresentedCredential"/>).
    /// </summary>
    public sealed class SignInWatchTests : IDisposable
    {
        static readonly TimeSpan Period = TimeSpan.FromMilliseconds(50);

        readonly string _root = Path.Combine(Path.GetTempPath(), "agd-signin-" + Guid.NewGuid().ToString("N"));
        string BaseDir => Path.Combine(_root, ".ai-game-dev");
        readonly FakeTokenRefresher _refresher = new FakeTokenRefresher(TokenRefreshResult.Failure("must never be called"));

        public void Dispose()
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }

        MachineCredentialStore Store() => new MachineCredentialStore(BaseDir);

        PluginCredentialProvider Provider(TimeSpan? period = null)
            => new PluginCredentialProvider(Store(), _refresher, storeWatchPeriod: period ?? Period);

        void SignIn(string access, string? subject) => Store().Write(Document(access, subject));

        static MachineCredentials Document(string access, string? subject) => new MachineCredentials
        {
            ServerTarget = "https://ai-game.dev",
            Subject = subject,
            Families = new MachineCredentialFamilies
            {
                Plugin = new MachineCredentialFamily
                {
                    AccessToken = access,
                    RefreshToken = "RT-" + access,
                    ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
                    ClientId = "unity-editor",
                },
            },
        };

        static string Jwt(string sub)
        {
            static string Part(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return Part("{\"alg\":\"none\"}") + "." + Part("{\"sub\":\"" + sub + "\"}") + ".sig";
        }

        static async Task Until(Func<bool> condition)
        {
            for (var i = 0; i < 500 && !condition(); i++)
                await Task.Delay(20);
            condition().ShouldBeTrue();
        }

        /// <summary>Long enough for several watch ticks: for asserting that nothing happened.</summary>
        static Task SeveralTicks() => Task.Delay(TimeSpan.FromMilliseconds(600));

        [Fact]
        public async Task SignedOut_AdoptsASignInMadeElsewhere_OnlyReadingTheStore()
        {
            using var provider = Provider();
            provider.State.CurrentValue.ShouldBe(AuthState.SignedOut);

            SignIn("A1", "account-a");
            var written = File.ReadAllBytes(Store().CredentialsPath);

            await Until(() => provider.IsSignedIn);
            provider.Subject.ShouldBe("account-a");
            (await provider.GetAccessTokenAsync()).ShouldBe("A1");
            _refresher.Requests.ShouldBeEmpty();
            File.ReadAllBytes(Store().CredentialsPath).ShouldBe(written);
        }

        [Fact]
        public async Task SignedOut_TokenRequestFindsTheSignIn_WithoutWaitingForTheWatch()
        {
            using var provider = Provider(Timeout.InfiniteTimeSpan);
            SignIn("A1", "account-a");
            (await provider.GetAccessTokenAsync()).ShouldBe("A1");
            provider.State.CurrentValue.ShouldBe(AuthState.SignedIn);
        }

        [Fact]
        public async Task HalfFinishedSignIn_IsNotASignIn_UntilThePluginTokenIsThere()
        {
            using var provider = Provider();
            Store().Write(new MachineCredentials
            {
                Subject = "account-a",
                Families = new MachineCredentialFamilies { Agent = new MachineCredentialFamily { AccessToken = "AGENT", RefreshToken = "RT" } },
            });
            await SeveralTicks();
            provider.State.CurrentValue.ShouldBe(AuthState.SignedOut);

            SignIn("A1", "account-a");
            await Until(() => provider.IsSignedIn);
        }

        [Fact]
        public async Task SignedIn_FollowsAnAccountChange_ButNotTheSameAccountsNewTokens_NorASignOut()
        {
            SignIn("A1", "account-a");
            using var provider = Provider();
            var changes = 0;
            using var subscription = provider.OnAccountChanged.Subscribe(_ => Interlocked.Increment(ref changes));

            SignIn("A2", "account-a");
            await SeveralTicks();
            (await provider.GetAccessTokenAsync()).ShouldBe("A1"); // a peer's rotation is the refresh path's business

            Store().Delete();
            await SeveralTicks();
            provider.State.CurrentValue.ShouldBe(AuthState.SignedIn);

            SignIn("B1", "account-b");
            await Until(() => provider.Subject == "account-b");
            (await provider.GetAccessTokenAsync()).ShouldBe("B1");
            await Until(() => Volatile.Read(ref changes) == 1);
            _refresher.Requests.ShouldBeEmpty();
        }

        [Fact]
        public async Task AccountSwitchInProgress_IsNotAChange_WhileThePluginTokenIsStillThePreviousAccounts()
        {
            var tokenA = Jwt("account-a");
            SignIn(tokenA, "account-a");
            using var provider = Provider();

            SignIn(tokenA, "account-b"); // the login commit's first hold: new owner, old plugin family
            await SeveralTicks();
            provider.Subject.ShouldBe("account-a");

            SignIn(Jwt("account-b"), "account-b");
            await Until(() => provider.Subject == "account-b");
        }

        [Fact]
        public async Task AccountSwitchInProgress_WithOpaqueTokens_EndsOnTheNewAccountsToken()
        {
            SignIn("A1", "account-a");
            using var provider = Provider();
            SignIn("A1", "account-b");
            await SeveralTicks();
            provider.Subject.ShouldBe("account-a");

            SignIn("B1", "account-b");
            await Until(() => provider.Subject == "account-b");
            (await provider.GetAccessTokenAsync()).ShouldBe("B1");
        }

        [Fact]
        public async Task SignInRequired_TakesTheNewerTokenItPassedOverWhileSignedIn()
        {
            SignIn("A1", "account-a");
            using var provider = new PluginCredentialProvider(Store(), refresher: null, storeWatchPeriod: Period);
            SignIn("A2", "account-a");
            await SeveralTicks();

            (await provider.RefreshAsync()).ShouldBeFalse(); // no refresher: sign-in required
            await Until(() => provider.IsSignedIn);
            (await provider.GetAccessTokenAsync()).ShouldBe("A2");
        }

        [Fact]
        public async Task UnreadableStoreAtStart_RecoversWhenTheStoreBecomesReadable()
        {
            Directory.CreateDirectory(BaseDir);
            File.WriteAllText(Store().CredentialsPath, "not a credential document");
            using var provider = Provider();
            provider.State.CurrentValue.ShouldBe(AuthState.SignInRequired);

            File.Delete(Store().CredentialsPath);
            SignIn("A1", "account-a");
            await Until(() => provider.IsSignedIn);
        }

        [Fact]
        public async Task SignOut_WithTheStoreLeftBehind_DoesNotSignBackIn_ButANewSignInDoes()
        {
            SignIn("A1", "account-a");
            using var provider = Provider();
            provider.SignOut();
            provider.SignOut(); // a second click must not forget what the first one dropped
            SignIn("A1", "account-a"); // what a busy lock leaves on disk

            await SeveralTicks();
            (await provider.GetAccessTokenAsync()).ShouldBeNull();

            SignIn("A2", "account-a");
            await Until(() => provider.IsSignedIn);
        }

        [Fact]
        public async Task ProviderDroppedWithoutDispose_IsCollected()
        {
            var dropped = CreateAndDrop();
            for (var i = 0; i < 100 && dropped.IsAlive; i++)
            {
                await Task.Delay(50);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            dropped.IsAlive.ShouldBeFalse();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference CreateAndDrop() => new WeakReference(Provider());

        // ── What a connection presented ──

        [Fact]
        public async Task Presented_NothingThenASignIn_IsOutdated_ThroughAHostsOwnCallback()
        {
            using var provider = Provider(Timeout.InfiniteTimeSpan);
            var credential = new PresentedCredential(async () =>
            {
                var token = await provider.GetAccessTokenAsync().ConfigureAwait(false);
                return string.IsNullOrEmpty(token) ? null : token;
            });
            (await credential.IsOutdatedAsync()).ShouldBeFalse(); // not connected yet

            (await credential.PresentAsync()).ShouldBeNull();
            (await credential.IsOutdatedAsync()).ShouldBeFalse();

            SignIn("A1", "account-a");
            (await credential.IsOutdatedAsync()).ShouldBeTrue();
            (await credential.PresentAsync()).ShouldBe("A1");
            (await credential.IsOutdatedAsync()).ShouldBeFalse();
        }

        [Fact]
        public async Task Presented_AnotherAccount_IsOutdated_WithoutAskingTheHostAgain()
        {
            SignIn("A1", "account-a");
            using var provider = Provider();
            var asked = 0;
            var credential = new PresentedCredential(() => { asked++; return provider.GetAccessTokenAsync(); });
            await credential.PresentAsync();
            (await credential.IsOutdatedAsync()).ShouldBeFalse();

            SignIn("B1", "account-b");
            await Until(() => provider.Subject == "account-b");
            (await credential.IsOutdatedAsync()).ShouldBeTrue();
            asked.ShouldBe(1);
        }

        [Fact]
        public async Task Presented_AndDenied_AnyOtherTokenIsWorthATry_ButNotTheDeniedOne()
        {
            SignIn("A1", "account-a");
            using var provider = Provider();
            var credential = new PresentedCredential(provider.AsAccessTokenProvider());
            await credential.PresentAsync();
            (await credential.IsOutdatedAsync(denied: true)).ShouldBeFalse();

            Store().Delete();
            await provider.RefreshAsync(); // finds the store gone: signed out by another tool
            provider.State.CurrentValue.ShouldBe(AuthState.SignedOut);
            (await credential.IsOutdatedAsync(denied: true)).ShouldBeFalse();

            SignIn("A2", "account-a");
            await Until(() => provider.IsSignedIn);
            (await credential.IsOutdatedAsync()).ShouldBeFalse();
            (await credential.IsOutdatedAsync(denied: true)).ShouldBeTrue();
        }

        [Fact]
        public async Task Presented_ATokenAlreadyDead_TheSameAccountsNewSignInIsOutdatingIt()
        {
            SignIn("A1", "account-a");
            using var provider = new PluginCredentialProvider(Store(), refresher: null, storeWatchPeriod: Period);
            (await provider.RefreshAsync()).ShouldBeFalse(); // sign-in required
            var credential = new PresentedCredential(provider.AsAccessTokenProvider());
            (await credential.PresentAsync()).ShouldBe("A1");
            (await credential.IsOutdatedAsync()).ShouldBeFalse();

            SignIn("A2", "account-a");
            await Until(() => provider.IsSignedIn);
            (await credential.IsOutdatedAsync()).ShouldBeTrue();
        }

        [Fact]
        public async Task Presented_TokenOfTheHostItself_IsNeverOutdated_WhateverTheProviderDoes()
        {
            SignIn("A1", "account-a");
            using var provider = Provider();
            var credential = new PresentedCredential(async () => { await provider.GetAccessTokenAsync(); return "fixed"; });
            (await credential.PresentAsync()).ShouldBe("fixed");

            SignIn("B1", "account-b");
            await Until(() => provider.Subject == "account-b");
            (await credential.IsOutdatedAsync()).ShouldBeFalse();
        }

        [Fact]
        public async Task Presented_HostReplacedItsProvider_FollowsTheNewOne()
        {
            SignIn("A1", "account-a");
            var provider = Provider(Timeout.InfiniteTimeSpan);
            var credential = new PresentedCredential(() => provider.GetAccessTokenAsync());
            await credential.PresentAsync();

            void Reload()
            {
                provider.Dispose();
                provider = Provider(Timeout.InfiniteTimeSpan);
            }

            Reload();
            (await credential.IsOutdatedAsync()).ShouldBeFalse(); // same account

            Store().Delete();
            Reload();
            (await credential.IsOutdatedAsync()).ShouldBeFalse(); // signed out: the connection stays

            SignIn("A2", "account-a");
            (await credential.IsOutdatedAsync()).ShouldBeTrue();
            provider.Dispose();
        }
    }
}
