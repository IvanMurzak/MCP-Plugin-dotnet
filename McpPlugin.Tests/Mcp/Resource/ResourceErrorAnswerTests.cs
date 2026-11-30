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
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Tests.Mcp.Resource
{
    /// <summary>The hub answers what a resource threw with its reason, so no server takes it for a failed invocation and repeats it.</summary>
    [Collection("McpPlugin")]
    public class ResourceErrorAnswerTests
    {
        static int _lists;

        public static class Resources
        {
            public static ResponseResourceContent[] Sync(string uri) => throw new InvalidOperationException("sync reason");
            public static async Task<ResponseResourceContent[]> Async(string uri) { await Task.Yield(); throw new InvalidOperationException("async reason"); }
            public static ResponseResourceContent[] Argument(string uri, int id) => throw new InvalidOperationException("not reached");
            public static string Wrong(string uri) => "text";
            public static ResponseListResource[] List() { _lists++; return Array.Empty<ResponseListResource>(); }
            public static ResponseListResource[] BadList() => throw new InvalidOperationException("list reason");
        }

        static McpManager Manager(string list = nameof(Resources.List), string route = "t://sync", string method = nameof(Resources.Sync))
        {
            var reflector = new Reflector();
            MethodInfo M(string name) => typeof(Resources).GetMethod(name)!;
            return new McpManager(NullLogger<McpManager>.Instance, reflector, resources: new McpResourceManager(NullLogger<McpResourceManager>.Instance, reflector, new ResourceRunnerCollection(reflector, null)
            {
                ["r"] = new RunResource(route, "r", RunResourceContent.CreateFromStaticMethod(reflector, NullLogger.Instance, M(method)), RunResourceList.CreateFromStaticMethod(reflector, NullLogger.Instance, M(list))),
            }));
        }

        [Theory]
        [InlineData("t://sync", nameof(Resources.Sync), "t://sync", "sync reason")]
        [InlineData("t://async", nameof(Resources.Async), "t://async", "async reason")]
        [InlineData("t://n/{id}", nameof(Resources.Argument), "t://n/x", "'id'")]
        [InlineData("t://wrong", nameof(Resources.Wrong), "t://wrong", "did not return a valid")]
        [InlineData("t://sync", nameof(Resources.Sync), "no://such", "No route matches the URI: no://such")]
        public async Task AnErrorOfARead_IsAnAnswerWithTheReason(string route, string method, string uri, string reason)
        {
            var answer = await Manager(route: route, method: method).ResourceHub!.RunResourceContent(new RequestResourceContent(uri) { RequestID = "id" });
            answer.Status.ShouldBe(ResponseStatus.Error);
            answer.RequestID.ShouldBe("id");
            answer.Message!.ShouldStartWith("Failed to read the resource: ");
            answer.Message!.ShouldContain(reason);
        }

        [Fact]
        public async Task AnErrorOfAList_IsAnAnswerWithTheReason()
        {
            var answer = await Manager(nameof(Resources.BadList)).ResourceHub!.RunListResources(new RequestListResources());
            answer.Status.ShouldBe(ResponseStatus.Error);
            answer.Message.ShouldBe("Failed to list the resources: list reason");
        }

        [Fact]
        public async Task AListMethod_RunsOncePerList()
        {
            _lists = 0;
            (await Manager().ResourceHub!.RunListResources(new RequestListResources())).Status.ShouldBe(ResponseStatus.Success);
            _lists.ShouldBe(1);
        }
    }
}
