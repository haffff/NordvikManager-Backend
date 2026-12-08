using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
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

        /// <summary>settings_map's partial map (only the fields given), or null when none was.</summary>
        public static JObject? Changes(JsonElement args)
        {
            var map = new JObject();
            if (AgentArgs.String(args, "name") is { } name)
            {
                name = name.Trim();
                if (name.Length is 0 or > 100)
                    throw new AgentToolException("\"name\" is 1 to 100 characters.");
                map["name"] = name;
            }
            foreach (var (field, min, max) in new[] { ("gridSize", 5, 1000), ("width", 100, 20000), ("height", 100, 20000) })
                if (AgentArgs.Number(args, field) is { } number)
                {
                    if (number < min || number > max)
                        throw new AgentToolException($"\"{field}\" is from {min} to {max}.");
                    map[field] = (int)Math.Round(number);
                }
            if (UpdateElementTool.Has(args, "gridVisible"))
                map["gridVisible"] = AgentArgs.Bool(args, "gridVisible", true);
            if (AgentArgs.String(args, "gridColor") is { } color)
                map["gridColor"] = color.Trim();
            return map.Count == 0 ? null : map;
        }

        public static Task Apply(AgentToolContext context, Guid mapId, JObject changes)
        {
            changes["id"] = mapId;
            return context.RunCommandAsync(WebSocketCommandNames.SettingsMap, changes);
        }
    }

    public sealed class CreateMapTool : IAgentTool
    {
        public string Name => "create_map";
        public bool RunsGameOnly => true;
        public bool ChangesGame => true;
        public string Description =>
            "Adds a map (a scene: background, tokens, grid), with its name and grid. " +
            "Nobody sees it until it's shown (show_map). Returns its id.";
        public JsonObject InputSchema => AgentArgs.Schema(AgentMapSettings.Fields);
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var changes = AgentMapSettings.Changes(args);
            var processed = await context.RunCommandAsync(WebSocketCommandNames.MapAdd, new JObject());
            var map = processed.Data as JObject;
            if (!Guid.TryParse((map?["Id"] ?? map?["id"])?.ToString(), out var id))
                throw new AgentToolException("The map was added, but its id didn't come back: see get_game_overview.");
            if (changes != null)
                await AgentMapSettings.Apply(context, id, changes);
            return AgentToolResult.Json(new { id, name = changes?["name"]?.ToString() ?? (map?["Name"] ?? map?["name"])?.ToString() });
        }
    }

    public sealed class UpdateMapTool : IAgentTool
    {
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
            var changes = AgentMapSettings.Changes(args)
                ?? throw new AgentToolException("Nothing to change: give name, gridSize, gridVisible, gridColor, width or height.");
            var mapId = await AgentMaps.ResolveAsync(context, args);
            await AgentMapSettings.Apply(context, mapId, changes);
            return AgentToolResult.Ok("Updated.");
        }
    }

    public sealed class CreateBattleMapTool : IAgentTool
    {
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
            var processed = await context.RunCommandAsync(WebSocketCommandNames.BattleMapAdd, new JObject { ["name"] = name, ["mapId"] = mapId });
            return AgentToolResult.Json(new { id = processed.Data?["id"]?.ToString(), name, mapId });
        }
    }

    public sealed class ShowMapTool : IAgentTool
    {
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

            await context.RunCommandAsync(WebSocketCommandNames.MapChange, new JObject { ["id"] = view.Id, ["mapId"] = mapId });
            return AgentToolResult.Ok($"\"{view.Name}\" now shows the map.");
        }
    }
}
