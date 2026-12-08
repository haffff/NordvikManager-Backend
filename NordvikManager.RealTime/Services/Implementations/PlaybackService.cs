using NordvikManager.Application.Commands.Playlist.AdvancePlaylistTrack;
using NordvikManager.Application.Commands.Playlist.PausePlaylist;
using NordvikManager.Application.Commands.Playlist.PlayPlaylist;
using NordvikManager.Application.Commands.Playlist.StopPlaylist;
using NordvikManager.Application.Commands.Soundboard.GetSoundPlayback;
using NordvikManager.Application.Commands.Soundboard.PlaySound;
using NordvikManager.Application.Commands.Soundboard.StopSound;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using MediatR;
using Newtonsoft.Json.Linq;
using System;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations
{
    /// <inheritdoc cref="IPlaybackService"/>
    public class PlaybackService : IPlaybackService
    {
        public async Task<CommandResponse> PlayPlaylistAsync(IMediator mediator, GameLobby lobby, PlayerDTO player, Guid playlistId)
        {
            // Resume-in-place: if a paused entry already exists for this playlist, unpause it
            // rather than restarting from track 0 / re-shuffling.
            if (lobby.ActivePlaylistPlaybacks.TryGetValue(playlistId, out var existing) && existing.IsPaused)
            {
                existing.IsPaused = false;
                existing.CurrentTrackStartedAtUtc = DateTime.UtcNow;

                await lobby.SendToEachAsync(WebSocketCommandNames.PlaylistPlay, existing.ToMessage);

                return CommandResponse.Ok;
            }

            var result = await mediator.Send(new PlayPlaylistCommand
            {
                GameId = lobby.GameId,
                Player = player,
                PlaylistId = playlistId,
            });

            if (result.Response == CommandResponse.Ok && result.TrackOrder.Count > 0)
            {
                var state = new PlaylistPlaybackState
                {
                    PlaylistId = playlistId,
                    Mode = result.Mode,
                    Shuffle = result.Shuffle,
                    Repeat = result.Repeat,
                    TrackOrder = result.TrackOrder,
                    CurrentTrackIndex = 0,
                    IsPaused = false,
                    CurrentTrackStartedAtUtc = DateTime.UtcNow,
                    Volume = result.Volume,
                    TrackVolumes = result.TrackVolumes,
                    TrackNames = result.TrackNames,
                    HideTrackNames = result.HideTrackNames,
                };
                lobby.ActivePlaylistPlaybacks[playlistId] = state;

                await lobby.SendToEachAsync(WebSocketCommandNames.PlaylistPlay, state.ToMessage);
            }

            return result.Response;
        }

        public async Task<CommandResponse> PausePlaylistAsync(IMediator mediator, GameLobby lobby, PlayerDTO player, Guid playlistId)
        {
            var result = await mediator.Send(new PausePlaylistCommand
            {
                GameId = lobby.GameId,
                Player = player,
                PlaylistId = playlistId,
            });

            if (result == CommandResponse.Ok &&
                lobby.ActivePlaylistPlaybacks.TryGetValue(playlistId, out var state))
            {
                state.IsPaused = true;
                await BroadcastPlaylist(lobby, player, WebSocketCommandNames.PlaylistPause,
                    new { playlistId });
            }

            return result;
        }

        public async Task<CommandResponse> StopPlaylistAsync(IMediator mediator, GameLobby lobby, PlayerDTO player, Guid playlistId)
        {
            var result = await mediator.Send(new StopPlaylistCommand
            {
                GameId = lobby.GameId,
                Player = player,
                PlaylistId = playlistId,
            });

            if (result == CommandResponse.Ok)
            {
                lobby.ActivePlaylistPlaybacks.TryRemove(playlistId, out _);
                await BroadcastPlaylist(lobby, player, WebSocketCommandNames.PlaylistStop,
                    new { playlistId });
            }

            return result;
        }

        public async Task<TrackChangeResult> ChangeTrackAsync(IMediator mediator, GameLobby? lobby, PlayerDTO player, Guid playlistId, bool back, int? fromTrackIndex = null)
        {
            if (lobby == null || !lobby.ActivePlaylistPlaybacks.TryGetValue(playlistId, out var state))
                return new TrackChangeResult { Ended = true };

            // Idempotency guard: if the caller's assumed current-track-index no longer
            // matches the authoritative in-memory state, someone else already advanced
            // this playlist (e.g. a second GM tab reacting to the same track ending) —
            // no-op rather than skip a track ahead.
            if (fromTrackIndex.HasValue && fromTrackIndex.Value != state.CurrentTrackIndex)
                return new TrackChangeResult { Skipped = true };

            // Concurrent playlists play all their tracks at once: there is no next or previous.
            if (state.Mode == PlaybackMode.Concurrent)
                return new TrackChangeResult { Skipped = true };

            var result = await mediator.Send(new AdvancePlaylistTrackCommand
            {
                GameId = lobby.GameId,
                Player = player,
                PlaylistId = playlistId,
                CurrentTrackOrder = state.TrackOrder,
                CurrentTrackIndex = state.CurrentTrackIndex,
                Shuffle = state.Shuffle,
                Repeat = state.Repeat,
                Back = back,
            });

            if (result.Response != CommandResponse.Ok)
                return new TrackChangeResult { Response = result.Response };

            if (result.Unchanged)
                return new TrackChangeResult { Skipped = true };

            if (result.Ended)
            {
                lobby.ActivePlaylistPlaybacks.TryRemove(playlistId, out _);
                await BroadcastPlaylist(lobby, player, WebSocketCommandNames.PlaylistStop, new { playlistId });
            }
            else
            {
                state.TrackOrder = result.NextTrackOrder;
                state.CurrentTrackIndex = result.NextTrackIndex;
                state.CurrentTrackStartedAtUtc = DateTime.UtcNow;
                // Clients start the new track at once, so skipping a paused playlist resumes it.
                state.IsPaused = false;
                if (result.NextTrackId.HasValue && result.NextTrackName != null)
                    state.TrackNames[result.NextTrackId.Value] = result.NextTrackName;

                // Players may get less than GMs (hidden names, no upcoming tracks).
                await lobby.SendToEachAsync(WebSocketCommandNames.PlaylistTrackChange, state.TrackChangeMessage);
            }

            return new TrackChangeResult { Ended = result.Ended };
        }

        public async Task<CommandResponse> PlaySoundAsync(IMediator mediator, Guid gameId, GameLobby? lobby, PlayerDTO player, Guid resourceId, Guid? soundboardId)
        {
            var result = await mediator.Send(new PlaySoundCommand
            {
                GameId = gameId,
                Player = player,
                ResourceId = resourceId,
            });

            if (result == CommandResponse.Ok && lobby != null)
            {
                // The GM's volume (the file's own, times the soundboard's it was played from),
                // and whether that soundboard loops it.
                var playback = await mediator.Send(new GetSoundPlaybackCommand
                {
                    GameId = gameId,
                    ResourceId = resourceId,
                    SoundboardId = soundboardId,
                });

                await BroadcastSound(lobby, player, WebSocketCommandNames.SoundPlay, new
                {
                    resourceId,
                    playedBy = player.Id,
                    volume = playback.Volume,
                    loop = playback.Loop,
                });
            }

            return result;
        }

        public async Task<CommandResponse> StopSoundAsync(IMediator mediator, Guid gameId, GameLobby? lobby, PlayerDTO player, Guid? resourceId)
        {
            // Without a sound: silence, every sound stops (same permission as stopping one).
            var result = await mediator.Send(resourceId is { } id
                ? new StopSoundCommand { GameId = gameId, Player = player, ResourceId = id }
                : new StopSoundCommand { GameId = gameId, Player = player });

            if (result == CommandResponse.Ok && lobby != null)
            {
                if (resourceId is { } stopped)
                    await BroadcastSound(lobby, player, WebSocketCommandNames.SoundStop, new { resourceId = stopped });
                else
                    await BroadcastSound(lobby, player, WebSocketCommandNames.SoundStopAll, new { });
            }

            return result;
        }

        // `data` deliberately never places resourceId under a bare "id"/"parentId" key —
        // Resources can receive per-entity Permission rows, which would restrict
        // HandlePostCommand's broadcast to only players with Read on that resource,
        // breaking "heard by everyone connected to the game."
        private static Task BroadcastSound(GameLobby lobby, PlayerDTO player, string command, object data) =>
            BroadcastPlaylist(lobby, player, command, data);

        private static async Task BroadcastPlaylist(GameLobby lobby, PlayerDTO player, string command, object data)
        {
            await lobby.HandlePostCommand(player, new WebSocketCommand
            {
                Command = command,
                Result = WebSocketCommandNames.ResultOk,
                Data = JToken.FromObject(data),
            });
        }
    }
}
