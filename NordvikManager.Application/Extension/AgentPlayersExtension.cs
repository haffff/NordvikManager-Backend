using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Infrastructure.Interfaces;

namespace NordvikManager.Application.Extension
{
    public static class AgentPlayersExtension
    {
        /// <summary>
        /// Players are being deleted (kick, remove, ban): agent players they drove are left to
        /// the GMs instead of pointing at a player that's gone. Call before SaveChanges.
        /// </summary>
        public static void ReleaseAgentsOf(this IDbContext dbContext, IEnumerable<Guid> playerIds)
        {
            var ids = playerIds.Distinct().Cast<Guid?>().ToList();
            if (ids.Count == 0)
                return;
            foreach (var agent in dbContext.Players.Where(p => p.IsAgent && ids.Contains(p.AgentOwnerPlayerId)).ToList())
                agent.AgentOwnerPlayerId = null;
            // A removed AI player the in-game assistant spoke as: it speaks as whoever asks again.
            foreach (var settings in dbContext.AssistantSettings.Where(s => ids.Contains(s.ActAsPlayerId)).ToList())
                settings.ActAsPlayerId = null;
        }

        /// <summary>
        /// The players an AI may act as for <paramref name="me"/> (the game's Players loaded):
        /// themself, plus the agent players they drive, all of them when they run the game.
        /// The system player and agent players drive nobody.
        /// </summary>
        public static IEnumerable<PlayerModel> DrivableBy(this GameModel game, PlayerModel? me)
        {
            if (me == null || me.System || me.IsAgent || !game.Players.Any(p => p.Id == me.Id))
                return Enumerable.Empty<PlayerModel>();

            var runsGame = game.IsRunBy(me.Id);
            return game.Players.Where(p => p.Id == me.Id || (p.IsAgent && (runsGame || p.AgentOwnerPlayerId == me.Id)));
        }

        /// <summary>The user's own (human) player in the game, Players loaded; null if they have none.</summary>
        public static PlayerModel? PlayerOfUser(this GameModel game, string? centralUserId) =>
            string.IsNullOrEmpty(centralUserId)
                ? null
                : game.Players.FirstOrDefault(p => !p.IsAgent && !p.System && p.CentralServerUserId == centralUserId);
    }
}
