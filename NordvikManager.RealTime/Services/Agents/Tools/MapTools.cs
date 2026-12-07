using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Map.GetMap;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    public sealed class ListElementsTool : IAgentTool
    {
        public const int MaxElements = 200;

        public string Name => "list_elements";
        public string Description =>
            "The elements (tokens, shapes, images, text) on a map that you can see: id, kind, position " +
            "(left/top in map pixels), layer (its number and name: list_layers) and their properties (e.g. name, hp). Use the ids with move_element " +
            "and get_properties/set_property.";
        public JsonObject InputSchema => AgentArgs.Schema(("mapId", "string", AgentMaps.MapIdDescription, false));
        public bool ReadOnly => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var mapId = await AgentMaps.ResolveAsync(context, args);
            var map = await context.Mediator.Send(new GetMapCommand { Id = mapId, Player = context.Call.Actor });
            if (map == null)
                throw new AgentToolException("There is no such map, or you can't see it.");

            var elements = (map.Elements ?? Enumerable.Empty<NordvikManager.Application.DataTransferObjects.Game.ElementDTO>()).ToList();
            var layers = await AgentLayers.ReadAsync(context);
            var shown = elements.Take(MaxElements).Select(e =>
            {
                var shape = Parse(e.Object);
                return new
                {
                    id = e.Id,
                    type = shape?["type"]?.ToString(),
                    left = Number(shape?["left"]),
                    top = Number(shape?["top"]),
                    width = Scaled(shape, "width", "scaleX"),
                    height = Scaled(shape, "height", "scaleY"),
                    layer = e.Layer,
                    layerName = e.Layer is int number ? AgentLayers.NameOf(layers, number) : null,
                    text = AgentJson.Clip(shape?["text"]?.ToString(), 200),
                    properties = e.Properties?
                        .Where(p => !p.IsProtected && !string.IsNullOrEmpty(p.Name))
                        .Take(12)
                        .ToDictionary(p => p.Name!, p => AgentJson.Clip(p.Value, 120)),
                };
            }).ToList();

            return AgentToolResult.Json(new
            {
                mapId,
                mapName = map.Name,
                width = map.Width,
                height = map.Height,
                gridSize = map.GridSize,
                count = elements.Count,
                elements = shown,
                note = elements.Count > MaxElements ? $"Only the first {MaxElements} are listed." : null,
            });
        }

        private static JObject? Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;
            try { return JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return null; }
        }

        private static double? Number(JToken? token) =>
            token != null && token.Type is JTokenType.Integer or JTokenType.Float ? Math.Round(token.Value<double>(), 1) : null;

        private static double? Scaled(JObject? shape, string size, string scale)
        {
            var value = Number(shape?[size]);
            return value == null ? null : Math.Round(value.Value * (Number(shape?[scale]) ?? 1), 1);
        }
    }

    public sealed class MoveElementTool : IAgentTool
    {
        public string Name => "move_element";
        public string Description =>
            "Moves an element (e.g. your token) to a position on its map, in map pixels (left/top as list_elements " +
            "gives them; one grid square is the map's gridSize). Everyone sees it move. Needs Control on the element.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("elementId", "string", "The element's id.", true),
            ("left", "number", "New left (x) position.", true),
            ("top", "number", "New top (y) position.", true));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "elementId", required: true)!.Value;
            var left = AgentArgs.Number(args, "left", required: true)!.Value;
            var top = AgentArgs.Number(args, "top", required: true)!.Value;

            // The same minified shape a client's drag sends (and the Move Element action step).
            await context.RunCommandAsync(WebSocketCommandNames.ElementUpdate,
                new JObject { ["id"] = id, ["object"] = JsonConvert.SerializeObject(new { left, top }) },
                message => message.Action = "drag");
            return AgentToolResult.Ok($"Moved to {left}, {top}.");
        }
    }
}
