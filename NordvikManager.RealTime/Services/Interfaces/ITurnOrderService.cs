using System;
using System.Threading.Tasks;
using NordvikManager.Application.Commands.TurnOrder;
using NordvikManager.Services.Implementations;

namespace NordvikManager.Services.Interfaces
{
    /// <summary>
    /// A map's turn order, shared by the turn order action steps and the AI's turn order tools: the
    /// change goes through the lobby's turnorder_* command as the call's player (<see cref="GameCall"/>),
    /// so everyone hears of it and the Turn Changed hook fires; a refusal throws <see cref="GameRefusedException"/>.
    /// </summary>
    public interface ITurnOrderService
    {
        /// <summary>
        /// Makes the change: <paramref name="change"/>'s Operation and the fields that operation reads
        /// (its GameId, MapId and Player are the call's and <paramref name="mapId"/>). Returns what changed.
        /// </summary>
        Task<TurnOrderNotice> ChangeAsync(GameCall call, Guid mapId, TurnOrderCommand change);
    }
}
