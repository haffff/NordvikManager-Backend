using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NordvikManager.Api.Endpoints;
using NordvikManager.Application.Commands.Assistant;
using NordvikManager.Domain.Entities.Auth;
using System;
using System.Threading.Tasks;

namespace NordvikManager.Controllers
{
    /// <summary>
    /// A game's in-game assistant (/ai) settings. The logic is in <see cref="AssistantEndpoints"/>,
    /// shared with hosts without ASP.NET Core.
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    public class AssistantController : Controller
    {
        private readonly AssistantEndpoints endpoints;

        public AssistantController(IMediator mediator)
        {
            endpoints = new AssistantEndpoints(mediator);
        }

        private User? CurrentUser => HttpContext.Items["User"] as User;

        [HttpGet("settings")]
        [Authorize]
        public async Task<IActionResult> Settings(Guid gameId)
            => (await endpoints.Settings(CurrentUser, gameId)).ToActionResult();

        [HttpPost("settings")]
        [Authorize]
        public async Task<IActionResult> SetSettings([FromBody] SetGameAssistantSettingsCommand command)
            => (await endpoints.SetSettings(CurrentUser, command)).ToActionResult();
    }
}
