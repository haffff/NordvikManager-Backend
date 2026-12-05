namespace NordvikManager.Api
{
    /// <summary>Where users' AI clients reach this server's MCP endpoint (native server only).</summary>
    public interface IMcpConnection
    {
        McpConnectionInfo Describe();
    }

    /// <param name="Urls">The MCP endpoint's addresses, best first.</param>
    /// <param name="Public">
    /// True when the GM set the address others reach the server at (Mcp:PublicUrl); false when
    /// these are only the addresses the server listens on, which may work on the GM's own computer only.
    /// </param>
    public sealed record McpConnectionInfo(IReadOnlyList<string> Urls, bool Public);
}
