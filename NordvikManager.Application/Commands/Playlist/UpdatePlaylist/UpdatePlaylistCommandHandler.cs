using NordvikManager.Application.Mapping;
using NordvikManager.Application.Commands.Folder.AddFolder;
using NordvikManager.Application.Commands.TreeEntry.RemoveTreeEntry;
using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Guards;
using NordvikManager.Application.Services;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Playlist.UpdatePlaylist
{
    internal class UpdatePlaylistCommandHandler : HandlerBase<UpdatePlaylistCommand, CommandResponse>
    {
        private readonly IPermissionService permissionService;
        private readonly IMediator mediator;

        public UpdatePlaylistCommandHandler(IDbContext dbContext, IMapper mapper, IPermissionService permissionService, IMediator mediator)
            : base(dbContext, mapper)
        {
            this.permissionService = permissionService;
            this.mediator = mediator;
        }

        public override async Task<CommandResponse> Handle(UpdatePlaylistCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            var playerId = request.Player?.Id ?? Guid.Empty;

            var game = await dbContext.Games
                .Include(g => g.Players)
                .FirstOrDefaultAsync(g => g.Id == request.GameId && g.Players.Any(p => p.Id == playerId), cancellationToken);

            Guard.NotFound(game, "Game", request.GameId);

            if (!permissionService.CheckIfHasPermissions(playerId, game, Permission.Edit))
                throw new PermissionException(Permission.Edit);

            var playlist = await dbContext.Playlists
                .Include(p => p.Resources)
                .FirstOrDefaultAsync(p => p.Id == request.PlaylistId && p.GameId == request.GameId, cancellationToken);

            Guard.NotFound(playlist, "Playlist", request.PlaylistId);

            var resources = await dbContext.Resources
                .Where(r => request.ResourceIds.Contains(r.Id) && r.GameId == request.GameId)
                .ToListAsync(cancellationToken);

            playlist.Name = request.Name;
            playlist.Description = request.Description;
            playlist.Mode = request.Mode;
            playlist.Shuffle = request.Shuffle;
            playlist.Repeat = request.Repeat;
            var kindChanged = playlist.Kind != request.Kind;
            playlist.Kind = request.Kind;
            playlist.Resources = resources;
            if (request.Volume.HasValue)
                playlist.Volume = VolumeRules.Clamp(request.Volume.Value);
            playlist.HideTrackNames = request.HideTrackNames ?? playlist.HideTrackNames;
            // Only its own sounds loop; one taken off the board stops looping with it.
            var looped = request.LoopedResourceIds ?? playlist.LoopedResourceIds;
            playlist.LoopedResourceIds = looped.Where(id => resources.Any(r => r.Id == id)).Distinct().ToList();

            var result = dbContext.SaveChanges() > 0 ? CommandResponse.Ok : CommandResponse.NoChange;

            // A playlist that became a soundboard (or back) moves to the other panel, so its
            // tree entry moves to that panel's tree (it starts at the top level there).
            if (kindChanged)
            {
                await mediator.Send(new RemoveTreeEntryCommand
                {
                    TargetId = playlist.Id,
                    GameId = request.GameId,
                    PlayerId = playerId,
                }, cancellationToken);

                await mediator.Send(new AddTreeEntryCommand
                {
                    TreeEntryDto = new TreeEntryDto
                    {
                        Name = playlist.Name,
                        EntryType = TreeEntryTypes.ForPlaylist(playlist.Kind),
                        IsFolder = false,
                        TargetId = playlist.Id,
                    },
                    GameId = request.GameId,
                    Player = request.Player,
                }, cancellationToken);
            }

            return result;
        }
    }
}
