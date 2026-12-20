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
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    // Layouts for AIs. What changes is ILayoutService's (shared with the Layout step).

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
        private readonly ILayoutService layouts;

        public CreateLayoutTool(ILayoutService layouts) => this.layouts = layouts;

        public string Name => "create_layout";
        public bool ChangesGame => true;
        public string Description =>
            "Saves a layout (an arrangement of panels) from a preset (\"combat\", \"exploration\", \"roleplay\") or a spec " +
            "(read get_guide layouts first). Show it to everyone with apply_layout. Returns its id.";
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
                    ["description"] = "The arrangement (get_guide layouts).",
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
            var makeDefault = AgentArgs.Bool(args, "makeDefault");
            var shared = AgentArgs.Bool(args, "shareWithPlayers");
            var id = await layouts.CreateAsync(context.Game, name, spec, AgentArgs.Guid(args, "battleMapId"), makeDefault, shared);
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
        private readonly ILayoutService layouts;

        public ApplyLayoutTool(ILayoutService layouts) => this.layouts = layouts;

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
            await layouts.ApplyAsync(context.Game, id);
            return AgentToolResult.Ok("Everyone switched to the layout.");
        }
    }

    public sealed class SetDefaultLayoutTool : IAgentTool
    {
        private readonly ILayoutService layouts;

        public SetDefaultLayoutTool(ILayoutService layouts) => this.layouts = layouts;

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
                await layouts.AssignAsync(context.Game, playerId.Value, toDefault ? null : Guid.Parse(text));
                return AgentToolResult.Ok(toDefault
                    ? "The player gets the game's default layout now."
                    : "The player gets that layout when they join.");
            }

            var id = AgentArgs.Guid(args, "layoutId", required: true)!.Value;
            await layouts.SetDefaultAsync(context.Game, id);
            return AgentToolResult.Ok("It's the default layout now.");
        }
    }

    public sealed class DeleteLayoutTool : IAgentTool
    {
        private readonly ILayoutService layouts;

        public DeleteLayoutTool(ILayoutService layouts) => this.layouts = layouts;

        public string Name => "delete_layout";
        public bool ChangesGame => true;
        public string Description => "Deletes a layout. Needs Remove on it. Ask first unless the user clearly asked for it.";
        public JsonObject InputSchema => AgentArgs.Schema(("layoutId", "string", "The layout (list_layouts).", true));
        public bool ReadOnly => false;
        public bool Destructive => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "layoutId", required: true)!.Value;
            await layouts.DeleteAsync(context.Game, id);
            return AgentToolResult.Ok("Deleted.");
        }
    }
}
