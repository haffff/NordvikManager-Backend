using NordvikManager.Application.ActionTemplates;
using NordvikManager.Application.Exceptions;
using NordvikManager.Enums;
using NordvikManager.Application.Mapping;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Guards;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Actions
{
    public class AddActionCommandHandler : HandlerBase<AddActionCommand, (CommandResponse, Guid)>
    {
        public AddActionCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public async override Task<(CommandResponse, Guid)> Handle(AddActionCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            var game = await dbContext.Games.FirstOrDefaultAsync(g => g.Id == request.GameId, cancellationToken);

            Guard.NotFound(game, "Game", request.GameId);
            Guard.Argument(request.GameId != Guid.Empty && request.Action != null, nameof(request.GameId), nameof(request.Action));

            game.ThrowIfNoPermission(request.Player.Id ?? default, Permission.Edit);

            var (hookFilter, filterError) = HookFilters.Normalize(request.Action!.Hook, request.Action.HookFilter);
            if (filterError != null)
                throw WrongArgumentsException.Because(filterError);

            var action = mapper.Map<ActionModel>(request.Action);
            action.Id = default;
            action.HookFilter = hookFilter;
            action.Settings = ActionSettings.Normalize(request.Action.Settings);
            action.Source = string.IsNullOrWhiteSpace(request.Action.Source) ? null : request.Action.Source;
            if (ActionSource.OfAddon(action.Source) is { } from)
            {
                // What the addon declared about its network goes with its template's steps.
                var addon = await dbContext.Games.Where(g => g.Id == request.GameId).SelectMany(g => g.Addons)
                    .Where(a => a.Key == from.AddonKey && a.ActionTemplates!.Any(t => t.Key == from.TemplateKey))
                    .AsNoTracking()
                    .FirstOrDefaultAsync(cancellationToken);
                if (addon == null)
                    throw WrongArgumentsException.Because($"The addon '{from.AddonKey}' or its template '{from.TemplateKey}' isn't in this game any more.");
                action.SourceNetwork = addon.Network;
            }

            action.Game = game;
            dbContext.Actions.Add(action);

            await dbContext.SaveChangesAsync(cancellationToken);

            action.SetPermissions(request.Player.Id ?? default, Permission.All);
            action.SetPermissions(game.SystemPlayerId, Permission.All);
            // The owner (and through their row, every co-GM) keeps full rights on it.
            if (game.MasterId != Guid.Empty && game.MasterId != request.Player.Id)
                action.SetPermissions(game.MasterId, Permission.All);
            if (request.Action.GenericPermission.HasValue)
            {
                action.ClearPermissions(Guid.Empty);
                action.SetGlobalPermission(request.Action.GenericPermission.Value);
            }

            return (CommandResponse.Ok, action.Id);
        }
    }
}
