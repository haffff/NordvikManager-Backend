using NordvikManager.Application.Mapping;
using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Guards;
using NordvikManager.Application.Services;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Playlist.AdvancePlaylistTrack
{
    internal class AdvancePlaylistTrackCommandHandler : HandlerBase<AdvancePlaylistTrackCommand, AdvancePlaylistTrackResult>
    {
        private readonly IPermissionService permissionService;

        public AdvancePlaylistTrackCommandHandler(IDbContext dbContext, IMapper mapper, IPermissionService permissionService)
            : base(dbContext, mapper)
        {
            this.permissionService = permissionService;
        }

        public override async Task<AdvancePlaylistTrackResult> Handle(AdvancePlaylistTrackCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            var playerId = request.Player?.Id ?? Guid.Empty;

            var game = await dbContext.Games
                .Include(g => g.Players)
                .FirstOrDefaultAsync(g => g.Id == request.GameId && g.Players.Any(p => p.Id == playerId), cancellationToken);

            Guard.NotFound(game, "Game", request.GameId);

            if (!permissionService.CheckIfHasPermissions(playerId, game, Permission.Edit))
                throw new PermissionException(Permission.Edit);

            // Re-read the canonical resource-id list from the DB (not the possibly-stale
            // client-supplied order) — so a playlist edited mid-play picks up track
            // additions/removals on its next lap wrap, for free.
            // Track ids only: loading the tracks would read their file bytes.
            var playlist = await dbContext.Playlists
                .Where(p => p.Id == request.PlaylistId && p.GameId == request.GameId)
                .Select(p => new { Tracks = p.Resources.Select(r => new { r.Id, r.Name }).ToList() })
                .FirstOrDefaultAsync(cancellationToken);

            Guard.NotFound(playlist, "Playlist", request.PlaylistId);

            string? NameOf(Guid trackId) => playlist.Tracks.FirstOrDefault(t => t.Id == trackId)?.Name;

            // Going back never ends the playlist: with no order to go back in (it emptied while
            // playing), nothing changes.
            if (request.Back && request.CurrentTrackOrder.Count == 0)
                return new AdvancePlaylistTrackResult { Response = CommandResponse.Ok, Ended = false, Unchanged = true };

            if (request.Back)
            {
                // Before the first track: the last one of this lap when the playlist repeats,
                // else the first again. Going back never ends the playlist.
                var previousIndex = request.CurrentTrackIndex > 0
                    ? Math.Min(request.CurrentTrackIndex, request.CurrentTrackOrder.Count) - 1
                    : request.Repeat ? request.CurrentTrackOrder.Count - 1 : 0;

                return new AdvancePlaylistTrackResult
                {
                    Response = CommandResponse.Ok,
                    Ended = false,
                    NextTrackOrder = request.CurrentTrackOrder,
                    NextTrackIndex = previousIndex,
                    NextTrackId = request.CurrentTrackOrder[previousIndex],
                    NextTrackName = NameOf(request.CurrentTrackOrder[previousIndex]),
                };
            }

            var nextIndex = request.CurrentTrackIndex + 1;

            if (nextIndex < request.CurrentTrackOrder.Count)
            {
                return new AdvancePlaylistTrackResult
                {
                    Response = CommandResponse.Ok,
                    Ended = false,
                    NextTrackOrder = request.CurrentTrackOrder,
                    NextTrackIndex = nextIndex,
                    NextTrackId = request.CurrentTrackOrder[nextIndex],
                    NextTrackName = NameOf(request.CurrentTrackOrder[nextIndex]),
                };
            }

            var canonicalIds = playlist.Tracks.Select(t => t.Id).ToList();

            if (!request.Repeat || canonicalIds.Count == 0)
            {
                return new AdvancePlaylistTrackResult { Response = CommandResponse.Ok, Ended = true };
            }

            // Repeat == true: start a new lap. Shuffle-per-lap — a fresh shuffle every wrap,
            // not one fixed shuffle reused forever.
            var newOrder = request.Shuffle
                ? PlaylistShuffleHelper.FisherYatesShuffle(canonicalIds)
                : canonicalIds;

            return new AdvancePlaylistTrackResult
            {
                Response = CommandResponse.Ok,
                Ended = false,
                NextTrackOrder = newOrder,
                NextTrackIndex = 0,
                NextTrackId = newOrder[0],
                NextTrackName = NameOf(newOrder[0]),
            };
        }
    }
}
