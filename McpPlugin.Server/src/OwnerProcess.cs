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
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace com.IvanMurzak.McpPlugin.Server
{
    /// <summary>
    /// Tells whether the process with a given id has ended. Any doubt (no permission, an unexpected failure)
    /// counts as "still running": the only wrong answer it may give is a late one.
    /// </summary>
    internal sealed class OwnerProcess : IDisposable
    {
        internal delegate bool StatReader(string pid, out LinuxProcessStat stat);

        readonly int _pid;
        readonly StatReader _readStat;
        /// <summary>Linux: start time in clock ticks since boot. Exact and unaffected by clock changes, so it identifies the process.</summary>
        ulong? _startTicks;
        /// <summary>Elsewhere: kept between checks. On Windows it holds a handle, so that the id is not reused meanwhile.</summary>
        Process? _process;

        /// <param name="pid">The process to look at.</param>
        /// <param name="readStat">Linux: reads the stat of a process id or of "self"; tests replace it.</param>
        public OwnerProcess(int pid, StatReader? readStat = null)
        {
            _pid = pid;
            _readStat = readStat ?? LinuxProcessStat.TryRead;
        }

        public bool IsGone()
        {
            try
            {
                return OperatingSystem.IsLinux() ? IsGoneOnLinux() : HasExited();
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal bool IsGoneOnLinux()
        {
            // No stat is no proof: /proc may hide the processes of other users.
            if (!_readStat(_pid.ToString(CultureInfo.InvariantCulture), out var stat))
                return !Exists();
            if (stat.HasEnded)
                return true;

            // First look: a process that started after this server took over the id of an owner that is gone.
            if (_startTicks == null && _readStat("self", out var self) && stat.StartTicks > self.StartTicks)
                return true;
            _startTicks ??= stat.StartTicks;
            return stat.StartTicks != _startTicks;
        }

        // Two cases are not recognised here; both only keep the server longer. An id reused before the first look
        // (start times follow the wall clock, which may have been set back), or on macOS between two looks: the
        // server stops when the process that took over the id ends. And on macOS an ended process whose parent has
        // not collected it: the server stops once it is collected.
        bool HasExited()
        {
            try
            {
                if (_process == null)
                {
                    _process = Process.GetProcessById(_pid);
                    if (OperatingSystem.IsWindows())
                        HoldHandle(_process);
                }
                return _process.HasExited;
            }
            catch (ArgumentException)
            {
                return true; // no such process
            }
            catch (Win32Exception)
            {
                return !Exists(); // no permission to open it
            }
        }

        /// <summary>Without it <see cref="Process.HasExited"/> opens whatever process has the id at each check.</summary>
        static void HoldHandle(Process process)
        {
            try
            {
                _ = process.SafeHandle;
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                // No permission, or it has just ended: HasExited tells.
            }
        }

        bool Exists()
        {
            try
            {
                using var process = Process.GetProcessById(_pid);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        public void Dispose() => _process?.Dispose();
    }

    /// <summary>The fields of <c>/proc/&lt;pid&gt;/stat</c> that tell whether a process still runs and which one it is.</summary>
    internal readonly struct LinuxProcessStat
    {
        /// <summary>Ended, though its parent may not have collected it yet (a zombie still has its id).</summary>
        public bool HasEnded { get; }
        public ulong StartTicks { get; }

        LinuxProcessStat(bool hasEnded, ulong startTicks)
        {
            HasEnded = hasEnded;
            StartTicks = startTicks;
        }

        public static bool TryRead(string pid, out LinuxProcessStat stat)
        {
            stat = default;
            try
            {
                return TryParse(File.ReadAllText($"/proc/{pid}/stat"), out stat);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }

        public static bool TryParse(string text, out LinuxProcessStat stat)
        {
            stat = default;
            // "pid (name) state ppid ...": the name may hold spaces and parentheses.
            var nameEnd = text.LastIndexOf(')');
            if (nameEnd < 0)
                return false;
            var fields = text.Substring(nameEnd + 1).Split(' ', 21, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 20
                || !int.TryParse(fields[17], NumberStyles.Integer, CultureInfo.InvariantCulture, out var threads)
                || !ulong.TryParse(fields[19], NumberStyles.Integer, CultureInfo.InvariantCulture, out var startTicks))
                return false;
            // A process whose main thread alone has ended is shown as a zombie too, with its other threads counted.
            var ended = fields[0] == "X" || fields[0] == "x" || (fields[0] == "Z" && threads <= 1);
            stat = new LinuxProcessStat(ended, startTicks);
            return true;
        }
    }
}
