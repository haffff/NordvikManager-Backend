
using NordvikManager.Application.Mapping;
using NordvikManager.Application.Commands.BattleMap.GetGame;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Extension;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Domain.Entities.BattleMap;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.BattleMap
{
    internal class GetGameCommandHandler : HandlerBase<GetGameCommand, GetGameCommandResponse>
    {
        public GetGameCommandHandler(IDbContext battleMapContext, IMapper mapper) : base(battleMapContext, mapper)
        {
        }

        public async override Task<GetGameCommandResponse> Handle(GetGameCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            GameModel game = await dbContext.Games
                .Include(players => players.Players)
                .FirstOrDefaultAsync(x => x.Id == request.GameID);

            var player = game.Players.FirstOrDefault(x => x.Id == request.PlayerID);

            if (game != null && player != null)
            {
                var fullGame = await dbContext.Games
                 .Include(players => players.Players)
                 .Include(maps => maps.Maps) // only id/name/path are returned; elements load with the map
                 .Include(maps => maps.Layouts)
                 .Include(bms => bms.BattleMaps)
                 .Include(g => g.Properties)
                 .FirstOrDefaultAsync(x => x.Id == request.GameID);
                return GetGameMap(fullGame, player);
            }
            return null;
        }

        private static bool PropIsTrue(GameModel game, string name) =>
            string.Equals(game.Properties?.FirstOrDefault(p => p.Name == name)?.Value, "true", StringComparison.OrdinalIgnoreCase);

        private GetGameCommandResponse GetGameMap(GameModel fullGame, PlayerModel player)
        {
            var response = new GetGameCommandResponse()
            {
                Id = fullGame.Id,
                Name = fullGame.Name,
                RequirePassword = !String.IsNullOrEmpty(fullGame.Password),
                CentralSessionId = fullGame.CentralSessionId,
                DisallowPlayerLayouts = PropIsTrue(fullGame, "disallowPlayerLayouts"),
                SaveLayoutOnExit = PropIsTrue(fullGame, "saveLayoutOnExit"),
                EnableLlms = PropIsTrue(fullGame, NordvikManager.Application.Commands.Agent.AiSwitches.LlmsProperty),
                EnableAiPlayers = PropIsTrue(fullGame, NordvikManager.Application.Commands.Agent.AiSwitches.AiPlayersProperty),
                AllowAiGameChanges = PropIsTrue(fullGame, NordvikManager.Application.Commands.Agent.AiSwitches.GameChangesProperty),
                Master = mapper.Map<PlayerDTO>(fullGame.Players.First(x => x.Id == fullGame.MasterId)),
                Players = fullGame.Players.Select(x => mapper.Map<PlayerDTO>(x)).ToList(),
                // The player's own layout, if the GM gave them one, else the game's default.
                DefaultLayout = mapper.Map<LayoutDTO>(
                    fullGame.Layouts.FirstOrDefault(x => player.LayoutId != null && x.Id == player.LayoutId)
                    ?? fullGame.Layouts.FirstOrDefault(x => x.Default)),
                Layouts = fullGame.Layouts.WithPermission(player.Id).Select(x => mapper.Map<LayoutDTO>(x)).ToList(),
                Permission = fullGame.GetPermission(player.Id),
                BattleMaps = fullGame.BattleMaps.WithPermission(player.Id, Permission.Read).Select(x => new BattleMapDto() { Id = x.Id, Name = x.Name }).ToList(),
                Maps = fullGame.Maps.WithPermission(player.Id).Select(map => new MapDTO()
                {
                    Id = map.Id,
                    Name = map.Name,
                    Path = map.Path,
                }).ToList(),
            };

            return response;
        }
    }
}

