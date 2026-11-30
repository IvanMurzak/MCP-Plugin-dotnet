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
using System.Text.RegularExpressions;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Tests.Mcp.Resource
{
    /// <summary>A URI template: what is no parameter is literal, and a URI that matches gives every parameter its value.</summary>
    [Collection("McpPlugin")]
    public class UriTemplateTests
    {
        static readonly McpResourceManager Manager = new McpResourceManager(NullLogger<McpResourceManager>.Instance, new Reflector(), new ResourceRunnerCollection(new Reflector(), null));

        // "name=value;…" or null when the URI does not match
        static string? Match(string template, string uri)
        {
            var values = Manager.ParseUriParameters(template, uri).Where(p => p.Key != "uri").ToList();
            if (!Manager.IsMatch(template, uri))
            {
                values.ShouldBeEmpty("a URI that does not match gives no values");
                return null;
            }
            values.Count.ShouldBe(Regex.Matches(template, @"\{(\w+)\}").Select(m => m.Value).Distinct().Count());
            return string.Join(";", values.Select(p => p.Key + "=" + p.Value));
        }

        [Theory]
        // literal: what a regex would read as something else
        [InlineData("file://config.json", "file://config.json", "")]
        [InlineData("file://config.json", "file://configXjson", null)]
        [InlineData("x://list?id={id}", "x://list?id=5", "id=5")]
        [InlineData("x://list?id={id}", "x://lisid=5", null)]
        [InlineData("x://c++/{f}", "x://c++/main", "f=main")]
        [InlineData("x://a(b)[c]/{f}", "x://a(b)[c]/1", "f=1")]
        [InlineData("x://a*b/{f}", "x://a*b/1", "f=1")]
        [InlineData("x://a*b/{f}", "x://aaab/1", null)]
        [InlineData("x://$a^b|c\\d/{f}", "x://$a^b|c\\d/1", "f=1")]
        [InlineData("x://(/{f}", "x://(/1", "f=1")] // no valid regex: it broke the search for every resource
        [InlineData("x://a b#c/{f}", "x://a b#c/1", "f=1")]
        // names that are no regex group names
        [InlineData("x://{0}", "x://a", "0=a")]
        [InlineData("x://{1a}/{2}", "x://a/b", "1a=a;2=b")]
        [InlineData("x://{имя}", "x://a", "имя=a")]
        [InlineData("x://{a}/{a}", "x://1/2", "a=2")]
        [InlineData("x://{a}", "X://1", null)]
        // braces that are no parameter are literal
        [InlineData("x://{a-b}/{c}", "x://{a-b}/1", "c=1")]
        [InlineData("x://{}", "x://{}", "")]
        // the whole URI: a line feed ends nothing
        [InlineData("x://{a}", "x://1\n2", "a=1\n2")]
        [InlineData("x://a", "x://a\n", null)]
        public void ATemplate(string template, string uri, string? expected) => Match(template, uri).ShouldBe(expected);

        // Templates and URIs as before: whatever matched then matches now, with the same values.
        static readonly string[] Templates =
        {
            "x://{a}", "x://{a}/{b}", "x://{a}/{b}/{c}", "x://s/{a}", "x://{a}/edit", "x://{a}/edit/{b}", "x://s/{a}/edit", "x://{a}-{b}", "x://{a}{b}", "x://{a}:{b}/{c}", "x://s", "x://", "/{a}/{b}", "gameObject://currentScene/{path}", "x://{a}/", "x://{uri}",
        };

        static readonly string[] Parts = { "", "a", "s", "edit", "b-c", "a:b", "e-d-f", "%2F", "My Name", "currentScene", "a/b", "edit/edit", "s/edit", "я", "{a}", "a%20b" };

        [Fact]
        public void WhatMatchedBefore_MatchesNow_WithTheSameValues()
        {
            var checkedValues = 0;
            foreach (var template in Templates)
                foreach (var prefix in new[] { "x://", "/", "gameObject://currentScene/", "y://" })
                    foreach (var first in Parts)
                        foreach (var second in Parts)
                            foreach (var uri in new[] { prefix + first, prefix + first + "/" + second, prefix + first + "/" + second + "/a", prefix + first + "/" + second + "/", prefix + first + "/edit/" + second })
                            {
                                var matched = Regex.IsMatch(uri, "^" + Regex.Replace(template, @"\{(\w+)\}", "(?<$1>[^/]+)") + "(?:/.*)?$");
                                Manager.IsMatch(template, uri).ShouldBe(matched, $"{template} {uri}");
                                if (!matched) continue;
                                var old = Regex.Match(uri, "^" + Regex.Replace(template, @"\{(\w+)\}", "(?<$1>.+)") + "(?:/.*)?$");
                                old.Success.ShouldBeTrue();
                                var now = Manager.ParseUriParameters(template, uri);
                                foreach (Group group in old.Groups)
                                    if (group.Name != "0")
                                    {
                                        new[] { group.Value, Uri.UnescapeDataString(group.Value) }.ShouldContain((string)now[group.Name]!, $"{template} {uri}");
                                        checkedValues++;
                                    }
                            }
            checkedValues.ShouldBeGreaterThan(5000);
        }
    }
}
