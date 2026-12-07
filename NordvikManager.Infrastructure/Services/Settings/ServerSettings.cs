using Microsoft.Extensions.Configuration;

namespace NordvikManager.Infrastructure.Services.Settings
{
    /// <summary>
    /// What the local admin changes from Application Settings, saved to server-settings.json.
    /// Deployment settings (ports, database, secrets, URLs, who is local admin) stay in
    /// appsettings; entries there can't be removed from here.
    /// </summary>
    public class ServerSettings
    {
        public SecuritySettings Security { get; set; } = new();

        public AddonSettings Addons { get; set; } = new();

        public UpdateSettings Updates { get; set; } = new();

        public UploadLimitSettings Uploads { get; set; } = new();

        public AssistantServerSettings Assistant { get; set; } = new();

        public McpServerSettings Mcp { get; set; } = new();
    }

    /// <summary>
    /// Users' own AI apps (Claude, Copilot, Cursor) connecting to games here over the MCP endpoint
    /// (/mcp, agent tokens): the server owner's say, above each game's AI switches.
    /// </summary>
    public class McpServerSettings
    {
        /// <summary>
        /// Off (the default: opt in, as every AI switch is): no AI app connects to any game here;
        /// tokens made before stop working, and work again once it's on.
        /// </summary>
        public bool Enabled { get; set; }

        /// <summary>Only those who run a game (owner, co-GMs) connect AI apps to it; other players' tokens stop working.</summary>
        public bool GmOnly { get; set; }
    }

    /// <summary>
    /// The AI provider the in-game assistant (/ai) uses: any OpenAI-compatible chat completions
    /// API (OpenAI, OpenRouter, Anthropic's and Gemini's compatible endpoints, Ollama, LM Studio).
    /// The key is the server owner's: never sent to a browser (the settings answer HasApiKey).
    /// </summary>
    public class AssistantServerSettings
    {
        /// <summary>The API's base address, e.g. https://api.openai.com/v1 (".../chat/completions" is added).</summary>
        public string? BaseUrl { get; set; }

        public string? Model { get; set; }

        /// <summary>Sent as "Authorization: Bearer"; none for a local server that needs none (Ollama).</summary>
        public string? ApiKey { get; set; }

        /// <summary>Tool calls one question may make, however the model groups them (the name predates that).</summary>
        public int MaxToolRounds { get; set; } = 10;

        /// <summary>How long one request to the provider may take.</summary>
        public int TimeoutSeconds { get; set; } = 60;

        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsConfigured => !string.IsNullOrWhiteSpace(BaseUrl) && !string.IsNullOrWhiteSpace(Model);
    }

    /// <summary>How much may be uploaded into one game, in MB; 0 = no limit (see UploadQuota).</summary>
    public class UploadLimitSettings
    {
        /// <summary>What the game's GMs (owner, co-GMs) uploaded, together.</summary>
        public long GmGameLimitMb { get; set; } = 0;

        /// <summary>What each other player uploaded.</summary>
        public long PlayerLimitMb { get; set; } = 200;
    }

    /// <summary>Server updates from Application Settings → Server (see Hosting/Updates in the web project).</summary>
    public class UpdateSettings
    {
        /// <summary>"stable", or "dev" to be offered dev builds too.</summary>
        public string Channel { get; set; } = "stable";

        /// <summary>No "update available" notices in the lobby and console; the Server tab still offers updates.</summary>
        public bool NoticesOff { get; set; }
    }

    public class SecuritySettings
    {
        /// <summary>Added to Security:ProxyAllowedPrivateHosts from appsettings (see ProxyOptions).</summary>
        public List<string> ProxyAllowedPrivateHosts { get; set; } = new();

        /// <summary>Added to Security:SandboxAllowedOrigins (or its defaults) from appsettings (see SandboxOrigins).</summary>
        public List<string> SandboxAllowedOrigins { get; set; } = new();
    }

    /// <summary>Replace AddonsConfiguration from appsettings when set; null means "use appsettings" (see AddonRegistryOptions).</summary>
    public class AddonSettings
    {
        public string? MainRepository { get; set; }

        public List<string>? FeaturedAddons { get; set; }
    }

    public class ServerSettingsOptions
    {
        public string FilePath { get; set; } = "";

        /// <summary>Security:AllowRuntimeSettings; false makes the file read-only from the UI (e.g. a hosted install).</summary>
        public bool AllowRuntimeChanges { get; set; } = true;

        public static ServerSettingsOptions FromConfiguration(IConfiguration configuration) => new()
        {
            FilePath = Path.GetFullPath(configuration["ServerSettings:FilePath"] ?? "./data/server-settings.json"),
            AllowRuntimeChanges = configuration.GetValue("Security:AllowRuntimeSettings", true),
        };
    }

    public class ServerSettingsException : Exception
    {
        public ServerSettingsException(string message) : base(message) { }
    }

    public class ServerSettingsLockedException : ServerSettingsException
    {
        public ServerSettingsLockedException()
            : base("The server's owner turned off changing these settings here (Security:AllowRuntimeSettings).") { }
    }
}
