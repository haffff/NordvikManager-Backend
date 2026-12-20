using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using NordvikManager.Application.Commands.BattleMap;
using NordvikManager.Application.Commands.TurnOrder;
using NordvikManager.Services.Interfaces;

namespace NordvikManager.Services.Agents.Tools
{
    internal static class AgentMaps
    {
        /// <summary>The map asked for, else the one the game shows now (its first battle map view's, as ActiveMap).</summary>
        public static async Task<Guid> ResolveAsync(AgentToolContext context, JsonElement args)
        {
            var mapId = AgentArgs.Guid(args, "mapId");
            if (mapId != null)
                return mapId.Value;
            return (await ViewsAsync(context)).FirstOrDefault()?.MapId
                ?? throw new AgentToolException("No map is shown now: give \"mapId\" (get_game_overview lists them).");
        }

        /// <summary>The battle map views the actor can see, each with the map it shows.</summary>
        public static async Task<List<NordvikManager.Application.DataTransferObjects.Game.BattleMapDto>> ViewsAsync(AgentToolContext context) =>
            (await context.Mediator.Send(new GetBattleMapsCommand { GameID = context.GameId, Player = context.Call.Actor }))?
                .Where(v => v.MapId != null).ToList() ?? new();

        public const string MapIdDescription = "The map; default: the one the game shows now.";
    }

    public sealed class GetTurnOrderTool : IAgentTool
    {
        public string Name => "get_turn_order";
        public string Description =>
            "The turn order (initiative) of a map: the round, whose turn it is, and the entries you may see. " +
            "canEndTurn says if you may end the current turn, canEdit if you may change the order.";
        public JsonObject InputSchema => AgentArgs.Schema(("mapId", "string", AgentMaps.MapIdDescription, false));
        public bool ReadOnly => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var mapId = await AgentMaps.ResolveAsync(context, args);
            var order = await context.Mediator.Send(new GetTurnOrderCommand { GameId = context.GameId, MapId = mapId, Player = context.Call.Actor });
            if (order == null || order.Entries.Count == 0)
                return AgentToolResult.Ok("There is no turn order on this map.");
            return AgentToolResult.Json(new
            {
                mapId,
                round = order.Round,
                currentEntryId = order.CurrentEntryId,
                current = order.Entries.FirstOrDefault(e => e.Id == order.CurrentEntryId)?.Name,
                canEndTurn = order.CanEndTurn,
                canEdit = order.CanEdit,
                entries = order.Entries.Select(e => new { id = e.Id, name = e.Name, initiative = e.Initiative, elementId = e.ElementId, yours = e.Controlled ? true : (bool?)null }),
            });
        }
    }

    public sealed class EndTurnTool : IAgentTool
    {
        private readonly ITurnOrderService turnOrder;

        public EndTurnTool(ITurnOrderService turnOrder) => this.turnOrder = turnOrder;

        public string Name => "end_turn";
        public string Description =>
            "Ends the current turn and moves to the next one. A player may end their own turn; " +
            "the GM (or whoever may edit the order) may advance it at any time.";
        public JsonObject InputSchema => AgentArgs.Schema(("mapId", "string", AgentMaps.MapIdDescription, false));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var mapId = await AgentMaps.ResolveAsync(context, args);
            var order = await context.Mediator.Send(new GetTurnOrderCommand { GameId = context.GameId, MapId = mapId, Player = context.Call.Actor });
            if (order == null || order.Entries.Count == 0)
                throw new AgentToolException("There is no turn order on this map.");
            if (!order.CanEdit && !order.CanEndTurn)
                throw new AgentToolException("It isn't your turn, and you may not advance the order.");

            await turnOrder.ChangeAsync(context.Game, mapId,
                new TurnOrderCommand { Operation = order.CanEdit ? TurnOrderOperation.Advance : TurnOrderOperation.EndTurn });

            var after = await context.Mediator.Send(new GetTurnOrderCommand { GameId = context.GameId, MapId = mapId, Player = context.Call.Actor });
            var next = after?.Entries.FirstOrDefault(e => e.Id == after.CurrentEntryId)?.Name;
            return AgentToolResult.Ok(next == null ? "Turn ended." : $"Turn ended. Round {after!.Round}: {next}'s turn.");
        }
    }
}
