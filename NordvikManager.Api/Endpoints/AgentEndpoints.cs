using MediatR;
using NordvikManager.Application.Commands.Agent;
using NordvikManager.Application.Commands.Game.Player.GetPlayer;
using NordvikManager.Application.Commands.Player.GetDrivablePlayers;
using NordvikManager.Domain.Entities.Auth;

namespace NordvikManager.Api.Endpoints
{
    /// <summary>
    /// api/Agent: connecting a user's own AI client (Claude, Copilot, Cursor...) to a game over
    /// the GM server's MCP endpoint (AgentController delegates here). Tokens are per game and per
    /// player the AI acts as; see CLAUDE.md "AI agents".
    /// </summary>
    public sealed class AgentEndpoints
    {
        private const string McpReason = "Connecting your own AI app (Claude, Copilot, Cursor) needs the MCP endpoint of a GM server; a browser can't take connections from other apps.";

        private readonly IMediator mediator;

        public AgentEndpoints(IMediator mediator)
        {
            this.mediator = mediator;
        }

        /// <summary>The players the caller's AI may act as in the game: their own, plus the agent players they drive.</summary>
        [ApiRoute("GET", "api/Agent/players")]
        public async Task<ApiResult> Players(User? user, Guid gameId)
        {
            var player = await mediator.Send(new GetPlayerCommand { User = user, GameID = gameId });
            if (player?.Player?.Id == null)
                return ApiResult.Unauthorized(new { error = "You are not a player in this game." });

            return ApiResult.Ok(await mediator.Send(new GetDrivablePlayersCommand { GameId = gameId, PlayerId = player.Player.Id.Value }));
        }

        /// <summary>The address AI clients connect to (the MCP endpoint), and whether the GM set it for others to reach.</summary>
        [ApiRoute("GET", "api/Agent/connection", NativeOnly = true, Reason = McpReason)]
        public ApiResult Connection([ApiService] IMcpConnection mcp) => ApiResult.Ok(mcp.Describe());

        /// <summary>Whether the caller may connect an AI app to the game (the server owner's MCP settings), and why not.</summary>
        [ApiRoute("GET", "api/Agent/access", NativeOnly = true, Reason = McpReason)]
        public async Task<ApiResult> Access(User? user, Guid gameId)
            => ApiResult.Ok(await mediator.Send(new GetMcpAccessCommand { User = user, GameId = gameId }));

        /// <summary>The caller's working AI connections (tokens) in the game; never the tokens themselves.</summary>
        [ApiRoute("GET", "api/Agent/tokens", NativeOnly = true, Reason = McpReason)]
        public async Task<ApiResult> Tokens(User? user, Guid gameId)
            => ApiResult.Ok(await mediator.Send(new GetAgentTokensCommand { User = user, GameId = gameId }));

        /// <summary>A new AI connection: the token is in this answer only, it can't be shown again.</summary>
        [ApiRoute("POST", "api/Agent/tokens", NativeOnly = true, Reason = McpReason)]
        public async Task<ApiResult> CreateToken(User? user, CreateAgentTokenCommand command)
        {
            command.User = user;
            return ApiResult.Ok(await mediator.Send(command));
        }

        /// <summary>Stops one of the caller's AI connections from working.</summary>
        [ApiRoute("POST", "api/Agent/tokens/revoke", NativeOnly = true, Reason = McpReason)]
        public async Task<ApiResult> RevokeToken(User? user, RevokeAgentTokenCommand command)
        {
            command.User = user;
            return await mediator.Send(command)
                ? ApiResult.Ok()
                : ApiResult.NotFound(new { error = "You have no such AI connection." });
        }
    }
}
