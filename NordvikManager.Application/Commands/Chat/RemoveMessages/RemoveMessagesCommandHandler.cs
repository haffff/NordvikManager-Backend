using NordvikManager.Application.Mapping;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Guards;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Chat.RemoveMessages
{
    // Only who can edit the game (the GM, co-GMs) cleans up the chat. The messages go with their
    // permission rows; NoChange when there was nothing to delete.
    internal class RemoveMessagesCommandHandler : HandlerBase<RemoveMessagesCommand, CommandResponse>
    {
        public RemoveMessagesCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<CommandResponse> Handle(RemoveMessagesCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            var game = await dbContext.Games.FirstOrDefaultAsync(x => x.Id == request.GameID, cancellationToken);
            Guard.NotFound(game, "Game", request.GameID);
            game.ThrowIfNoPermission(request.Player?.Id ?? Guid.Empty, Permission.Edit);

            var query = dbContext.Messages.Where(x => x.GameId == request.GameID);
            if (request.MessageId != null)
                query = query.Where(x => x.Id == request.MessageId);

            var ids = await query.Select(x => x.Id).ToListAsync(cancellationToken);
            if (ids.Count == 0)
                return CommandResponse.NoChange;

            dbContext.Permissions.RemoveRange(dbContext.Permissions.Where(x => ids.Contains(x.ModelID)));
            dbContext.Messages.RemoveRange(dbContext.Messages.Where(x => ids.Contains(x.Id)));
            await dbContext.SaveChangesAsync(cancellationToken);
            return CommandResponse.Ok;
        }
    }
}
