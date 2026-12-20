using MediatR;
using NordvikManager.Application.Commands.Game.Player.GetPlayer;
using NordvikManager.Domain.Entities.Auth;
using NordvikManager.Domain.Enums;
using NordvikManager.WebRTC.Traffic;
using System;
using System.Threading.Tasks;

namespace NordvikManager.Api.Endpoints
{
    /// <summary>
    /// api/Traffic (TrafficController delegates here): a game's data channel traffic, recorded
    /// while a GM asks for it (<see cref="TrafficMeter"/>), for the debug console's Traffic tab.
    /// Only for who runs the game: it names every player.
    /// </summary>
    public sealed class TrafficEndpoints
    {
        private readonly IMediator _mediator;
        private readonly ITrafficMeters _meters;

        public TrafficEndpoints(IMediator mediator, ITrafficMeters meters)
        {
            _mediator = mediator;
            _meters = meters;
        }

        [ApiRoute("GET", "api/Traffic")]
        public Task<ApiResult> Get(User? user, Guid gameId) =>
            WithMeter(user, gameId, meter => meter.Snapshot());

        [ApiRoute("POST", "api/Traffic/Start")]
        public Task<ApiResult> Start(User? user, Guid gameId) =>
            WithMeter(user, gameId, meter => { meter.Start(); return meter.Snapshot(); });

        [ApiRoute("POST", "api/Traffic/Stop")]
        public Task<ApiResult> Stop(User? user, Guid gameId) =>
            WithMeter(user, gameId, meter => { meter.Stop(); return meter.Snapshot(); });

        [ApiRoute("POST", "api/Traffic/Reset")]
        public Task<ApiResult> Reset(User? user, Guid gameId) =>
            WithMeter(user, gameId, meter => { meter.Reset(); return meter.Snapshot(); });

        private async Task<ApiResult> WithMeter(User? user, Guid gameId, Func<TrafficMeter, TrafficSnapshot> act)
        {
            if (user == null)
                return ApiResult.Unauthorized();

            var player = (await _mediator.Send(new GetPlayerCommand { GameID = gameId, User = user }))?.Player;
            if (player == null)
                return ApiResult.Unauthorized(new { error = "You are not a player in this game." });
            if (player.IsOwner != true && (player.Permission == null || (player.Permission & Permission.Edit) == 0))
                return ApiResult.Forbid();

            return ApiResult.Ok(act(_meters.For(gameId)));
        }
    }
}
