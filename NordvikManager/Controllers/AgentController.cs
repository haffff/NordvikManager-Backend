using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NordvikManager.Api.Endpoints;
using NordvikManager.Application.Commands.Agent;
using NordvikManager.Domain.Entities.Auth;
using System;
using System.Threading.Tasks;

namespace NordvikManager.Controllers
{
    /// <summary>
    /// Connecting a user's own AI client to a game over this server's MCP endpoint (/mcp).
    /// The logic is in <see cref="AgentEndpoints"/>, shared with hosts without ASP.NET Core.
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    public class AgentController : Controller
    {
        private readonly AgentEndpoints endpoints;

        public AgentController(IMediator mediator)
        {
            endpoints = new AgentEndpoints(mediator);
        }

        private User? CurrentUser => HttpContext.Items["User"] as User;

        [HttpGet("players")]
        [Authorize]
        public async Task<IActionResult> Players(Guid gameId)
            => (await endpoints.Players(CurrentUser, gameId)).ToActionResult();

        [HttpGet("connection")]
        [Authorize]
        public IActionResult Connection([FromServices] NordvikManager.Api.IMcpConnection mcp)
            => endpoints.Connection(mcp).ToActionResult();

        [HttpGet("access")]
        [Authorize]
        public async Task<IActionResult> Access(Guid gameId)
            => (await endpoints.Access(CurrentUser, gameId)).ToActionResult();

        [HttpGet("tokens")]
        [Authorize]
        public async Task<IActionResult> Tokens(Guid gameId)
            => (await endpoints.Tokens(CurrentUser, gameId)).ToActionResult();

        [HttpPost("tokens")]
        [Authorize]
        public async Task<IActionResult> CreateToken([FromBody] CreateAgentTokenCommand command)
            => (await endpoints.CreateToken(CurrentUser, command)).ToActionResult();

        [HttpPost("tokens/revoke")]
        [Authorize]
        public async Task<IActionResult> RevokeToken([FromBody] RevokeAgentTokenCommand command)
            => (await endpoints.RevokeToken(CurrentUser, command)).ToActionResult();
    }
}
