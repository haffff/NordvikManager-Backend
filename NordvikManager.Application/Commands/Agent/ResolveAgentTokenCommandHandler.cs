using NordvikManager.Application.DataTransferObjects.Agent;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Mapping;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Agent
{
    internal class ResolveAgentTokenCommandHandler : HandlerBase<ResolveAgentTokenCommand, AgentTokenIdentity?>
    {
        /// <summary>LastUsedAt is only rewritten this long after the last time, not on every request.</summary>
        private static readonly TimeSpan LastUsedPrecision = TimeSpan.FromMinutes(1);

        private readonly IServerSettingsStore settings;

        public ResolveAgentTokenCommandHandler(IDbContext dbContext, IMapper mapper, IServerSettingsStore settings) : base(dbContext, mapper)
        {
            this.settings = settings;
        }

        public override async Task<AgentTokenIdentity?> Handle(ResolveAgentTokenCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            if (!AgentTokens.LooksLikeToken(request.Token))
                return null;

            var hash = AgentTokens.Hash(request.Token);
            var token = await dbContext.AgentTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
            var now = DateTime.UtcNow;
            if (token == null || !token.IsLive(now))
                return null;

            if (await dbContext.BannedUsers.AnyAsync(b => b.CentralServerUserId == token.CentralUserId, cancellationToken))
                return null;

            var game = await dbContext.Games.Include(g => g.Players)
                .FirstOrDefaultAsync(g => g.Id == token.GameId, cancellationToken);
            if (game == null)
                return null;
            var me = game.PlayerOfUser(token.CentralUserId);
            // The server owner's MCP settings: off (or GM-only, for a player), its tokens stop working.
            if (McpAccess.RefusalFor(settings.Load().Mcp, game, me) != null)
                return null;
            var actAs = game.DrivableBy(me).FirstOrDefault(p => p.Id == token.ActAsPlayerId);
            if (actAs == null)
                return null;
            // The game's AI switches: off, its tokens stop working (and work again once it's on).
            if ((await AiSwitches.ReadAsync(dbContext, game.Id, cancellationToken)).RefusalFor(actAs.IsAgent) != null)
                return null;

            if (token.LastUsedAt == null || now - token.LastUsedAt > LastUsedPrecision)
            {
                token.LastUsedAt = now;
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            var player = mapper.Map<PlayerDTO>(actAs);
            player.IsOwner = actAs.Id == game.MasterId;
            return new AgentTokenIdentity
            {
                TokenId = token.Id,
                TokenName = token.Name,
                GameId = game.Id,
                CentralUserId = token.CentralUserId,
                Player = player,
                OwnerName = me!.Name,
            };
        }
    }
}
