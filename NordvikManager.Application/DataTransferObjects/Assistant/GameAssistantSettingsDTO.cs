using NordvikManager.Domain.Entities;

namespace NordvikManager.Application.DataTransferObjects.Assistant
{
    /// <summary>A game's in-game assistant (/ai), as its players see it.</summary>
    public class GameAssistantSettingsDTO
    {
        public bool Enabled { get; set; }
        public AssistantAccess Access { get; set; }
        /// <summary>Questions each player (not GMs) may ask a day; 0: no limit.</summary>
        public int DailyLimitPerPlayer { get; set; }
        /// <summary>The AI player it acts as for everyone; null: as whoever asks.</summary>
        public Guid? ActAsPlayerId { get; set; }

        /// <summary>The server has an AI provider set (Application Settings); without one, /ai can't work.</summary>
        public bool ServerConfigured { get; set; }
        /// <summary>The server's model, for the GM to see what answers.</summary>
        public string? Model { get; set; }
        /// <summary>The caller may change these (a GM).</summary>
        public bool CanEdit { get; set; }
    }
}
