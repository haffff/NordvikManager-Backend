using NordvikManager.Application.Commands.Agent;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Mapping;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Player.GetDrivablePlayers
{
    internal class GetDrivablePlayersCommandHandler : HandlerBase<GetDrivablePlayersCommand, List<PlayerDTO>>
    {
        public GetDrivablePlayersCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<List<PlayerDTO>> Handle(GetDrivablePlayersCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            var game = await dbContext.Games.Include(g => g.Players)
                .FirstOrDefaultAsync(g => g.Id == request.GameId, cancellationToken);
            if (game == null)
                return new List<PlayerDTO>();

            // AI players switched off: none to connect an AI as.
            var aiPlayers = (await AiSwitches.ReadAsync(dbContext, game.Id, cancellationToken)).AiPlayers;
            return game.DrivableBy(game.Players.FirstOrDefault(p => p.Id == request.PlayerId))
                .Where(p => aiPlayers || !p.IsAgent)
                .Select(p =>
                {
                    var dto = mapper.Map<PlayerDTO>(p);
                    dto.IsOwner = p.Id == game.MasterId;
                    return dto;
                })
                .ToList();
        }
    }
}
