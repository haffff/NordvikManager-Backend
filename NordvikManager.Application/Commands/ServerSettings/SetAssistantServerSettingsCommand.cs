using NordvikManager.Application.DataTransferObjects.ServerSettings;

namespace NordvikManager.Application.Commands.ServerSettings
{
    /// <summary>
    /// The in-game assistant's AI provider. <see cref="ApiKey"/> null keeps the saved key;
    /// <see cref="ClearApiKey"/> removes it. A new address without a new key drops the old
    /// key: it's never sent to a server it wasn't entered for.
    /// </summary>
    public class SetAssistantServerSettingsCommand : CommandBase<ServerSettingsDTO>
    {
        public string? BaseUrl { get; set; }
        public string? Model { get; set; }
        public string? ApiKey { get; set; }
        public bool ClearApiKey { get; set; }
        public int MaxToolRounds { get; set; } = 10;
        public int TimeoutSeconds { get; set; } = 60;
    }
}
