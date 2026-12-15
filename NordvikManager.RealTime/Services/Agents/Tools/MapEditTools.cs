using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
using NordvikManager.Services.Interfaces;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    internal static class AgentMapSettings
    {
        public static readonly (string Name, string Type, string Description, bool Required)[] Fields =
        {
            ("name", "string", "The map's name.", false),
            ("gridSize", "integer", "One grid square, in map pixels (e.g. 50).", false),
            ("gridVisible", "boolean", "Show the grid.", false),
            ("gridColor", "string", "The grid's color, e.g. #000000.", false),
            ("width", "integer", "Width in map pixels.", false),
            ("height", "integer", "Height in map pixels.", false),
        };

        /// <summary>The settings given (IMapService checks them).</summary>
        public static MapSettings Read(JsonElement args) => new()
        {
            Name = AgentArgs.String(args, "name"),
            GridSize = Whole(AgentArgs.Number(args, "gridSize")),
            GridVisible = UpdateElementTool.Has(args, "gridVisible") ? AgentArgs.Bool(args, "gridVisible", true) : null,
            GridColor = AgentArgs.String(args, "gridColor"),
            Width = Whole(AgentArgs.Number(args, "width")),
            Height = Whole(AgentArgs.Number(args, "height")),
        };

        // Out of int's range is out of IMapService's range too: its check names the field.
        private static int? Whole(double? number) => number == null ? null : (int)Math.Clamp(Math.Round(number.Value), int.MinValue, int.MaxValue);
    }

    public sealed class CreateMapTool : IAgentTool
    {
        private readonly IMapService maps;

        public CreateMapTool(IMapService maps) => this.maps = maps;

        public string Name => "create_map";
        public bool RunsGameOnly => true;
        public bool ChangesGame => true;
        public string Description =>
            "Adds a map (a scene: background, tokens, grid), with its name and grid; with imageId, that image material is its " +
            "background and the map takes its size. Nobody sees it until it's shown (show_map). Returns its id.";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentArgs.Schema(AgentMapSettings.Fields);
                schema["properties"]!["imageId"] = new JsonObject { ["type"] = "string", ["description"] = "An image material (list_materials) for its background." };
                return schema;
            }
        }
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var (id, name) = await maps.CreateAsync(context.Game, AgentMapSettings.Read(args), imageId: AgentArgs.Guid(args, "imageId"));
            return AgentToolResult.Json(new { id, name });
        }
    }

    public sealed class UpdateMapTool : IAgentTool
    {
        private readonly IMapService maps;

        public UpdateMapTool(IMapService maps) => this.maps = maps;

        public string Name => "update_map";
        public bool ChangesGame => true;
        public string Description =>
            "Renames a map or changes its grid or size. Only what you give changes. Needs Edit on the map.";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentArgs.Schema(AgentMapSettings.Fields);
                schema["properties"]!["mapId"] = new JsonObject { ["type"] = "string", ["description"] = AgentMaps.MapIdDescription };
                return schema;
            }
        }
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var settings = AgentMapSettings.Read(args);
            if (settings.IsEmpty)
                throw new AgentToolException("Nothing to change: give name, gridSize, gridVisible, gridColor, width or height.");
            var mapId = await AgentMaps.ResolveAsync(context, args);
            await maps.UpdateAsync(context.Game, mapId, settings);
            return AgentToolResult.Ok("Updated.");
        }
    }

    public sealed class CreateBattleMapTool : IAgentTool
    {
        private readonly IMapService maps;

        public CreateBattleMapTool(IMapService maps) => this.maps = maps;

        public string Name => "create_battle_map";
        public bool ChangesGame => true;
        public string Description =>
            "GM only. Adds a battle map: a view (a Battlemap panel in layouts) that shows one map at a time. Most games " +
            "need only one; switch what it shows with show_map. Returns its id.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("name", "string", "The view's name.", true),
            ("mapId", "string", "The map it shows first.", true));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var name = AgentArgs.RequiredString(args, "name").Trim();
            var mapId = AgentArgs.Guid(args, "mapId", required: true)!.Value;
            var id = await maps.CreateViewAsync(context.Game, name, mapId);
            return AgentToolResult.Json(new { id, name, mapId });
        }
    }

    public sealed class ShowMapTool : IAgentTool
    {
        private readonly IMapService maps;

        public ShowMapTool(IMapService maps) => this.maps = maps;

        public string Name => "show_map";
        public bool ChangesGame => true;
        public string Description =>
            "GM only. Shows a map to everyone: the battle map view (default: the game's first) switches to it.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("mapId", "string", "The map to show.", true),
            ("battleMapId", "string", "The view to switch; default: the game's first.", false));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var mapId = AgentArgs.Guid(args, "mapId", required: true)!.Value;
            var given = AgentArgs.Guid(args, "battleMapId");
            if (context.Lobby == null)
                throw new AgentToolException("The game isn't running: the GM has to start a session first.");
            var view = await ActiveMap.BattleMapAsync(context.Mediator, context.Lobby, null, given?.ToString());
            if (view?.Id == null || (given != null && view.Id != given))
                throw new AgentToolException(given != null
                    ? "There is no such battle map: see get_game_overview."
                    : "The game has no battle map view: add one with create_battle_map.");

            await maps.ShowAsync(context.Game, view.Id.Value, mapId);
            return AgentToolResult.Ok($"\"{view.Name}\" now shows the map.");
        }
    }
}
