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
using com.IvanMurzak.McpPlugin.Common.Model;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.McpPlugin
{
    internal sealed class ToolFailureLog
    {
        private readonly object _mutex = new object();
        private readonly Func<DateTime> _now;
        private string? _key;
        private string? _name;
        private int _count;
        private DateTime _since;
        internal ToolFailureLog(Func<DateTime>? now = null) => _now = now ?? (() => DateTime.UtcNow);

        internal void Write(ILogger logger, string name, ResponseCallTool response, Exception? exception)
        {
            lock (_mutex)
            {
                var message = response.GetMessage();
                var reload = (name == "csharp-exec" || name == "script-execute")
                    && response.Status == ResponseStatus.Error
                    && response.ErrorKind == ResponseErrorKind.Unavailable
                    && response.HttpStatusCode == ResponseCallTool.NotExecutedStatusCode
                    && message?.Contains("Scripts are compiling and reload next", StringComparison.Ordinal) == true;
                var key = reload ? name + "\n" + message : null;
                var now = _now();
                if (_key != null && (_key != key || now - _since >= TimeSpan.FromSeconds(5)))
                    FlushCore(logger);
                if (key != null)
                {
                    if (_key == key)
                    {
                        _count++;
                        return;
                    }
                    _key = key;
                    _name = name;
                    _since = now;
                    _count = 1;
                }
                response.Log(logger, exception);
            }
        }

        internal void Flush(ILogger logger)
        {
            lock (_mutex) FlushCore(logger);
        }

        private void FlushCore(ILogger logger)
        {
            if (_count > 1)
                logger.LogWarning("{Tool} reload refusals: {Count} total ({Repeated} repeated warnings suppressed).", _name, _count, _count - 1);
            _key = null;
            _name = null;
            _count = 0;
        }
    }
}
