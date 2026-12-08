using NordvikManager.Application.DataTransferObjects.ServerSettings;

namespace NordvikManager.Application.Commands.ServerSettings
{
    /// <summary>Who may connect their own AI app to games here over MCP (see McpServerSettings).</summary>
    public class SetMcpServerSettingsCommand : CommandBase<ServerSettingsDTO>
    {
        // Left out: kept as saved (a PUT that only restricts must not switch MCP on).
        public bool? Enabled { get; set; }
        public bool? GmOnly { get; set; }
    }
}
