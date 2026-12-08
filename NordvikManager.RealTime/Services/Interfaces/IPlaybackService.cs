using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Implementations;
using MediatR;
using System;
using System.Threading.Tasks;

namespace NordvikManager.Services.Interfaces
{
    /// <summary>
    /// Music-playlist playback orchestration shared by <c>PlaylistController</c> (HTTP) and
    /// the Play/Pause/Stop Playlist action steps, so the in-memory playback state
    /// (<see cref="GameLobby.ActivePlaylistPlaybacks"/>), resume-in-place behaviour and the
    /// <c>playlist_*</c> broadcasts stay identical on both paths.
    ///
    /// Stateless — the caller supplies the resolved <see cref="GameLobby"/> and a scoped
    /// <see cref="IMediator"/>.
    /// </summary>
    public interface IPlaybackService
    {
        Task<CommandResponse> PlayPlaylistAsync(IMediator mediator, GameLobby lobby, PlayerDTO player, Guid playlistId);
        Task<CommandResponse> PausePlaylistAsync(IMediator mediator, GameLobby lobby, PlayerDTO player, Guid playlistId);
        Task<CommandResponse> StopPlaylistAsync(IMediator mediator, GameLobby lobby, PlayerDTO player, Guid playlistId);

        /// <summary>
        /// The next track of a playing (sequential) playlist, or the previous one with <paramref name="back"/>.
        /// <paramref name="fromTrackIndex"/>: the index the caller thinks is playing; when another one already
        /// moved on, nothing changes (two GM tabs reacting to the same track ending).
        /// </summary>
        Task<TrackChangeResult> ChangeTrackAsync(IMediator mediator, GameLobby? lobby, PlayerDTO player, Guid playlistId, bool back, int? fromTrackIndex = null);

        /// <summary>
        /// Plays a sound (a soundboard's file) for everyone connected, at the GM's volume: the file's own
        /// times that of the soundboard it's played from (<paramref name="soundboardId"/>), looped if it says so.
        /// Without a running game (<paramref name="lobby"/> null) only the permission check runs.
        /// </summary>
        Task<CommandResponse> PlaySoundAsync(IMediator mediator, Guid gameId, GameLobby? lobby, PlayerDTO player, Guid resourceId, Guid? soundboardId);

        /// <summary>Stops a sound for everyone; every sound playing when <paramref name="resourceId"/> is null.</summary>
        Task<CommandResponse> StopSoundAsync(IMediator mediator, Guid gameId, GameLobby? lobby, PlayerDTO player, Guid? resourceId);
    }

    /// <summary>What <see cref="IPlaybackService.ChangeTrackAsync"/> did.</summary>
    public sealed class TrackChangeResult
    {
        /// <summary>Not Ok: refused (the rest says nothing).</summary>
        public CommandResponse Response { get; init; } = CommandResponse.Ok;
        /// <summary>The playlist ended (or wasn't playing): it's stopped.</summary>
        public bool Ended { get; init; }
        /// <summary>Nothing changed: someone moved on first, or a concurrent playlist has no next track.</summary>
        public bool Skipped { get; init; }
    }
}
