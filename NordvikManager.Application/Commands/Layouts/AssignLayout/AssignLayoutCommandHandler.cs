using NordvikManager.Application.Mapping;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Guards;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;
using System;

namespace NordvikManager.Application.Commands.Layouts.AssignLayout
{
    // Who gets which layout is the GM's call (Edit on the game), as the game's default is. The layout
    // needn't be shared with the player: the default isn't either, GetGame hands it over all the same.
    public class AssignLayoutCommandHandler : HandlerBase<AssignLayoutCommand, CommandResponse>
    {
        public AssignLayoutCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<CommandResponse> Handle(AssignLayoutCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            var game = await dbContext.Games
                .Include(x => x.Layouts)
                .Include(x => x.Players)
                .FirstOrDefaultAsync(x => x.Id == request.GameID, cancellationToken);
            Guard.NotFound(game, "Game", request.GameID);

            game.ThrowIfNoPermission(request.Player?.Id ?? Guid.Empty, Permission.Edit);

            var player = game.Players.FirstOrDefault(x => x.Id == request.PlayerId);
            Guard.NotFound(player, "Player", request.PlayerId);
            if (request.LayoutId != null)
                Guard.NotFound(game.Layouts.FirstOrDefault(x => x.Id == request.LayoutId), "Layout", request.LayoutId.Value);

            if (player.LayoutId == request.LayoutId)
                return CommandResponse.NoChange;
            player.LayoutId = request.LayoutId;
            return await dbContext.SaveChangesAsync(cancellationToken) > 0 ? CommandResponse.Ok : CommandResponse.NoChange;
        }
    }
}
