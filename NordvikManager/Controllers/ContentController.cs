using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NordvikManager.Api.Endpoints;
using NordvikManager.Controllers.Requests;
using NordvikManager.Services;
using NordvikManager.Services.Interfaces;
using System;
using System.Threading.Tasks;

namespace NordvikManager.Controllers
{
    /// <summary>Images and property packs shared on Central. The logic is in <see cref="ContentEndpoints"/>, shared with hosts without ASP.NET Core.</summary>
    [Route("api/[controller]")]
    [ApiController]
    public class ContentController : Controller
    {
        private readonly ContentEndpoints endpoints;

        public ContentController(IMediator mediator, ILobbyService lobbyService, ICentralServerService centralServerService)
        {
            endpoints = new ContentEndpoints(mediator, lobbyService, centralServerService);
        }

        [HttpGet]
        [Authorize]
        [Route("List")]
        public async Task<IActionResult> List([FromQuery] Guid gameId, [FromQuery] string? q = null, [FromQuery] string? type = null, [FromQuery] string? tag = null, [FromQuery] int page = 1)
        {
            var context = HttpContext.ToApiContext();
            return HttpContext.Respond(context, await endpoints.List(context, gameId, q, type, tag, page));
        }

        [HttpGet]
        [Authorize]
        [Route("Thumbnail")]
        public async Task<IActionResult> Thumbnail([FromQuery] Guid gameId, [FromQuery] Guid id)
        {
            var context = HttpContext.ToApiContext();
            return HttpContext.Respond(context, await endpoints.Thumbnail(context, gameId, id));
        }

        [HttpGet]
        [Authorize]
        [Route("Pack")]
        public async Task<IActionResult> Pack([FromQuery] Guid gameId, [FromQuery] Guid id)
        {
            var context = HttpContext.ToApiContext();
            return HttpContext.Respond(context, await endpoints.Pack(context, gameId, id));
        }

        [HttpPost]
        [Authorize]
        [Route("MakePack")]
        public async Task<IActionResult> MakePack([FromQuery] Guid gameId, [FromBody] MakePackRequest request)
        {
            var context = HttpContext.ToApiContext();
            return HttpContext.Respond(context, await endpoints.MakePack(context, gameId, request));
        }

        [HttpPost]
        [Authorize]
        [Route("Add")]
        public async Task<IActionResult> Add([FromQuery] Guid gameId, [FromBody] AddContentRequest request)
        {
            var context = HttpContext.ToApiContext();
            return HttpContext.Respond(context, await endpoints.Add(context, gameId, request));
        }
    }
}
