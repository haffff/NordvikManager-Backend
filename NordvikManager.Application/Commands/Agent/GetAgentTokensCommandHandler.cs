using NordvikManager.Application.DataTransferObjects.Agent;
using NordvikManager.Application.Mapping;
using NordvikManager.Domain.Entities;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Agent
{
    internal class GetAgentTokensCommandHandler : HandlerBase<GetAgentTokensCommand, List<AgentTokenDTO>>
    {
        public GetAgentTokensCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<List<AgentTokenDTO>> Handle(GetAgentTokensCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            if (string.IsNullOrEmpty(request.User?.Id))
                return new List<AgentTokenDTO>();

            var now = DateTime.UtcNow;
            var tokens = (await dbContext.AgentTokens
                    .Where(t => t.CentralUserId == request.User.Id && t.GameId == request.GameId && !t.Revoked)
                    .ToListAsync(cancellationToken))
                .Where(t => t.IsLive(now))
                .OrderByDescending(t => t.CreatedAt)
                .ToList();

            var playerIds = tokens.Select(t => t.ActAsPlayerId).Distinct().ToList();
            var names = await dbContext.Players
                .Where(p => playerIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

            return tokens.Select(t => ToDto(t, names.GetValueOrDefault(t.ActAsPlayerId))).ToList();
        }

        internal static AgentTokenDTO ToDto(AgentTokenModel token, string? playerName) => new()
        {
            Id = token.Id,
            Name = token.Name,
            GameId = token.GameId,
            ActAsPlayerId = token.ActAsPlayerId,
            ActAsPlayerName = playerName,
            CreatedAt = token.CreatedAt,
            LastUsedAt = token.LastUsedAt,
            ExpiresAt = token.ExpiresAt,
        };
    }
}
