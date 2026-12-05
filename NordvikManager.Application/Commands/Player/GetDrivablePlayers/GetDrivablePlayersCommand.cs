using NordvikManager.Application.DataTransferObjects.Game;

namespace NordvikManager.Application.Commands.Player.GetDrivablePlayers
{
    /// <summary>
    /// The players an AI may act as for this player: the player themself, plus the agent
    /// players they drive (all of them for a GM, those assigned to them otherwise).
    /// </summary>
    public class GetDrivablePlayersCommand : CommandBase<List<PlayerDTO>>
    {
        public Guid GameId { get; set; }
        public Guid PlayerId { get; set; }
    }
}
