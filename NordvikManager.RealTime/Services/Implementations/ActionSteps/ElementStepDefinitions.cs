using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Interfaces;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using MediatR;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>
    /// Adds a shape or text to a map, changes, moves or deletes an element. What it does to the game is
    /// IElementService's (shared with the AI's element tools), run as the System player through the
    /// lobby, as a client's change is: everyone sees it and the hooks fire.
    /// </summary>
    public class ElementStepDefinition : IActionStepDefinition
    {
        public const string Step = "Element";
        private const int MapLayer = -100;

        private readonly IElementService elements;

        public ElementStepDefinition(IElementService elements) => this.elements = elements;

        public string Name => "Element";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[] { "draw", "shape", "circle", "wall", "area", "zone", "text on map", "add to map",
            "move", "teleport", "push", "rotate", "resize", "scale", "hide", "show", "recolour", "color", "layer", "token", "remove", "delete" };
        public string Category => StepCategories.Map;
        public string Description => "Adds a circle, rectangle, line, cone, text or picture (an image material, not a token) to a map, saved like one a player drew or dropped (e.g. a wall of fire); " +
            "changes an element (a token, shape, picture or text): position, rotation, size, colour, text, whether it shows, who may see it, its layer; " +
            "moves one, which players see glide; or deletes one. For a shape that only shows for a while, use Show Marker. " +
            "Update and Move fire Element Updated / Element Moved: an action on those hooks that changes the same element will loop.";
        public string? Summary => "{Operation} element[ {Shape} at {At}][ toward {Toward}][ {ElementId}][ to {X}, {Y}][ → {Output}]";
        public Type DataType => typeof(ElementStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<ElementStepData>() ?? new ElementStepData();
            var operation = StepOperation.Parse(Step, data.Operation, "Add", "Update", "Move", "Delete");
            var call = GameCall.AsSystem(mediator, gameLobby);

            switch (operation)
            {
                case "Add":
                {
                    var mapId = await ActiveMap.MapIdAsync(mediator, gameLobby, variables, Step, data.MapId);
                    var grid = await MapShape.GridSizeAsync(mediator, gameLobby, mapId);
                    var kind = data.Shape?.Trim().ToLowerInvariant();
                    var shape = kind == "image"
                        ? await MapShape.ImageAsync(mediator, gameLobby, Step, data.ImageId, data.At, data.Width, data.Height, grid, mapId)
                        : kind == "custom"
                        ? await MapShape.CustomAsync(mediator, gameLobby, Step, data.Object, data.At)
                        : await MapShape.BuildAsync(mediator, gameLobby, variables, Step,
                            new MapShape.Spec(data.Shape, data.At, data.Toward, data.Radius, data.Width, data.Height, data.Angle, data.Color, data.Text), grid);
                    var layer = Given(data.Layer) ? ElementStepHelper.ParseLayer(Step, data.Layer!) : MapLayer;
                    var id = await elements.AddAsync(call, mapId, layer, shape);
                    if (!string.IsNullOrWhiteSpace(data.Output))
                        variables[data.Output] = id;
                    break;
                }
                case "Update":
                {
                    var elementId = ElementStepHelper.ParseGuid(Step, "ElementId", data.ElementId!);
                    var changes = new ElementChanges
                    {
                        Left = Given(data.X) ? ElementStepHelper.ParseNumber(Step, "X", data.X!) : null,
                        Top = Given(data.Y) ? ElementStepHelper.ParseNumber(Step, "Y", data.Y!) : null,
                        Angle = Given(data.Rotation) ? ElementStepHelper.ParseNumber(Step, "Rotation", data.Rotation!) : null,
                        Scale = Given(data.Scale) ? ElementStepHelper.ParseNumber(Step, "Scale", data.Scale!) : null,
                        Fill = Given(data.Color) ? data.Color!.Trim() : null,
                        Text = string.IsNullOrEmpty(data.Text) ? null : data.Text,
                        Visible = Given(data.Visible) ? ElementStepHelper.ParseBool(Step, "Visible", data.Visible!) : null,
                        IsPublic = Given(data.IsPublic) ? ElementStepHelper.ParseBool(Step, "IsPublic", data.IsPublic!) : null,
                        Layer = Given(data.Layer) ? ElementStepHelper.ParseLayer(Step, data.Layer!) : null,
                    };
                    if (changes.IsEmpty)
                        throw new ActionProcessException($"{Step}: nothing to change. Give at least one of X, Y, Rotation, Scale, Color, Text, Visible, IsPublic, Layer.");
                    await elements.UpdateAsync(call, elementId, changes);
                    break;
                }
                case "Move":
                {
                    var elementId = ElementStepHelper.ParseGuid(Step, "ElementId", data.ElementId!);
                    var x = ElementStepHelper.ParseNumber(Step, "X", data.X!);
                    var y = ElementStepHelper.ParseNumber(Step, "Y", data.Y!);
                    await elements.MoveAsync(call, elementId, x, y);
                    break;
                }
                default: // Delete
                {
                    var elementId = ElementStepHelper.ParseGuid(Step, "ElementId", data.ElementId!);
                    await DeleteConfirmation.EnsureAsync(mediator, gameLobby, variables, Step, "an element on the map");
                    await elements.DeleteAsync(call, elementId);
                    break;
                }
            }
        }

        private static bool Given(string? value) => !string.IsNullOrWhiteSpace(value);
    }

    internal static class ElementStepHelper
    {
        /// <summary>The built-in layers by name (the Element step; the AI tools also know the game's own: AgentLayers).</summary>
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
    }
}
