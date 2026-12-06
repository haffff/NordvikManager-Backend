using NordvikManager.Application.DataTransferObjects.ServerSettings;

namespace NordvikManager.Application.Commands.ServerSettings
{
    /// <summary>Who may connect their own AI app to games here over MCP (see McpServerSettings).</summary>
    public class SetMcpServerSettingsCommand : CommandBase<ServerSettingsDTO>
    {
        public bool Enabled { get; set; } = true;
        public bool GmOnly { get; set; }
    }
}
