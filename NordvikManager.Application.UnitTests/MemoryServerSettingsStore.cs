using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Infrastructure.Services.Settings;

namespace NordvikManager.Application.UnitTests
{
    /// <summary>Server settings kept in memory, for handlers that read them (HandlerTestBase.ServerSettings).</summary>
    public sealed class MemoryServerSettingsStore : IServerSettingsStore
    {
        private ServerSettings settings = new();

        public ServerSettings Load() => System.Text.Json.JsonSerializer.Deserialize<ServerSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;

        public string? LoadError => null;

        public ServerSettings Update(Action<ServerSettings> change)
        {
            var next = Load();
            change(next);
            settings = next;
            Changed?.Invoke(Load());
            return Load();
        }

        public event Action<ServerSettings>? Changed;
    }
}
