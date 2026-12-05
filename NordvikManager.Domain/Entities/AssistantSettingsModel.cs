using System.ComponentModel.DataAnnotations;

namespace NordvikManager.Domain.Entities
{
    /// <summary>Who may ask a game's in-game assistant (/ai).</summary>
    public enum AssistantAccess
    {
        /// <summary>The GM and co-GMs.</summary>
        Gms = 0,
        /// <summary>Every player.</summary>
        Everyone = 1,
    }

    /// <summary>
    /// A game's in-game assistant (/ai in chat), set by its GMs. The AI provider (address,
    /// model, key) is the server's (Application Settings); a game only switches it on and
    /// decides who may ask. Kept out of the game's own row, so exports don't carry it.
    /// </summary>
    public class AssistantSettingsModel
    {
        [Key]
        public Guid GameId { get; set; }

        public bool Enabled { get; set; }

        public AssistantAccess Access { get; set; } = AssistantAccess.Gms;

        /// <summary>Questions each player (not GMs) may ask a day; 0: no limit.</summary>
        public int DailyLimitPerPlayer { get; set; } = 20;

        /// <summary>
        /// The AI player the assistant acts as for everyone (a "Narrator"); null: as whoever asks.
        /// </summary>
        public Guid? ActAsPlayerId { get; set; }
    }
}
