using NordvikManager.Domain.Enums;

namespace NordvikManager.Application.Commands.Player.DeleteConfirm
{
    /// <summary>
    /// The action prefixes (an addon's; "" for the game's own actions) whose deletes this player
    /// doesn't confirm any more (PlayerModel.SkipDeleteConfirmFor). Empty for a player not in the game.
    /// </summary>
    public class GetSkippedDeleteConfirmsCommand : CommandBase<List<string>>
    {
        public Guid GameId { get; set; }
        public Guid PlayerId { get; set; }
    }

    /// <summary>
    /// Stops (Skip) or starts again asking this player to confirm the deletes of one prefix's
    /// actions. Only the player themselves: their answer to the question, or their own settings.
    /// </summary>
    public class SetSkipDeleteConfirmCommand : CommandBase<CommandResponse>
    {
        public Guid GameId { get; set; }
        public Guid PlayerId { get; set; }
        public string Prefix { get; set; } = string.Empty;
        public bool Skip { get; set; }
    }
}
