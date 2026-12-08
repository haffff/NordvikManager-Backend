using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using NordvikManager.Api;
using NordvikManager.Hosting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace NordvikManager.Agents
{
    /// <summary>
    /// The MCP endpoint's address for the Connect an AI dialog: Mcp:PublicUrl when the GM set the
    /// address others reach this server at, otherwise the addresses it listens on (localhost for
    /// all-interfaces bindings: right on the GM's own computer).
    /// </summary>
    public sealed class McpConnection : IMcpConnection
    {
        private readonly IServer server;
        private readonly IConfiguration configuration;

        public McpConnection(IServer server, IConfiguration configuration)
        {
            this.server = server;
            this.configuration = configuration;
        }

        public McpConnectionInfo Describe()
        {
            var configured = configuration["Mcp:PublicUrl"];
            if (!string.IsNullOrWhiteSpace(configured))
                return new McpConnectionInfo(new[] { WithPath(configured) }, true);

            var bound = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? (ICollection<string>)Array.Empty<string>();
            var urls = ServerAddresses.ForBrowser(bound)
                .OrderBy(u => u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .Select(WithPath)
                .ToList();
            return new McpConnectionInfo(urls, false);
        }

        private static string WithPath(string baseUrl)
        {
            var trimmed = baseUrl.Trim().TrimEnd('/');
            return trimmed.EndsWith(McpSetup.Path, StringComparison.OrdinalIgnoreCase) ? trimmed : trimmed + McpSetup.Path;
        }
    }
}
