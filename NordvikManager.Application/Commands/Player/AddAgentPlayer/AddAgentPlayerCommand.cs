using NordvikManager.Application.DataTransferObjects.Game;

namespace NordvikManager.Application.Commands.Player.AddAgentPlayer
{
    /// <summary>
    /// A GM (owner or co-GM) adds an AI-driven player to the game: it has no Central account,
    /// starts with Read on the game like a joining player, and the GM gives it more through
    /// the permission UI. GMs may drive it; so may <see cref="OwnerPlayerId"/> if given.
    /// </summary>
    public class AddAgentPlayerCommand : CommandBase<PlayerDTO>
    {
        public Guid GameId { get; set; }
        /// <summary>Who asks; must run the game.</summary>
        public PlayerDTO Player { get; set; } = null!;
        public string Name { get; set; } = string.Empty;
        public string? Color { get; set; }
        /// <summary>A (human) player of the game who may drive it too; null = GMs only.</summary>
        public Guid? OwnerPlayerId { get; set; }
    }
}
