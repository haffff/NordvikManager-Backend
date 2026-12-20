using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using NordvikManager.Services.Interfaces;

namespace NordvikManager.Services.Agents.Tools
{
    /// <summary>Puts a token on a map, built as the client builds one when a card is dropped (IElementService, as the Spawn Token step).</summary>
    public sealed class CreateTokenTool : IAgentTool
    {
        private readonly IElementService elements;

        public CreateTokenTool(IElementService elements) => this.elements = elements;

        public string Name => "create_token";
        public bool ChangesGame => true;
        public string Description =>
            "Places a token on a map, at left/top in map pixels (one grid square is the map's gridSize): from a card " +
            "(a character or monster sheet with a token; its picture, size and name come from the card), or from a " +
            "token file. Returns the new element's id. Needs rights on the map (GMs have them).";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("cardId", "string", "The card to make the token from (a card with a token, see get_game_overview / list_templates).", false),
            ("token", "string", "Without a card: a token file (resource key or id).", false),
            ("image", "string", "Without a card: the picture (resource key or id).", false),
            ("left", "number", "Left (x) position.", true),
            ("top", "number", "Top (y) position.", true),
            ("mapId", "string", AgentMaps.MapIdDescription, false));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var cardId = AgentArgs.Guid(args, "cardId");
            var token = AgentArgs.String(args, "token");
            var image = AgentArgs.String(args, "image");
            if (cardId == null && string.IsNullOrWhiteSpace(token))
                throw new AgentToolException("Give \"cardId\" (a card with a token) or \"token\" (a token file).");
            var left = AgentArgs.Number(args, "left", required: true)!.Value;
            var top = AgentArgs.Number(args, "top", required: true)!.Value;
            var mapId = await AgentMaps.ResolveAsync(context, args);

            var (id, size) = await elements.SpawnTokenAsync(context.Game, mapId, new TokenSource(cardId, token, image, left, top));
            return AgentToolResult.Json(new { id, mapId, left, top, size });
        }
    }

    public sealed class UpdateElementTool : IAgentTool
    {
        private readonly IElementService elements;

        public UpdateElementTool(IElementService elements) => this.elements = elements;

        public string Name => "update_element";
        public bool ChangesGame => true;
        public string Description =>
            "Changes an element on a map (a token, shape, image or text): position, rotation, size, visibility, layer " +
            "(also the GM's own layers: list_layers), or its text. Only what you give changes. Use move_element for a plain move. Needs Control on the element.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("elementId", "string", "The element's id (list_elements).", true),
            ("left", "number", "Left (x) position in map pixels.", false),
            ("top", "number", "Top (y) position in map pixels.", false),
            ("angle", "number", "Rotation in degrees.", false),
            ("scale", "number", "Size factor (1 = as built; 2 = twice as big).", false),
            ("text", "string", "New text, for a text element.", false),
            ("visible", "boolean", "Shown on the map.", false),
            ("isPublic", "boolean", "Everyone may see it (false: only who has rights on it).", false),
            ("layer", "string", "A layer's name or number (list_layers): \"map\" (background), \"grid\", \"token\", or one of the GM's own layers.", false));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "elementId", required: true)!.Value;
            var changes = new ElementChanges
            {
                Left = AgentArgs.Number(args, "left"),
                Top = AgentArgs.Number(args, "top"),
                Angle = AgentArgs.Number(args, "angle"),
                Scale = AgentArgs.Number(args, "scale"),
                Text = AgentArgs.String(args, "text"),
                Visible = Has(args, "visible") ? AgentArgs.Bool(args, "visible", true) : null,
                IsPublic = Has(args, "isPublic") ? AgentArgs.Bool(args, "isPublic") : null,
            };
            if (AgentArgs.String(args, "layer") is { } layerName)
                changes.Layer = AgentLayers.Resolve(await AgentLayers.ReadAsync(context), layerName);
            if (changes.IsEmpty)
                throw new AgentToolException("Nothing to change: give at least one of left, top, angle, scale, text, visible, isPublic, layer.");

            await elements.UpdateAsync(context.Game, id, changes);
            return AgentToolResult.Ok("Updated.");
        }

        internal static bool Has(JsonElement args, string name) =>
            args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;
    }

    public sealed class DeleteElementTool : IAgentTool
    {
        private readonly IElementService elements;

        public DeleteElementTool(IElementService elements) => this.elements = elements;

        public string Name => "delete_element";
        public bool ChangesGame => true;
        public string Description =>
            "Removes an element (a token, shape, image or text) from its map, for everyone. Needs Remove on the element. " +
            "Ask first unless the user clearly asked for it.";
        public JsonObject InputSchema => AgentArgs.Schema(("elementId", "string", "The element's id (list_elements).", true));
        public bool ReadOnly => false;
        public bool Destructive => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "elementId", required: true)!.Value;
            await elements.DeleteAsync(context.Game, id);
            return AgentToolResult.Ok("Removed.");
        }
    }
}
