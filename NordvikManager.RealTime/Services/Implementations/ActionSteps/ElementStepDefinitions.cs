using NordvikManager.Application.Commands.BattleMap;
using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using MediatR;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    // Server-side map/element steps. Each goes through GameLobby.HandleCommand as the system
    // player — the same path a client uses — so permissions, persistence, broadcasts and
    // hooks behave exactly as for a manual change, and no connected client is required.

    public class MoveElementStepDefinition : IActionStepDefinition
    {
        public string Name => "Move Element";
        public string Value => "MoveElement";
        public IReadOnlyList<string> Keywords => new[] { "move", "teleport", "push", "token" };
        public string Category => "Map";
        public string Description => "Moves an element (e.g. a token) to a new position; clients animate it like a drag. " +
            "Also fires Element Updated / Element Moved hooks — an action on those hooks that moves the same element will loop.";
        public string? Summary => "Move {ElementId} to {X}, {Y}";
        public Type DataType => typeof(MoveElementStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<MoveElementStepData>();
            var elementId = ElementStepHelper.ParseGuid("MoveElement", "ElementId", stepData.ElementId);
            var x = ElementStepHelper.ParseNumber("MoveElement", "X", stepData.X);
            var y = ElementStepHelper.ParseNumber("MoveElement", "Y", stepData.Y);

            // Same minified shape the client sends for a drag (DTOConverter.ConvertToDTOMinified).
            await ElementStepHelper.SendAsync(gameLobby, new WebSocketCommand
            {
                Command = WebSocketCommandNames.ElementUpdate,
                Action = "drag",
                Data = new JObject
                {
                    ["id"] = elementId,
                    ["object"] = JsonConvert.SerializeObject(new { left = x, top = y }),
                },
            }, "MoveElement");
        }
    }

    public class UpdateElementStepDefinition : IActionStepDefinition
    {
        private const string Step = "UpdateElement";

        public string Name => "Update Element";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[] { "rotate", "resize", "scale", "hide", "show", "recolour", "color", "text", "layer", "token", "change element" };
        public string Category => "Map";
        public string Description => "Changes an element (a token, shape, picture or text): position, rotation, size, colour, text, " +
            "whether it shows, who may see it, its layer. Only the fields given change. For a plain move players see " +
            "glide, use Move Element. Also fires Element Updated — an action on that hook that updates the same element will loop.";
        public string? Summary => "Update {ElementId}";
        public Type DataType => typeof(UpdateElementStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<UpdateElementStepData>()!;
            var elementId = ElementStepHelper.ParseGuid(Step, "ElementId", data.ElementId);

            // Only the keys given: the server merges them into the element (as the update_element tool sends).
            var shape = new JObject();
            if (Given(data.X)) shape["left"] = ElementStepHelper.ParseNumber(Step, "X", data.X!);
            if (Given(data.Y)) shape["top"] = ElementStepHelper.ParseNumber(Step, "Y", data.Y!);
            if (Given(data.Angle)) shape["angle"] = ElementStepHelper.ParseNumber(Step, "Angle", data.Angle!);
            if (Given(data.Scale))
            {
                var scale = ElementStepHelper.ParseNumber(Step, "Scale", data.Scale!);
                if (scale <= 0 || scale > 50)
                    throw new ActionProcessException($"{Step}: 'Scale' must be above 0 and at most 50 (was {data.Scale}).");
                shape["scaleX"] = scale;
                shape["scaleY"] = scale;
            }
            if (Given(data.Color)) shape["fill"] = data.Color!.Trim();
            if (data.Text != null && data.Text.Length > 0) shape["text"] = data.Text;
            if (Given(data.Visible)) shape["visible"] = ElementStepHelper.ParseBool(Step, "Visible", data.Visible!);

            var command = new JObject { ["id"] = elementId, ["object"] = shape.ToString(Formatting.None) };
            if (Given(data.IsPublic)) command["isPublic"] = ElementStepHelper.ParseBool(Step, "IsPublic", data.IsPublic!);
            if (Given(data.Layer)) command["layer"] = ElementStepHelper.ParseLayer(Step, data.Layer!);

            if (shape.Count == 0 && command.Count == 2)
                throw new ActionProcessException($"{Step}: nothing to change. Give at least one of X, Y, Angle, Scale, Color, Text, Visible, IsPublic, Layer.");

            await ElementStepHelper.SendAsync(gameLobby, new WebSocketCommand
            {
                Command = WebSocketCommandNames.ElementUpdate,
                Data = command,
            }, Step);
        }

        private static bool Given(string? value) => !string.IsNullOrWhiteSpace(value);
    }

    public class DeleteElementStepDefinition : IActionStepDefinition
    {
        public string Name => "Delete Element";
        public string Value => "DeleteElement";
        public IReadOnlyList<string> Keywords => new[] { "remove", "token", "element" };
        public string Category => "Map";
        public string Description => "Removes an element (e.g. a token) from its map.";
        public string? Summary => "Delete element {ElementId}";
        public Type DataType => typeof(DeleteElementStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<DeleteElementStepData>();
            var elementId = ElementStepHelper.ParseGuid("DeleteElement", "ElementId", stepData.ElementId);

            await ElementStepHelper.SendAsync(gameLobby, new WebSocketCommand
            {
                Command = WebSocketCommandNames.ElementRemove,
                Data = new JObject { ["id"] = elementId },
            }, "DeleteElement");
        }
    }

    public class ChangeMapStepDefinition : IActionStepDefinition
    {
        public string Name => "Change Map";
        public string Value => "ChangeMap";
        public IReadOnlyList<string> Keywords => new[] { "switch map", "scene", "show map" };
        public string Category => "Map";
        public string Description => "Switches a battle map view to another map for everyone in the game.";
        public string? Summary => "Show map {MapId}[ in {BattleMapId}]";
        public Type DataType => typeof(ChangeMapStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<ChangeMapStepData>();
            var mapId = ElementStepHelper.ParseGuid("ChangeMap", "MapId", stepData.MapId);

            var battleMapId = (await ActiveMap.BattleMapAsync(mediator, gameLobby, variables, stepData.BattleMapId))?.Id
                ?? throw new ActionProcessException("ChangeMap: the game has no battle map view to show the map in.");

            // Same shape as the client's CommandFactory map_change command.
            await ElementStepHelper.SendAsync(gameLobby, new WebSocketCommand
            {
                Command = WebSocketCommandNames.MapChange,
                Data = new JObject { ["id"] = battleMapId, ["mapId"] = mapId },
            }, "ChangeMap");
        }
    }

    internal static class ElementStepHelper
    {
        /// <summary>The built-in layers by name (the Update Element step; the AI tools also know the game's own: AgentLayers).</summary>
        public static readonly IReadOnlyDictionary<string, int> Layers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["map"] = -100,
            ["grid"] = 0,
            ["token"] = 100,
        };

        /// <summary>A layer by name (map, grid, token) or number.</summary>
        public static int ParseLayer(string step, string value)
        {
            if (Layers.TryGetValue(value.Trim(), out var layer))
                return layer;
            if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                return number;
            throw new ActionProcessException($"{step}: 'Layer' value '{value}' is not map, grid, token or a layer number.");
        }

        /// <summary>true or false, any case ("True" is how a script's boolean arrives).</summary>
        public static bool ParseBool(string step, string argument, string value)
        {
            if (bool.TryParse(value.Trim(), out var result))
                return result;
            throw new ActionProcessException($"{step}: '{argument}' value '{value}' is not true or false.");
        }

        public static Guid ParseGuid(string step, string argument, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ActionProcessException($"{step}: '{argument}' is required.");
            if (!Guid.TryParse(value.Trim(), out var guid))
                throw new ActionProcessException($"{step}: '{argument}' value '{value}' is not a valid GUID.");
            return guid;
        }

        public static double ParseNumber(string step, string argument, string value)
        {
            if (!double.TryParse(value?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                throw new ActionProcessException($"{step}: '{argument}' value '{value}' is not a number.");
            return number;
        }

        /// <summary>
        /// Runs the command through the lobby as the system player and surfaces a failure as a
        /// step error. Handlers set Result to "Ok" or a CommandResponse name; when a handler
        /// throws, the lobby logs it and answers with a separate error command, leaving this
        /// command's Result unset.
        /// </summary>
        public static async Task SendAsync(GameLobby gameLobby, WebSocketCommand command, string step)
        {
            await gameLobby.HandleCommand(gameLobby.SystemPlayer, command);

            var result = command.Result?.ToString();
            if (result == WebSocketCommandNames.ResultOk || result == nameof(CommandResponse.NoChange))
                return;

            throw new ActionProcessException(result == null
                ? $"{step}: the change failed — see the game event log for details."
                : $"{step}: the server rejected the change ({result}).");
        }
    }
}
