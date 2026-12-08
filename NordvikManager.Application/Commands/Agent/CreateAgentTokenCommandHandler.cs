using NordvikManager.Application.DataTransferObjects.Agent;
using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Mapping;
using NordvikManager.Domain.Entities;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Agent
{
    internal class CreateAgentTokenCommandHandler : HandlerBase<CreateAgentTokenCommand, CreatedAgentTokenDTO>
    {
        private readonly IServerSettingsStore settings;

        public CreateAgentTokenCommandHandler(IDbContext dbContext, IMapper mapper, IServerSettingsStore settings) : base(dbContext, mapper)
        {
            this.settings = settings;
        }

        public override async Task<CreatedAgentTokenDTO> Handle(CreateAgentTokenCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            var game = await dbContext.Games.Include(g => g.Players)
                .FirstOrDefaultAsync(g => g.Id == request.GameId, cancellationToken)
                ?? throw new ResourceNotFoundException("Game not found.");
            var me = game.PlayerOfUser(request.User?.Id)
                ?? throw new PermissionException(Permission.Read);
            if (McpAccess.RefusalFor(settings.Load().Mcp, game, me) is { } refused)
                throw WrongArgumentsException.Because(refused);

            var actAs = game.DrivableBy(me).FirstOrDefault(p => p.Id == (request.ActAsPlayerId ?? me.Id))
                ?? throw WrongArgumentsException.Because("You can't connect an AI as that player.");
            var switches = await AiSwitches.ReadAsync(dbContext, game.Id, cancellationToken);
            if (switches.RefusalFor(actAs.IsAgent) is { } off)
                throw WrongArgumentsException.Because(off);

            var name = (request.Name ?? string.Empty).Trim();
            if (name.Length == 0)
                name = $"AI as {actAs.Name}";
            if (name.Length > 100)
                throw WrongArgumentsException.Because("The name can be at most 100 characters.");
            if (request.ExpiresInDays is < 1 or > AgentTokens.MaxLifetimeDays)
                throw WrongArgumentsException.Because($"A token lasts 1 to {AgentTokens.MaxLifetimeDays} days, or until revoked.");

            var now = DateTime.UtcNow;
            var mine = await dbContext.AgentTokens
                .Where(t => t.CentralUserId == me.CentralServerUserId && t.GameId == game.Id && !t.Revoked)
                .ToListAsync(cancellationToken);
            if (mine.Count(t => t.IsLive(now)) >= AgentTokens.MaxPerUserAndGame)
                throw WrongArgumentsException.Because($"You already have {AgentTokens.MaxPerUserAndGame} AI connections in this game; revoke one first.");

            var token = AgentTokens.NewToken();
            var model = new AgentTokenModel
            {
                TokenHash = AgentTokens.Hash(token),
                Name = name,
                CentralUserId = me.CentralServerUserId!,
                GameId = game.Id,
                ActAsPlayerId = actAs.Id,
                CreatedAt = now,
                ExpiresAt = request.ExpiresInDays is int days ? now.AddDays(days) : null,
            };
            dbContext.AgentTokens.Add(model);
            await dbContext.SaveChangesAsync(cancellationToken);

            return new CreatedAgentTokenDTO { Token = token, Info = GetAgentTokensCommandHandler.ToDto(model, actAs.Name) };
        }
    }
}
