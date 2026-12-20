using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NordvikManager.Api.Endpoints;
using NordvikManager.Domain.Entities.Auth;
using NordvikManager.WebRTC.Traffic;
using System;
using System.Threading.Tasks;

namespace NordvikManager.Controllers
{
    /// <summary>
    /// A game's data channel traffic, recorded while a GM asks for it.
    /// The logic is in <see cref="TrafficEndpoints"/>, shared with hosts without ASP.NET Core.
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class TrafficController : Controller
    {
        private readonly TrafficEndpoints endpoints;

        public TrafficController(IMediator mediator, ITrafficMeters meters)
        {
            endpoints = new TrafficEndpoints(mediator, meters);
        }

        private User? CurrentUser => HttpContext.Items["User"] as User;

        [HttpGet]
        public async Task<IActionResult> Get(Guid gameId)
            => (await endpoints.Get(CurrentUser, gameId)).ToActionResult();

        [HttpPost]
        [Route("Start")]
        public async Task<IActionResult> Start(Guid gameId)
            => (await endpoints.Start(CurrentUser, gameId)).ToActionResult();

        [HttpPost]
        [Route("Stop")]
        public async Task<IActionResult> Stop(Guid gameId)
            => (await endpoints.Stop(CurrentUser, gameId)).ToActionResult();

        [HttpPost]
        [Route("Reset")]
        public async Task<IActionResult> Reset(Guid gameId)
            => (await endpoints.Reset(CurrentUser, gameId)).ToActionResult();
    }
}
