using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NordvikManager.Agents
{
    /// <summary>
    /// /mcp refuses requests a web page made, unless the page is one of this server's own clients
    /// (FrontUrls:Client) or on its own host reached by address (localhost, an IP): MCP's guard against
    /// DNS rebinding. A rebinding page sends its own name as both Origin and Host, so a matching host
    /// name proves nothing; an address or localhost can't be rebound. AI clients (Claude, VS Code,
    /// Cursor) send no Origin at all.
    /// </summary>
    public sealed class McpOriginGuardMiddleWare : IMiddleware
    {
        private readonly HashSet<string> _allowedOrigins;

        public McpOriginGuardMiddleWare(IEnumerable<string> allowedOrigins)
        {
            _allowedOrigins = new HashSet<string>(allowedOrigins, StringComparer.OrdinalIgnoreCase);
        }

        public async Task InvokeAsync(HttpContext context, RequestDelegate next)
        {
            string? origin = context.Request.Headers.Origin;
            if (string.IsNullOrEmpty(origin) || _allowedOrigins.Contains(origin) || IsSameHost(origin, context.Request.Host))
            {
                await next(context);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { error = "Requests from other web pages aren't allowed here." });
        }

        private static bool IsSameHost(string origin, HostString host) =>
            IsAddress(host.Host)
            && Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            && string.Equals(uri.Host, host.Host, StringComparison.OrdinalIgnoreCase)
            && (host.Port ?? (uri.Scheme == "https" ? 443 : 80)) == uri.Port;

        private static bool IsAddress(string host) =>
            string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _);
    }
}
