using NordvikManager.Application.Commands.Agent;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Mapping;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Player.AddAgentPlayer
{
    internal class AddAgentPlayerCommandHandler : HandlerBase<AddAgentPlayerCommand, PlayerDTO>
    {
        public const int MaxNameLength = 50;

        public AddAgentPlayerCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<PlayerDTO> Handle(AddAgentPlayerCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            var game = await dbContext.Games.Include(g => g.Players)
                .FirstOrDefaultAsync(g => g.Id == request.GameId, cancellationToken);
            if (game == null)
                throw new ResourceNotFoundException("Game", request.GameId);

            var callerId = request.Player?.Id ?? Guid.Empty;
            if (!game.IsRunBy(callerId))
                throw new PermissionException(Permission.Edit);
            if (!(await AiSwitches.ReadAsync(dbContext, game.Id, cancellationToken)).AiPlayers)
                throw WrongArgumentsException.Because(AiSwitches.AiPlayersOff);

            var name = request.Name?.Trim() ?? string.Empty;
            if (name.Length == 0)
                throw WrongArgumentsException.Because("Give the AI player a name");
            if (name.Length > MaxNameLength)
                throw WrongArgumentsException.Because($"The name can be at most {MaxNameLength} characters");
            if (game.Players.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw WrongArgumentsException.Because($"There is already a player named \"{name}\"");

            if (request.OwnerPlayerId is Guid ownerId)
            {
                var owner = game.Players.FirstOrDefault(p => p.Id == ownerId);
                if (owner == null || owner.System || owner.IsAgent)
                    throw WrongArgumentsException.Because("The player who may drive it must be a player of this game");
            }

            var agent = new PlayerModel
            {
                Name = name,
                Color = string.IsNullOrWhiteSpace(request.Color) ? "rgba(120,160,255,1)" : request.Color.Trim(),
                Image = string.Empty,
                IsAgent = true,
                AgentOwnerPlayerId = request.OwnerPlayerId,
            };
            dbContext.Players.Add(agent);
            game.Players.Add(agent);
            await dbContext.SaveChangesAsync(cancellationToken);

            // Like a joining player: it sees what's shared, nothing more until the GM says so.
            game.SetPermissions(agent.Id, Permission.Read);

            var dto = mapper.Map<PlayerDTO>(agent);
            dto.IsOwner = false;
            dto.Permission = Permission.Read;
            return dto;
        }
    }
}
