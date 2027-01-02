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
using System.Text.Json;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Tests.Infrastructure;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Tests.Mcp
{
    public class ToolFailureLogTests
    {
        private const string Pending = "Scripts are compiling and reload next, so this snippet was not run";
        public static class Tools
        {
            public static string Execute(string kind)
            {
                if (kind == "reload") throw new ToolUnavailableException(Pending, notExecuted: true);
                if (kind == "ran") throw new InvalidOperationException(Pending);
                if (kind == "fault") throw new NullReferenceException("framework fault");
                if (kind == "reject") throw new InvalidOperationException("invalid operation");
                return "done";
            }
        }

        private static RunTool Runner(CapturingLogger logger) => RunTool.CreateFromStaticMethod(new Reflector(), logger,
            "csharp-exec", typeof(Tools).GetMethod(nameof(Tools.Execute))!, title: "csharp-exec");

        private static McpToolManager Manager(CapturingLogger logger, RunTool? runner = null)
        {
            var reflector = new Reflector();
            var tools = new ToolRunnerCollection(reflector, logger);
            tools["csharp-exec"] = runner ?? Runner(logger);
            return new McpToolManager(new TypedLogger<McpToolManager>(logger), reflector, tools);
        }

        private static Dictionary<string, JsonElement> Args(string kind) => new Dictionary<string, JsonElement>
        {
            ["kind"] = JsonSerializer.SerializeToElement(kind)
        };

        [Theory]
        [InlineData("reject", ResponseErrorKind.BadRequest, LogLevel.Warning)]
        [InlineData("fault", ResponseErrorKind.Internal, LogLevel.Error)]
        [InlineData("ran", ResponseErrorKind.BadRequest, LogLevel.Warning)]
        public async Task ManagedFailureIsLoggedOnceWithoutChangingItsResponse(string kind, ResponseErrorKind expected, LogLevel level)
        {
            var logger = new CapturingLogger();
            using var manager = Manager(logger);
            var response = await manager.RunCallTool(new RequestCallTool("one", "csharp-exec", Args(kind)));
            response.RequestID.ShouldBe("one");
            response.ErrorKind.ShouldBe(expected);
            ResponseCallTool.IsNotExecuted(response).ShouldBeFalse();
            logger.AtOrAbove(LogLevel.Warning).Count.ShouldBe(1);
            logger.AtOrAbove(level).Count.ShouldBe(1);
            logger.Exceptions.Count.ShouldBe(1);
            logger.Exceptions[0].ToString().ShouldContain(nameof(Tools.Execute));
        }

        [Fact]
        public async Task ElevenRefusalsProduceOneWarningAndACountedSummaryOnDispose()
        {
            var logger = new CapturingLogger();
            var manager = Manager(logger);
            for (var i = 0; i < 11; i++)
            {
                var response = await manager.RunCallTool(new RequestCallTool("reload-" + i, "csharp-exec", Args("reload")));
                response.RequestID.ShouldBe("reload-" + i);
                ResponseCallTool.IsNotExecuted(response).ShouldBeTrue();
                response.ErrorKind.ShouldBe(ResponseErrorKind.Unavailable);
            }
            logger.Warnings.Count.ShouldBe(1);
            manager.Dispose();
            logger.Warnings.Count.ShouldBe(2);
            logger.Warnings.Last().ShouldContain("11 total (10 repeated warnings suppressed)");
            manager.Dispose();
            logger.Warnings.Count.ShouldBe(2);
        }

        [Fact]
        public async Task ARealErrorWithReloadTextIsNeverGrouped()
        {
            var logger = new CapturingLogger();
            using var manager = Manager(logger);
            for (var i = 0; i < 3; i++)
                await manager.RunCallTool(new RequestCallTool("ran-" + i, "csharp-exec", Args("ran")));
            logger.Warnings.Count.ShouldBe(3);
        }

        [Fact]
        public async Task StandaloneUseOfTheSameRunnerStillLogsAfterTheManagedCall()
        {
            var logger = new CapturingLogger();
            var runner = Runner(logger);
            using var manager = Manager(logger, runner);
            await manager.RunCallTool(new RequestCallTool("managed", "csharp-exec", Args("reject")));
            logger.Warnings.Count.ShouldBe(1);
            await runner.Run("standalone", Args("reject"));
            logger.Warnings.Count.ShouldBe(2);
            logger.Warnings.Last().ShouldStartWith("Tool execution failed");
        }

        [Fact]
        public async Task ConcurrentCallsEachRetainOneLogAndTheirRequestId()
        {
            var logger = new CapturingLogger();
            using var manager = Manager(logger);
            var calls = Enumerable.Range(0, 10).Select(i => manager.RunCallTool(new RequestCallTool("parallel-" + i, "csharp-exec", Args("reject"))));
            var responses = await Task.WhenAll(calls);
            responses.Select(r => r.RequestID).Distinct().Count().ShouldBe(10);
            logger.Warnings.Count.ShouldBe(10);
        }

        [Fact]
        public void ALongReloadWindowEmitsBoundedSummariesAndRestartsAfterSuccess()
        {
            var now = DateTime.UtcNow;
            var log = new ToolFailureLog(() => now);
            var logger = new CapturingLogger();
            var refusal = ResponseCallTool.NotExecuted(Pending);
            for (var i = 0; i < 11; i++) log.Write(logger, "csharp-exec", refusal, null);
            now += TimeSpan.FromSeconds(5);
            log.Write(logger, "csharp-exec", refusal, null);
            logger.Warnings.Count.ShouldBe(3); // first, previous-window count, new-window first
            log.Write(logger, "csharp-exec", refusal, null);
            log.Write(logger, "csharp-exec", ResponseCallTool.Success(), null);
            logger.Warnings.Last().ShouldContain("2 total");
            var before = logger.Warnings.Count;
            log.Write(logger, "csharp-exec", refusal, null);
            logger.Warnings.Count.ShouldBe(before + 1);
        }

        [Fact]
        public void OtherToolsAndDifferentMessagesAreNotSilenced()
        {
            var log = new ToolFailureLog();
            var logger = new CapturingLogger();
            log.Write(logger, "other-tool", ResponseCallTool.NotExecuted(Pending), null);
            log.Write(logger, "other-tool", ResponseCallTool.NotExecuted(Pending), null);
            logger.Warnings.Count.ShouldBe(2);
            log.Write(logger, "csharp-exec", ResponseCallTool.NotExecuted(Pending), null);
            log.Write(logger, "csharp-exec", ResponseCallTool.NotExecuted(Pending + " different cause"), null);
            logger.Warnings.Count.ShouldBe(4);
        }

        [Fact]
        public void ManagedScopeDoesNotSuppressDifferentRunnersRequestsOrStandaloneWork()
        {
            var logger = new CapturingLogger();
            var one = Runner(logger);
            var other = Runner(logger);
            var exception = new Exception("original");
            using (var scope = new ManagedToolLogScope(one, "one"))
            {
                ManagedToolLogScope.Capture(other, "one", exception).ShouldBeFalse();
                ManagedToolLogScope.Capture(one, "other-request", exception).ShouldBeFalse();
                ManagedToolLogScope.Capture(one, "one", exception).ShouldBeTrue();
                scope.Exception.ShouldBeSameAs(exception);
            }
            ManagedToolLogScope.Capture(one, "one", exception).ShouldBeFalse();
        }

        [Fact]
        public async Task AScopedAsyncCallDoesNotSuppressAnUnrelatedCallOnTheSameRunner()
        {
            var logger = new CapturingLogger();
            var runner = Runner(logger);
            var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task Managed()
            {
                using var scope = new ManagedToolLogScope(runner, "managed");
                started.SetResult(true);
                await release.Task;
                var result = await runner.Run("managed", Args("reject"));
                result.ErrorKind.ShouldBe(ResponseErrorKind.BadRequest);
                scope.Exception.ShouldNotBeNull();
            }
            var managed = Managed();
            await started.Task;
            try
            {
                await runner.Run("unrelated", Args("reject"));
                logger.Warnings.Count.ShouldBe(1);
            }
            finally
            {
                release.TrySetResult(true);
                await managed;
            }
            logger.Warnings.Count.ShouldBe(1);
        }

        [Fact]
        public void LegacyNameGroupsOnlyStructuredNotExecutedRefusals()
        {
            var log = new ToolFailureLog();
            var logger = new CapturingLogger();
            for (var i = 0; i < 3; i++) log.Write(logger, "script-execute", ResponseCallTool.NotExecuted(Pending), null);
            log.Flush(logger);
            logger.Warnings.Count.ShouldBe(2);
            log.Write(logger, "script-execute", ResponseCallTool.Error(Pending, ResponseErrorKind.Unavailable), null);
            log.Write(logger, "script-execute", ResponseCallTool.Error(Pending, ResponseErrorKind.Unavailable), null);
            logger.Warnings.Count.ShouldBe(4);
        }

        [Fact]
        public async Task BackgroundWorkDoesNotInheritSuppressionAfterTheScopeEnds()
        {
            var logger = new CapturingLogger();
            var runner = Runner(logger);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<ResponseCallTool> background;
            using (var scope = new ManagedToolLogScope(runner, "one"))
            {
                background = Task.Run(async () =>
                {
                    await release.Task;
                    return await runner.Run("one", Args("reject"));
                });
            }
            release.SetResult(true);
            await background;
            logger.Warnings.Count.ShouldBe(1);
        }
    }
}
