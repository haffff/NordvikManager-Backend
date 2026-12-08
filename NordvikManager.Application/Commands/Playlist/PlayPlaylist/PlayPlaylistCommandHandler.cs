using NordvikManager.Application.Mapping;
using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Guards;
using NordvikManager.Application.Services;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Playlist.PlayPlaylist
{
    internal class PlayPlaylistCommandHandler : HandlerBase<PlayPlaylistCommand, PlayPlaylistResult>
    {
        private readonly IPermissionService permissionService;

        public PlayPlaylistCommandHandler(IDbContext dbContext, IMapper mapper, IPermissionService permissionService)
            : base(dbContext, mapper)
        {
            this.permissionService = permissionService;
        }

        public override async Task<PlayPlaylistResult> Handle(PlayPlaylistCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            var playerId = request.Player?.Id ?? Guid.Empty;

            var game = await dbContext.Games
                .Include(g => g.Players)
                .FirstOrDefaultAsync(g => g.Id == request.GameId && g.Players.Any(p => p.Id == playerId), cancellationToken);

            Guard.NotFound(game, "Game", request.GameId);

            if (!permissionService.CheckIfHasPermissions(playerId, game, Permission.Edit))
                throw new PermissionException(Permission.Edit);

            // Only the settings and track ids: loading the tracks would read their file bytes.
            var playlist = await dbContext.Playlists
                .Where(p => p.Id == request.PlaylistId && p.GameId == request.GameId)
                .Select(p => new { p.Mode, p.Shuffle, p.Repeat, p.Volume, p.HideTrackNames, Tracks = p.Resources.Select(r => new { r.Id, r.Name }).ToList(), TrackVolumes = p.Resources.Where(r => r.Volume != null).Select(r => new { r.Id, r.Volume }).ToList() })
                .FirstOrDefaultAsync(cancellationToken);

            Guard.NotFound(playlist, "Playlist", request.PlaylistId);

            var order = playlist.Tracks.Select(t => t.Id).ToList();

            if (order.Count == 0)
                return new PlayPlaylistResult { Response = CommandResponse.NoResource };

            // Shuffle is meaningful only in Sequential mode — Concurrent always keeps DB list order.
            if (playlist.Mode == PlaybackMode.Sequential && playlist.Shuffle)
                order = PlaylistShuffleHelper.FisherYatesShuffle(order);

            return new PlayPlaylistResult
            {
                Response = CommandResponse.Ok,
                Mode = playlist.Mode,
                Shuffle = playlist.Shuffle,
                Repeat = playlist.Repeat,
                TrackOrder = order,
                Volume = playlist.Volume,
                TrackVolumes = playlist.TrackVolumes.ToDictionary(t => t.Id, t => t.Volume!.Value),
                HideTrackNames = playlist.HideTrackNames,
                TrackNames = playlist.Tracks.ToDictionary(t => t.Id, t => t.Name),
            };
        }
    }
}
