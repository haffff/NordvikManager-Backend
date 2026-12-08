using NordvikManager.Application.Commands.Soundboard.GetSoundPlayback;
using NordvikManager.Application.Commands.Game.Player.GetPlayer;
using NordvikManager.Application.Commands.Soundboard.PlaySound;
using NordvikManager.Application.Commands.Soundboard.StopSound;
using NordvikManager.Domain.Enums;
using NordvikManager.Controllers.Requests;
using NordvikManager.Domain.Entities.Auth;
using NordvikManager.Services;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Interfaces;
using MediatR;
using Newtonsoft.Json.Linq;
using System;
using System.Threading.Tasks;
using NordvikManager.Api;

namespace NordvikManager.Api.Endpoints
{
    /// <summary>api/Soundboard (SoundboardController delegates here).</summary>
    public sealed class SoundboardEndpoints
    {
        private readonly IMediator mediator;
        private readonly ILobbyService _lobbyService;
        private readonly IPlaybackService _playback;

        // The playback service is stateless: hosts that don't pass one get their own.
        public SoundboardEndpoints(IMediator mediator, ILobbyService lobbyService, IPlaybackService? playback = null)
        {
            this.mediator = mediator;
            _lobbyService = lobbyService;
            _playback = playback ?? new PlaybackService();
        }

        [ApiRoute("POST", "api/Soundboard/PlaySound")]
        public async Task<ApiResult> PlaySound(User? user, Guid gameId, ResourceIdRequest request)
        {
            var playerResult = await GetPlayerIfExists(gameId, user);
            if (playerResult?.Player == null)
                return ApiResult.BadRequest();

            var result = await _playback.PlaySoundAsync(mediator, gameId, _lobbyService.GetLobby(gameId), playerResult.Player,
                request.ResourceId, request.SoundboardId);

            return ApiResult.Ok(new { response = result });
        }

        [ApiRoute("POST", "api/Soundboard/StopSound")]
        public async Task<ApiResult> StopSound(User? user, Guid gameId, ResourceIdRequest request)
        {
            var playerResult = await GetPlayerIfExists(gameId, user);
            if (playerResult?.Player == null)
                return ApiResult.BadRequest();

            var result = await _playback.StopSoundAsync(mediator, gameId, _lobbyService.GetLobby(gameId), playerResult.Player, request.ResourceId);

            return ApiResult.Ok(new { response = result });
        }

        // Silence: every sound playing stops for everyone (same permission as stopping one).
        [ApiRoute("POST", "api/Soundboard/StopAllSounds")]
        public async Task<ApiResult> StopAllSounds(User? user, Guid gameId)
        {
            var playerResult = await GetPlayerIfExists(gameId, user);
            if (playerResult?.Player == null)
                return ApiResult.BadRequest();

            var result = await _playback.StopSoundAsync(mediator, gameId, _lobbyService.GetLobby(gameId), playerResult.Player, null);

            return ApiResult.Ok(new { response = result });
        }

        private async Task<GetPlayerCommandResponse> GetPlayerIfExists(Guid? gameID, User user)
        {
            GetPlayerCommand getPlayer = new GetPlayerCommand();
            getPlayer.GameID = gameID;
            getPlayer.User = user;

            var playerResult = await mediator.Send(getPlayer);
            return playerResult;
        }
    }

}
