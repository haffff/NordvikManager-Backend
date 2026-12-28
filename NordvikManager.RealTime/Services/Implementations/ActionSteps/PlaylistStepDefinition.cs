using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Interfaces;
using MediatR;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>Plays, pauses or stops a music playlist, or changes its track, through IPlaybackService (shared with control_playlist).</summary>
    public class PlaylistStepDefinition : IActionStepDefinition
    {
        public const string Step = "Playlist";

        private readonly IPlaybackService _playback;

        public PlaylistStepDefinition(IPlaybackService playback) => _playback = playback;

        public string Name => "Playlist";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[] { "music", "playlist", "audio", "ambience", "play", "pause", "stop", "next track", "skip" };
        public string Category => StepCategories.Sound;
        public string Description => "Plays (or resumes, if paused), pauses or stops a music playlist for everyone in the game, " +
            "or moves it to its next or previous track.";
        public string? Summary => "{Operation} playlist {PlaylistId}";
        public Type DataType => typeof(PlaylistStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<PlaylistStepData>() ?? new PlaylistStepData();
            var operation = StepOperation.Parse(Step, data.Operation, "Play", "Pause", "Stop", "Next", "Previous");

            if (!Guid.TryParse(data.PlaylistId?.Trim(), out var playlistId))
                throw new ActionProcessException($"{Step}: 'PlaylistId' must be a valid playlist ID.");

            var system = gameLobby.SystemPlayer;
            switch (operation)
            {
                case "Play":
                    if (await _playback.PlayPlaylistAsync(mediator, gameLobby, system, playlistId) == CommandResponse.NoResource)
                        throw new ActionProcessException($"{Step}: playlist '{playlistId}' was not found or has no tracks.");
                    break;
                case "Pause":
                    await _playback.PausePlaylistAsync(mediator, gameLobby, system, playlistId);
                    break;
                case "Stop":
                    await _playback.StopPlaylistAsync(mediator, gameLobby, system, playlistId);
                    break;
                default: // Next, Previous
                    if (!gameLobby.ActivePlaylistPlaybacks.ContainsKey(playlistId))
                        throw new ActionProcessException($"{Step}: playlist '{playlistId}' isn't playing: play it first.");
                    var change = await _playback.ChangeTrackAsync(mediator, gameLobby, system, playlistId, back: operation == "Previous");
                    if (change.Response != CommandResponse.Ok)
                        throw new ActionProcessException($"{Step}: playlist '{playlistId}' could not change its track ({change.Response}).");
                    break;
            }
        }
    }
}
