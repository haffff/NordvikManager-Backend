using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Layouts.GetLayouts;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Agents.Layouts;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    internal static class AgentLayouts
    {
        /// <summary>Everyone may read it (SEE), as the Layouts panel's share button does: else players can't load it.</summary>
        public static Task ShareAsync(AgentToolContext context, Guid layoutId) =>
            context.RunCommandAsync(WebSocketCommandNames.PermissionsUpdate, new JObject
            {
                ["id"] = layoutId,
                ["entityType"] = "LayoutModel",
                ["permissions"] = new JObject { [Guid.Empty.ToString()] = (int)Permission.Read },
            });

        public static JValue Id(Guid id) => new(id.ToString());
    }

    public sealed class ListLayoutsTool : IAgentTool
    {
        public string Name => "list_layouts";
        public string Description =>
            "The game's layouts you can see (arrangements of panels: map, chat, dice, turn order...): id, name, which " +
            "one players get on joining (default), and the players who get this one instead (players: their ids).";
        public JsonObject InputSchema => AgentArgs.Schema();
        public bool ReadOnly => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var layouts = await context.Mediator.Send(new GetLayoutsCommand { GameID = context.GameId, Player = context.Call.Actor, Flat = true })
                ?? throw new AgentToolException("The layouts can't be listed now.");
            return AgentToolResult.Json(layouts.Select(l => new
            {
                id = l.Id,
                name = l.Name,
                @default = l.Default == true ? true : (bool?)null,
                players = l.PlayerIds is { Count: > 0 } ? l.PlayerIds : null,
            }));
        }
    }

    public sealed class CreateLayoutTool : IAgentTool
    {
        public string Name => "create_layout";
        public bool ChangesGame => true;
        public string Description =>
            "Saves a layout (an arrangement of panels) from a preset (\"combat\", \"exploration\", \"roleplay\") or a spec: " +
            "a tree of {\"split\": \"columns\"|\"rows\", \"items\": [...]} whose leaves are {\"panels\": [\"map\"], \"size\": 65} " +
            "(size: percent of the parent; several panels become tabs). Panels: map, chat, dice, turn order, players, cards, " +
            "tools, templates, views, actions, materials, playlists, soundboard, maps, layouts, properties, log. " +
            "Example: {\"split\":\"columns\",\"items\":[{\"panels\":[\"map\"],\"size\":70},{\"split\":\"rows\",\"items\":" +
            "[{\"panels\":[\"turn order\"]},{\"panels\":[\"chat\",\"dice\"]}]}]}. Show it to everyone with apply_layout. " +
            "Players may save their own layouts unless the game forbids it. Returns its id.";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentArgs.Schema(
                    ("name", "string", "The layout's name.", true),
                    ("preset", "string", "\"combat\", \"exploration\" or \"roleplay\" (instead of spec).", false),
                    ("battleMapId", "string", "The battle map view the map panel shows; default: the game's first.", false),
                    ("makeDefault", "boolean", "New players get this layout (GM).", false),
                    ("shareWithPlayers", "boolean", "Players may pick it in their Layouts panel.", false));
                schema["properties"]!["spec"] = new JsonObject
                {
                    ["type"] = "object",
                    ["description"] = "The arrangement: {\"split\": \"columns\"|\"rows\", \"items\": [...]} or {\"panels\": [...]}.",
                };
                return schema;
            }
        }
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var name = AgentArgs.RequiredString(args, "name").Trim();
            if (name.Length > 100)
                throw new AgentToolException("\"name\" is at most 100 characters.");
            var spec = Spec(args);
            if (context.Lobby == null)
                throw new AgentToolException("The game isn't running: the GM has to start a session first.");
            var view = await ActiveMap.BattleMapAsync(context.Mediator, context.Lobby, null, AgentArgs.Guid(args, "battleMapId")?.ToString());

            string value;
            try { value = LayoutBuilder.Build(spec, view?.Id, view?.MapId); }
            catch (LayoutSpecException e) { throw new AgentToolException(e.Message); }

            var makeDefault = AgentArgs.Bool(args, "makeDefault");
            var processed = await context.RunCommandAsync(WebSocketCommandNames.LayoutAdd, new JObject
            {
                ["name"] = name,
                ["value"] = value,
                ["default"] = makeDefault,
            });
            var id = Guid.Parse(processed.Data!["id"]!.ToString());
            var shared = AgentArgs.Bool(args, "shareWithPlayers");
            if (shared)
                await AgentLayouts.ShareAsync(context, id);
            return AgentToolResult.Json(new { id, name, @default = makeDefault ? true : (bool?)null, shared = shared ? true : (bool?)null });
        }

        private static JToken Spec(JsonElement args)
        {
            var preset = AgentArgs.String(args, "preset")?.Trim().ToLowerInvariant();
            var hasSpec = UpdateElementTool.Has(args, "spec");
            if (!string.IsNullOrEmpty(preset))
            {
                if (hasSpec)
                    throw new AgentToolException("Give \"preset\" or \"spec\", not both.");
                return LayoutBuilder.Presets.TryGetValue(preset, out var json)
                    ? JToken.Parse(json)
                    : throw new AgentToolException($"Unknown preset \"{preset}\": {string.Join(", ", LayoutBuilder.Presets.Keys)}.");
            }
            if (!hasSpec)
                throw new AgentToolException("Give \"preset\" or \"spec\".");
            var given = args.GetProperty("spec");
            try
            {
                // Some models send the object as a JSON string.
                return given.ValueKind == JsonValueKind.String ? JToken.Parse(given.GetString()!) : JToken.Parse(given.GetRawText());
            }
            catch (Newtonsoft.Json.JsonException)
            {
                throw new AgentToolException("\"spec\" is not valid JSON.");
            }
        }
    }

    public sealed class ApplyLayoutTool : IAgentTool
    {
        public string Name => "apply_layout";
        public bool RunsGameOnly => true;
        public bool ChangesGame => true;
        public string Description =>
            "Switches everyone in the game (you too) to a layout now; it's shared with the players so they can load it.";
        public JsonObject InputSchema => AgentArgs.Schema(("layoutId", "string", "The layout (list_layouts, create_layout).", true));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "layoutId", required: true)!.Value;
            await AgentLayouts.ShareAsync(context, id);
            await context.RunCommandAsync(WebSocketCommandNames.LayoutForceChange, AgentLayouts.Id(id));
            return AgentToolResult.Ok("Everyone switched to the layout.");
        }
    }

    public sealed class SetDefaultLayoutTool : IAgentTool
    {
        public string Name => "set_default_layout";
        public bool RunsGameOnly => true;
        public bool ChangesGame => true;
        public string Description =>
            "Makes a layout the one players get on joining: the game's default (needs Edit on the layout), or with playerId " +
            "that one player's own, in place of the default (the GM's own too; needs Edit on the game). " +
            "Players who remember their own arrangement keep it.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("layoutId", "string", "The layout (list_layouts). With playerId, \"default\" puts the player back on the game's default.", true),
            ("playerId", "string", "Only this player (their id).", false));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var playerId = AgentArgs.Guid(args, "playerId");
            if (playerId != null)
            {
                var text = AgentArgs.RequiredString(args, "layoutId").Trim();
                var toDefault = text.Equals("default", StringComparison.OrdinalIgnoreCase);
                if (!toDefault && !Guid.TryParse(text, out _))
                    throw new AgentToolException("\"layoutId\" must be a layout's id (list_layouts) or \"default\".");
                await context.RunCommandAsync(WebSocketCommandNames.LayoutAssign, new JObject
                {
                    ["playerId"] = playerId,
                    ["layoutId"] = toDefault ? null : text,
                });
                return AgentToolResult.Ok(toDefault
                    ? "The player gets the game's default layout now."
                    : "The player gets that layout when they join.");
            }

            var id = AgentArgs.Guid(args, "layoutId", required: true)!.Value;
            await context.RunCommandAsync(WebSocketCommandNames.LayoutUpdate, new JObject
            {
                ["id"] = id,
                ["gameModelId"] = context.GameId,
                ["default"] = true,
            });
            return AgentToolResult.Ok("It's the default layout now.");
        }
    }

    public sealed class DeleteLayoutTool : IAgentTool
    {
        public string Name => "delete_layout";
        public bool ChangesGame => true;
        public string Description => "Deletes a layout. Needs Remove on it. Ask first unless the user clearly asked for it.";
        public JsonObject InputSchema => AgentArgs.Schema(("layoutId", "string", "The layout (list_layouts).", true));
        public bool ReadOnly => false;
        public bool Destructive => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "layoutId", required: true)!.Value;
            await context.RunCommandAsync(WebSocketCommandNames.LayoutRemove, AgentLayouts.Id(id));
            return AgentToolResult.Ok("Deleted.");
        }
    }
}
