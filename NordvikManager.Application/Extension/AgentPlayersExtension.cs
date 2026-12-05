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
        }
    }
}
