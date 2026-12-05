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
            var ids = playerIds.ToHashSet();
            if (ids.Count == 0)
                return;
            foreach (var agent in dbContext.Players.Where(p => p.IsAgent && p.AgentOwnerPlayerId != null).ToList())
                if (ids.Contains(agent.AgentOwnerPlayerId!.Value))
                    agent.AgentOwnerPlayerId = null;
        }
    }
}
