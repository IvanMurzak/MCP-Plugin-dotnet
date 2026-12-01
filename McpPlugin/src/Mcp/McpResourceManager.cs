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
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging;
using R3;

namespace com.IvanMurzak.McpPlugin
{
    public class McpResourceManager : IResourceManager
    {
        protected readonly ILogger _logger;
        protected readonly Reflector _reflector;
        protected readonly CompositeDisposable _disposables = new();
        readonly ResourceRunnerCollection _resources;
        readonly Subject<Unit> _onResourcesUpdated = new();

        public Reflector Reflector => _reflector;
        public Observable<Unit> OnResourcesUpdated => _onResourcesUpdated;

        public IEnumerable<IRunResource> GetAllResources() => _resources.Values.ToList();

        public McpResourceManager(ILogger<McpResourceManager> logger, Reflector reflector, ResourceRunnerCollection resources)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _logger.LogTrace("Ctor");
            _reflector = reflector ?? throw new ArgumentNullException(nameof(reflector));
            _resources = resources ?? throw new ArgumentNullException(nameof(resources));

            if (_logger.IsEnabled(LogLevel.Trace))
            {
                _logger.LogTrace("Registered resources [{0}]:", resources.Count);
                foreach (var kvp in resources)
                    _logger.LogTrace("Resource: {Name}. Route: {Route}", kvp.Key, kvp.Value.Route);
            }
        }

        #region Resources
        public int EnabledResourcesCount => _resources.Count(kvp => kvp.Value.Enabled);
        public int TotalResourcesCount => _resources.Count;
        public bool HasResource(string name) => _resources.ContainsKey(name);
        public bool AddResource(IRunResource resourceParams)
        {
            if (resourceParams == null)
                throw new ArgumentNullException(nameof(resourceParams));

            if (HasResource(resourceParams.Name))
            {
                _logger.LogWarning("Resource with Name '{0}' already exists. Skipping addition.", resourceParams.Name);
                return false;
            }
            _resources[resourceParams.Name] = resourceParams;
            _onResourcesUpdated.OnNext(Unit.Default);

            return true;
        }
        public bool RemoveResource(string name)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("Resource name is null or empty.", nameof(name));

            if (!HasResource(name))
            {
                _logger.LogWarning("Resource with Name '{0}' does not exist. Skipping removal.", name);
                return false;
            }

            _resources.Remove(name);
            _onResourcesUpdated.OnNext(Unit.Default);

