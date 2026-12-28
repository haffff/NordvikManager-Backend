using NordvikManager.Application.Commands.Addons;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;
using NordvikManager.Infrastructure.Services.Proxy;

namespace NordvikManager.Application.Commands.Properties.Proxy
{
    /// <summary>What SendRequest (ProxyCommand) and DownloadResource share: the URL check and protected values.</summary>
    internal static class ProxySupport
    {
        private static readonly HashSet<string> AllowedSchemes =
            new(StringComparer.OrdinalIgnoreCase) { "http", "https" };

        /// <summary>
        /// Whether the action's addon lets it reach this address: an addon declaring its network
        /// (info.json "network") is held to it, and so is an action made from one of its
        /// templates; an action the GM made, or an addon that doesn't say, isn't.
        /// </summary>
        public static async Task<bool> IsAllowedByAddonAsync(IDbContext dbContext, Guid? actionId, IReadOnlyList<Guid>? callerActionIds,
            string? targetUrl, CancellationToken cancellationToken)
        {
            var callers = (callerActionIds ?? Array.Empty<Guid>()).ToList();
            var ids = callers.ToList();
            if (actionId is Guid id)
                ids.Add(id);
            if (ids.Count == 0)
                return true;
            var addons = await dbContext.Addons!
                .Where(a => a.Actions!.Any(x => ids.Contains(x.Id)))
                .Select(a => new { a.Network, ActionIds = a.Actions!.Where(x => ids.Contains(x.Id)).Select(x => x.Id).ToList() })
                .ToListAsync(cancellationToken);
            var fromTemplates = await dbContext.Actions
                .Where(a => ids.Contains(a.Id) && a.SourceNetwork != null)
                .Select(a => new { a.Id, a.SourceNetwork })
                .ToListAsync(cancellationToken);
            Domain.Entities.AddonNetwork? NetworkOf(Guid action) =>
                addons.FirstOrDefault(a => a.ActionIds.Contains(action))?.Network
                ?? fromTemplates.FirstOrDefault(a => a.Id == action)?.SourceNetwork;

            // An action whose addon says where it connects keeps to that, whoever runs it.
            if (actionId is Guid own && NetworkOf(own) is { } declared)
                return AddonNetworkRules.Allows(declared, targetUrl);
            // One that doesn't (GM-made, or an addon without "network") may be carrying a
            // caller's request (Execute Action passes its variables): each caller's network holds.
            return callers.All(caller => AddonNetworkRules.Allows(NetworkOf(caller), targetUrl));
        }

        /// <summary>
        /// False for an invalid URL, a scheme other than http(s), or a host whose addresses
        /// ProxyAddressRules refuses. An early answer; the proxy client checks again on connect.
        /// </summary>
        public static async Task<bool> IsUrlAllowedAsync(string? targetUrl, ProxyOptions options)
        {
            // From a browser nothing can be resolved first: the address is judged as written.
            if (options.Mode == ProxyMode.Browser)
                return ProxyAddressRules.IsAllowedWithoutDns(targetUrl);

            if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var uri))
                return false;

            if (!AllowedSchemes.Contains(uri.Scheme))
                return false;

            var addresses = await ProxyAddressRules.ResolveAsync(uri.DnsSafeHost);
            return ProxyAddressRules.IsAllowed(uri.DnsSafeHost, uri.Port, addresses, options);
        }

        /// <summary>The protected properties with these names on the parent, in one query.</summary>
        public static Dictionary<string, string?> ResolveProtected(IDbContext dbContext, Guid parentId, IEnumerable<string?> names)
        {
            var wanted = names.Where(n => !string.IsNullOrEmpty(n)).Distinct().ToArray();
            if (wanted.Length == 0)
                return new Dictionary<string, string?>();

            return dbContext.Properties
                .Where(p => p.IsProtected && p.ParentID == parentId && wanted.Contains(p.Name))
                .ToDictionary(p => p.Name!, p => p.Value);
        }

        /// <summary>
        /// Replaces every occurrence of each resolved protected value in the response with
        /// "[REDACTED]". Value-based redaction works across nested objects, arrays, plain-text
        /// bodies, and any key name the external service may use. Empty or null values are
        /// skipped to avoid corrupting the response.
        /// </summary>
        public static string? Redact(string? responseBody, Dictionary<string, string?> resolvedProtected)
        {
            if (string.IsNullOrWhiteSpace(responseBody) || resolvedProtected.Count == 0)
                return responseBody;

            foreach (var secret in resolvedProtected.Values)
            {
                if (!string.IsNullOrEmpty(secret))
                    responseBody = responseBody.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
            }

            return responseBody;
        }
    }
}
