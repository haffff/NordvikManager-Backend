using NordvikManager.Application.DataTransferObjects.Assistant;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Entities;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace NordvikManager.Application.Commands.Assistant
{
    /// <summary>The game's assistant settings, for any of its players.</summary>
    public class GetGameAssistantSettingsCommand : CommandBase<GameAssistantSettingsDTO>
    {
        public Guid GameId { get; set; }
        [JsonIgnore] public PlayerDTO? Player { get; set; }
    }

    /// <summary>Changes the game's assistant settings: GMs and co-GMs only.</summary>
    public class SetGameAssistantSettingsCommand : CommandBase<GameAssistantSettingsDTO>
    {
        [Required] public Guid GameId { get; set; }
        [JsonIgnore] public PlayerDTO? Player { get; set; }
        public bool Enabled { get; set; }
        public AssistantAccess Access { get; set; }
        public int DailyLimitPerPlayer { get; set; }
        public Guid? ActAsPlayerId { get; set; }
    }

    /// <summary>
    /// What one /ai question runs with: the server's provider (with its key: server code only,
    /// never sent anywhere but the provider) and the game's settings. Null when the server has
    /// no provider set.
    /// </summary>
    public class GetAssistantRunConfigCommand : CommandBase<AssistantRunConfig?>
    {
        public Guid GameId { get; set; }
    }

    public sealed class AssistantRunConfig
    {
        public NordvikManager.Infrastructure.Services.Assistant.ChatModelEndpoint Endpoint { get; init; } = null!;
        public int MaxToolRounds { get; init; }
        public string GameName { get; init; } = string.Empty;
        public bool Enabled { get; init; }
        public AssistantAccess Access { get; init; }
        public int DailyLimitPerPlayer { get; init; }
        public Guid? ActAsPlayerId { get; init; }
    }
}
