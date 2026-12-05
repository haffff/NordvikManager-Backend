using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using NordvikManager.Application.Commands.BattleMap;
using NordvikManager.Application.Commands.Player.GetGamePlayers;

namespace NordvikManager.Services.Agents.Tools
{
    /// <summary>Who's here and what's on the table: start here.</summary>
    public sealed class GetGameOverviewTool : IAgentTool
    {
        public string Name => "get_game_overview";
        public string Description =>
            "The game you're in: its name, who you are (your player), the other players (GM, AI players), " +
            "the maps (with the one shown now) and battle maps. Call this first; other tools take these ids.";
        public JsonObject InputSchema => AgentArgs.Schema();
        public bool ReadOnly => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var game = await context.Mediator.Send(new GetGameCommand { GameID = context.GameId, PlayerID = context.ActorId });
            if (game == null)
                throw new AgentToolException("This game doesn't exist any more.");
            var players = await context.Mediator.Send(new GetGamePlayersCommand { GameId = context.GameId });
            var me = context.Call.Actor;

            return AgentToolResult.Json(new
            {
                game = game.Name,
                running = context.Lobby != null,
                you = new { id = me.Id, name = me.Name, isGm = me.IsOwner == true, isAgent = me.IsAgent },
                players = players.Select(p => new { id = p.Id, name = p.Name, isGm = p.IsOwner == true ? true : (bool?)null, isAgent = p.IsAgent ? true : (bool?)null }),
                maps = game.Maps?.Select(m => new { id = m.Id, name = m.Name }),
                currentMapId = game.SelectedMap?.Id,
                battleMaps = game.BattleMaps?.Select(b => new { id = b.Id, name = b.Name, mapId = b.MapId }),
            });
        }
    }
}
