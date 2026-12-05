using MediatR;
using NordvikManager.Application.Commands.Assistant;
using NordvikManager.Application.Commands.Game.Player.GetPlayer;
using NordvikManager.Domain.Entities.Auth;

namespace NordvikManager.Api.Endpoints
{
    /// <summary>
    /// api/Assistant: a game's in-game assistant (/ai in chat) settings (AssistantController
    /// delegates here). The AI provider is the server's (ServerSettings, local admin).
    /// </summary>
    public sealed class AssistantEndpoints
    {
        private readonly IMediator mediator;

        public AssistantEndpoints(IMediator mediator)
        {
            this.mediator = mediator;
        }

        /// <summary>The game's assistant settings, and whether the server has an AI provider.</summary>
        [ApiRoute("GET", "api/Assistant/settings")]
        public async Task<ApiResult> Settings(User? user, Guid gameId)
        {
            var player = await mediator.Send(new GetPlayerCommand { User = user, GameID = gameId });
            if (player?.Player == null)
                return ApiResult.Unauthorized(new { error = "You are not a player in this game." });
            return ApiResult.Ok(await mediator.Send(new GetGameAssistantSettingsCommand { GameId = gameId, Player = player.Player }));
        }

        /// <summary>Changes the game's assistant settings (GMs).</summary>
        [ApiRoute("POST", "api/Assistant/settings")]
        public async Task<ApiResult> SetSettings(User? user, SetGameAssistantSettingsCommand command)
        {
            var player = await mediator.Send(new GetPlayerCommand { User = user, GameID = command.GameId });
            if (player?.Player == null)
                return ApiResult.Unauthorized(new { error = "You are not a player in this game." });
            command.Player = player.Player;
            return ApiResult.Ok(await mediator.Send(command));
        }
    }
}
