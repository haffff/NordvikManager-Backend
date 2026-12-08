namespace NordvikManager.Application.DataTransferObjects.ServerSettings
{
    /// <summary>Application Settings for the local admin (see ServerSettingsView).</summary>
    public class ServerSettingsDTO
    {
        // False when appsettings sets Security:AllowRuntimeSettings to false.
        public bool CanEdit { get; set; }

        // server-settings.json exists but can't be read; saving is refused until it's fixed.
        public string? Error { get; set; }

        public SettingListDTO ProxyAllowedPrivateHosts { get; set; } = new();

        public SettingListDTO SandboxAllowedOrigins { get; set; } = new();

        public AddonRegistryDTO AddonRegistry { get; set; } = new();

        public UploadLimitsDTO UploadLimits { get; set; } = new();

        public AssistantServerSettingsDTO Assistant { get; set; } = new();

        public McpServerSettingsDTO Mcp { get; set; } = new();
    }

    /// <summary>Who may connect their own AI app to games here (see McpServerSettings).</summary>
    public class McpServerSettingsDTO
    {
        public bool Enabled { get; set; }

        public bool GmOnly { get; set; }
    }

    /// <summary>The in-game assistant's AI provider; the key itself is never sent back.</summary>
    public class AssistantServerSettingsDTO
    {
        public string? BaseUrl { get; set; }

        public string? Model { get; set; }

        public bool HasApiKey { get; set; }

        public int MaxToolRounds { get; set; }

        public int TimeoutSeconds { get; set; }
    }

    /// <summary>MB per game; 0 = no limit.</summary>
    public class UploadLimitsDTO
    {
        public long GmGameLimitMb { get; set; }

        public long PlayerLimitMb { get; set; }
    }

    public class AddonRegistryDTO
    {
        public SettingValueDTO<string> MainRepository { get; set; } = new();

        public SettingValueDTO<IReadOnlyList<string>> FeaturedAddons { get; set; } = new();
    }

    /// <summary>A setting a saved value replaces: in effect is Saved when set, otherwise FromConfig.</summary>
    public class SettingValueDTO<T> where T : class
    {
        public T? FromConfig { get; set; }

        public T? Saved { get; set; }
    }

    public class SettingListDTO
    {
        /// <summary>From appsettings: shown, not removable here.</summary>
        public IReadOnlyList<string> Locked { get; set; } = Array.Empty<string>();

        /// <summary>Saved from Application Settings.</summary>
        public IReadOnlyList<string> Entries { get; set; } = Array.Empty<string>();
    }
}
