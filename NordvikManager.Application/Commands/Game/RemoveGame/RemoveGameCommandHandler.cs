using NordvikManager.Application.Mapping;
using NordvikManager.Application.Commands.Game.DeleteGame;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Guards;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NordvikManager.Application.Commands.Game.RemoveGame
{
    internal class RemoveGameCommandHandler : HandlerBase<RemoveGameCommand, CommandResponse>
    {
        public RemoveGameCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public async override Task<CommandResponse> Handle(RemoveGameCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            var game = dbContext.Games
                .Include(x => x.Players)
                .Include(x => x.Addons).ThenInclude(a => a.Views)
                .Include(x => x.Addons).ThenInclude(a => a.Templates)
                .Include(x => x.Addons).ThenInclude(a => a.Actions)
                .Include(x => x.Addons).ThenInclude(a => a.Resources)
                .FirstOrDefault(x => x.Id == request.GameID);

            Guard.NotFound(game, "Game", request.GameID);

            if (!request.AsLocalAdmin)
                game.ThrowIfNoPermission(request.Player?.Id ?? Guid.Empty, Domain.Enums.Permission.Remove);

            // The game's players' rows, and every row on the game itself ("everyone" included).
            var players = game.Players.Select(x => x.Id).ToList();

            var allPermissions = dbContext.Permissions.Where(x => players.Contains(x.PlayerID) || x.ModelID == game.Id);
            dbContext.Permissions.RemoveRange(allPermissions);

            // Its AI connections (no foreign key: a token only names its game).
            dbContext.AgentTokens.RemoveRange(dbContext.AgentTokens.Where(t => t.GameId == game.Id));
            dbContext.AssistantSettings.RemoveRange(dbContext.AssistantSettings.Where(s => s.GameId == game.Id));
            dbContext.Games.Remove(game);

            dbContext.SaveChanges();
            return CommandResponse.Ok;
        }
    }
}
