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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Tests.Golden
{
    /// <summary>
    /// Text goldens under <c>Golden/files</c>: <c>name.txt</c>, and <c>name.net9.0.patch</c> where that runtime's text differs from
    /// net8.0's. <c>UPDATE_GOLDEN=1 dotnet test …</c> (every target framework), then <c>python unify.py files</c>, rewrites them;
    /// the change is then reviewed as a diff.
    /// </summary>
    public sealed class GoldenFile
    {
#if NET10_0_OR_GREATER
        const string Tfm = "net10.0";
#elif NET9_0_OR_GREATER
        const string Tfm = "net9.0";
#else
        const string Tfm = "net8.0";
#endif
        readonly StringBuilder _text = new StringBuilder();

        // The machine's culture is in some messages.
        public GoldenFile() => CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

        public void Line(string line) => _text.Append(Normalize(line)).Append('\n');
        public void Section(string title) => _text.Append("\n## ").Append(title).Append('\n');

        /// <summary>One line per answer with the inputs that gave it, so that a long table stays readable (and small).</summary>
        public void Grouped<T>(IEnumerable<T> inputs, Func<T, string> answer, Func<T, string>? text = null)
        {
            foreach (var group in inputs.Select(i => (input: text == null ? i!.ToString()! : text(i), answer: answer(i))).GroupBy(x => SameForEveryValue(x.answer)))
                Line($"{group.Key}  <=  {string.Join("  ", group.Select(x => x.input))}");
        }

        // The value an error repeats and where in it the parser stopped.
        static string SameForEveryValue(string answer) => Regex.Replace(Regex.Replace(answer, @"BytePositionInLine: \d+", "BytePositionInLine: …"), @"\nInput value: .*\n", "\nInput value: …\n");

        // One line per entry; no build paths, framework versions or request ids.
        static string Normalize(string text)
        {
            text = text.Replace("\r\n", "\n").Replace("\\r\\n", "\\n");
            text = Regex.Replace(text, @"(\n|\\n)   at [^\n]*?(?=\n|\\n|""|$)", "");
            text = Regex.Replace(text, @"Version=\d+\.0\.0\.0, Culture=neutral, PublicKeyToken=[0-9a-f]+", "…");
            text = Regex.Replace(text, @"(""RequestID"": "")[0-9a-f]{8}-[0-9a-f-]{27}", "$1<new>");
            // What the operating system decides, as on Linux: SafeWaitHandle.OwnsHandle is there on Windows only, and an error's text is the system's.
            text = text.Replace(WaitHandle + OwnsHandle, WaitHandle).Replace(NotSupported, "Operation not supported");
            return text.Replace("\n", "⏎");
        }

        const string WaitHandle = @"""Microsoft.Win32.SafeHandles.SafeWaitHandle"":{""type"":""object"",""properties"":{""IsInvalid"":{""type"":""boolean""},";
        const string OwnsHandle = @"""OwnsHandle"":{""type"":""boolean""},";
        static readonly string NotSupported = new SocketException((int)SocketError.OperationNotSupported).Message;

        static string Read(string path) => File.ReadAllText(path).Replace("\r\n", "\n");

        // "@first,removed" replaces that many lines (0-based) with the "+" lines after it.
        static string Apply(string text, string patch)
        {
            var lines = text.Split('\n').ToList();
            var shift = 0;
            var at = 0;
            foreach (var line in patch.Split('\n').Where(l => l.Length > 0))
            {
                if (line[0] == '@')
                {
                    var hunk = line.Substring(1).Split(',').Select(int.Parse).ToArray();
                    at = hunk[0] + shift;
                    lines.RemoveRange(at, hunk[1]);
                    shift -= hunk[1];
                }
                else
                {
                    lines.Insert(at++, line.Substring(1));
                    shift++;
                }
            }
            return string.Join("\n", lines);
        }

        public void Check(string name, [System.Runtime.CompilerServices.CallerFilePath] string source = "")
        {
            var directory = Path.Combine(Path.GetDirectoryName(source)!, "files");
            var actual = _text.ToString();

            if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
            {
                File.WriteAllText(Path.Combine(directory, $"{name}.{Tfm}.new"), actual); // Golden/unify.py makes name.txt and the patches of them
                return;
            }

            var expected = Read(Path.Combine(directory, name + ".txt"));
            var patch = Path.Combine(directory, $"{name}.{Tfm}.patch");
            if (File.Exists(patch))
                expected = Apply(expected, Read(patch));
            if (expected == actual)
                return;

            var expectedLines = expected.Split('\n');
            var actualLines = actual.Split('\n');
            var differences = Enumerable.Range(0, Math.Max(expectedLines.Length, actualLines.Length))
                .Select(i => (expected: i < expectedLines.Length ? expectedLines[i] : "<end>", actual: i < actualLines.Length ? actualLines[i] : "<end>", i))
                .Where(x => x.expected != x.actual)
                .ToList();
            Assert.Fail($"{name} ({Tfm}): {differences.Count} lines differ.\n" + string.Join("\n", differences.Take(20)
                .Select(x => $"line {x.i + 1}\n  expected {x.expected}\n  actual   {x.actual}")));
        }
    }
}