            return true;
        }
        public bool IsResourceEnabled(string name)
        {
            if (!_resources.TryGetValue(name, out var runner))
            {
                _logger.LogWarning("Resource with Name '{0}' not found.", name);
                return false;
            }

            return runner.Enabled;
        }
        public bool SetResourceEnabled(string name, bool enabled)
        {
            if (!_resources.TryGetValue(name, out var runner))
            {
                _logger.LogWarning("Resource with Name '{0}' not found.", name);
                return false;
            }

            runner.Enabled = enabled;
            _onResourcesUpdated.OnNext(Unit.Default);
            return true;
        }
        public Task<ResponseData<ResponseResourceContent[]>> RunResourceContent(RequestResourceContent data) => RunResourceContent(data, default);
        public async Task<ResponseData<ResponseResourceContent[]>> RunResourceContent(RequestResourceContent data, CancellationToken cancellationToken = default)
        {
            if (data == null)
                throw new ArgumentException("Resource data is null.");

            if (data.Uri == null)
                throw new ArgumentException("Resource.Uri is null.");

            var runner = FindResourceContentRunner(data.Uri, _resources, out var uriTemplate)?.RunGetContent;
            if (runner == null || uriTemplate == null)
            {
                throw new ArgumentException($"No route matches the URI: {data.Uri}\nAvailable routes:\n{string.Join("\n", _resources.Values.Select(r => r.Route))}");
            }

            _logger.LogInformation("Executing resource '{0}'.", data.Uri);

            var parameters = ParseUriParameters(uriTemplate!, data.Uri);
            PrintParameters(parameters);

            // Execute the resource with the parameters from Uri
            // ConfigureAwait(true): keeps the previous behaviour for a host that calls this directly from its (engine) main thread,
            // where the result processing after host code may need that thread. Hub calls arrive without a context.
            var result = await WithToken(cancellationToken, () => runner.Run(parameters)).ConfigureAwait(true);
            return result.Pack(data.RequestID);
        }
        public Task<ResponseData<ResponseListResource[]>> RunListResources(RequestListResources data) => RunListResources(data, default);
        public async Task<ResponseData<ResponseListResource[]>> RunListResources(RequestListResources data, CancellationToken cancellationToken = default)
        {
            _logger.LogDebug("Listing resources. [{Count}]", _resources.Count);
            var tasks = _resources.Values
                .Where(resource => resource.Enabled)
                .Select(resource => WithToken(cancellationToken, () => resource.RunListContext.Run()));

            // ConfigureAwait(true): keeps the previous behaviour for a host that calls this directly from its (engine) main thread,
            // where the result processing after host code may need that thread. Hub calls arrive without a context.
            var results = await Task.WhenAll(tasks).ConfigureAwait(true); // enumerated once: each list method runs once

            return results
                .SelectMany(x => x)
                .ToArray()
                .Pack(data.RequestID);
        }
        public Task<ResponseData<ResponseResourceTemplate[]>> RunResourceTemplates(RequestListResourceTemplates data) => RunResourceTemplates(data, default);
        public Task<ResponseData<ResponseResourceTemplate[]>> RunResourceTemplates(RequestListResourceTemplates data, CancellationToken cancellationToken = default)
        {
            _logger.LogDebug("Listing resource templates. [{Count}]", _resources.Count);
            return _resources.Values
                .Select(resource => new ResponseResourceTemplate(
                    uri: resource.Route,
                    name: resource.Name,
                    enabled: resource.Enabled,
                    mimeType: resource.MimeType,
                    description: resource.Description))
                .ToArray()
                .Pack(data.RequestID)
                .TaskFromResult();
        }
        #endregion

        #region Utils
        // The token of a host that calls this directly; a request of the server already runs with its own.
        static T WithToken<T>(CancellationToken cancellationToken, Func<T> run)
            => cancellationToken.CanBeCanceled ? ToolCallCancellation.RunWith(cancellationToken, run) : run();

        internal IRunResource? FindResourceContentRunner(string uri, IDictionary<string, IRunResource> resources, out string? uriTemplate)
        {
            foreach (var route in resources)
            {
                if (IsMatch(route.Value.Route, uri))
                {
                    uriTemplate = route.Value.Route;
                    return route.Value;
                }
            }
            uriTemplate = null;
            return null;
        }
        internal bool IsMatch(string uriTemplate, string uri) => MatchUri(uriTemplate, uri, out _).Success;

        /// <summary>
        /// The URI against the template: a <c>{name}</c> is a parameter, the rest is literal, and more segments may follow. Every
        /// parameter needs a segment of its own (the look-ahead: what matches). Its value may take more of them: the first
        /// parameter takes as much as leaves something for the next ones, so a last one holds a whole path (<c>scene://{path}</c>).
        /// Values are groups 1.. in the order of <paramref name="names"/>.
        /// </summary>
        static Match MatchUri(string uriTemplate, string uri, out List<string> names)
        {
            names = new List<string>();
            string segments = "", values = "";
            var literal = 0;
            foreach (Match parameter in Regex.Matches(uriTemplate, @"\{(\w+)\}"))
            {
                var text = Regex.Escape(uriTemplate.Substring(literal, parameter.Index - literal));
                segments += text + "[^/]+";
                values += text + "(.+)";
                names.Add(parameter.Groups[1].Value);
                literal = parameter.Index + parameter.Length;
            }
            var end = Regex.Escape(uriTemplate.Substring(literal)) + @"(?:/.*)?\z";
            return Regex.Match(uri, $"^(?={segments}{end}){values}{end}", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        }

        /// <summary>
        /// False for a URI with what no encoded one has: a space, a control character, one of &lt; &gt; " ` { }, a '%' that does not
        /// start an escape. It was never encoded (an agent repeating a listed name as it is), so its values are used as they are.
        /// </summary>
        static bool IsEncoded(string uri)
        {
            for (var i = 0; i < uri.Length; i++)
            {
                if (char.IsWhiteSpace(uri[i]) || char.IsControl(uri[i]) || "<>\"`{}".IndexOf(uri[i]) >= 0)
                    return false;
                if (uri[i] == '%' && !Uri.IsHexEncoding(uri, i))
                    return false;
            }
            return true;
        }

        /// <summary>The values of the template's parameters, decoded (%20 is a space), and the URI as it came ("uri").</summary>
        internal IDictionary<string, object?> ParseUriParameters(string pattern, string uri)
        {
            var parameters = new Dictionary<string, object?>()
            {
                { "uri", uri }
            };

            var match = MatchUri(pattern, uri, out var names);
            if (match.Success)
            {
                var isEncoded = IsEncoded(uri);
                for (var i = 0; i < names.Count; i++)
                {
                    var value = match.Groups[i + 1].Value;
                    parameters[names[i]] = isEncoded ? Uri.UnescapeDataString(value) : value;
                }
            }

            return parameters;
        }

        void PrintParameters(IDictionary<string, object?> parameters)
        {
            if (!_logger.IsEnabled(LogLevel.Debug))
                return;

            var parameterLogs = string.Join(Environment.NewLine, parameters.Select(kvp => $"{kvp.Key} = {kvp.Value ?? "null"}"));
            _logger.LogDebug("Parsed Parameters [{0}]:\n{1}", parameters.Count, parameterLogs);
        }
        #endregion

        public void Dispose()
        {
            _disposables.Dispose();
            _resources.Clear();
        }
    }
}
