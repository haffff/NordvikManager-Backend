using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Actions.BuildToken;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    /// <summary>Puts a token on a map, built as the client builds one when a card is dropped (and the Spawn Token step).</summary>
    public sealed class CreateTokenTool : IAgentTool
    {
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

            BuiltToken built;
            try
            {
                built = await context.Mediator.Send(new BuildTokenCommand
                {
                    GameId = context.GameId,
                    Player = context.Call.Actor,
                    MapId = mapId,
                    CardId = cardId,
                    Token = string.IsNullOrWhiteSpace(token) ? null : token,
                    Image = string.IsNullOrWhiteSpace(image) ? null : image,
                    X = left,
                    Y = top,
                });
            }
            catch (ArgumentException e)
            {
                throw new AgentToolException(e.Message);
            }

            // The same payload as SpawnTokenStepDefinition: the token marks make it a token for the client.
            var processed = await context.RunCommandAsync(WebSocketCommandNames.ElementAdd, new JObject
            {
                ["object"] = built.Object.ToString(Newtonsoft.Json.Formatting.None),
                ["mapId"] = mapId,
                ["layer"] = (int)built.Object["layer"]!,
                ["properties"] = new JArray(
                    new JObject { ["name"] = "tokenSize", ["value"] = built.Size.ToString() },
                    new JObject { ["name"] = "isToken", ["value"] = "true" }),
            });
            return AgentToolResult.Json(new { id = processed.Data?["id"]?.ToString(), mapId, left, top, size = built.Size });
        }
    }

    public sealed class UpdateElementTool : IAgentTool
    {
        public static readonly Dictionary<string, int> Layers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["map"] = -100,
            ["grid"] = 0,
            ["token"] = 100,
        };

        public string Name => "update_element";
        public bool ChangesGame => true;
        public string Description =>
            "Changes an element on a map (a token, shape, image or text): position, rotation, size, visibility, layer, " +
            "or its text. Only what you give changes. Use move_element for a plain move. Needs Control on the element.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("elementId", "string", "The element's id (list_elements).", true),
            ("left", "number", "Left (x) position in map pixels.", false),
            ("top", "number", "Top (y) position in map pixels.", false),
            ("angle", "number", "Rotation in degrees.", false),
            ("scale", "number", "Size factor (1 = as built; 2 = twice as big).", false),
            ("text", "string", "New text, for a text element.", false),
            ("visible", "boolean", "Shown on the map.", false),
            ("isPublic", "boolean", "Everyone may see it (false: only who has rights on it).", false),
            ("layer", "string", "\"map\" (background), \"grid\" or \"token\".", false));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "elementId", required: true)!.Value;
            var shape = new JObject();
            foreach (var name in new[] { "left", "top", "angle" })
                if (AgentArgs.Number(args, name) is { } value)
                    shape[name] = value;
            if (AgentArgs.Number(args, "scale") is { } scale)
            {
                if (scale <= 0 || scale > 50)
                    throw new AgentToolException("\"scale\" must be above 0 and at most 50.");
                shape["scaleX"] = scale;
                shape["scaleY"] = scale;
            }
            if (AgentArgs.String(args, "text") is { } text)
                shape["text"] = text;
            if (Has(args, "visible"))
                shape["visible"] = AgentArgs.Bool(args, "visible", true);

            var data = new JObject { ["id"] = id, ["object"] = shape.ToString(Newtonsoft.Json.Formatting.None) };
            if (Has(args, "isPublic"))
                data["isPublic"] = AgentArgs.Bool(args, "isPublic");
            if (AgentArgs.String(args, "layer") is { } layerName)
            {
                if (!Layers.TryGetValue(layerName.Trim(), out var layer))
                    throw new AgentToolException("\"layer\" is \"map\", \"grid\" or \"token\".");
                data["layer"] = layer;
            }
            if (shape.Count == 0 && data.Count == 2)
                throw new AgentToolException("Nothing to change: give at least one of left, top, angle, scale, text, visible, isPublic, layer.");

            await context.RunCommandAsync(WebSocketCommandNames.ElementUpdate, data);
            return AgentToolResult.Ok("Updated.");
        }

        internal static bool Has(JsonElement args, string name) =>
            args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;
    }

    public sealed class DeleteElementTool : IAgentTool
    {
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
            await context.RunCommandAsync(WebSocketCommandNames.ElementRemove, new JObject { ["id"] = id });
            return AgentToolResult.Ok("Removed.");
        }
    }
}
