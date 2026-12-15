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
    // Element steps: what they do to the game is IElementService's (shared with the AI's element
    // tools), run as the System player through the lobby, as a client's change is.

    public class MoveElementStepDefinition : IActionStepDefinition
    {
        private readonly IElementService elements;

        public MoveElementStepDefinition(IElementService elements) => this.elements = elements;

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

            await elements.MoveAsync(GameCall.AsSystem(mediator, gameLobby), elementId, x, y);
        }
    }

    public class UpdateElementStepDefinition : IActionStepDefinition
    {
        private const string Step = "UpdateElement";

        private readonly IElementService elements;

        public UpdateElementStepDefinition(IElementService elements) => this.elements = elements;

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

            var changes = new ElementChanges
            {
                Left = Given(data.X) ? ElementStepHelper.ParseNumber(Step, "X", data.X!) : null,
                Top = Given(data.Y) ? ElementStepHelper.ParseNumber(Step, "Y", data.Y!) : null,
                Angle = Given(data.Angle) ? ElementStepHelper.ParseNumber(Step, "Angle", data.Angle!) : null,
                Scale = Given(data.Scale) ? ElementStepHelper.ParseNumber(Step, "Scale", data.Scale!) : null,
                Fill = Given(data.Color) ? data.Color!.Trim() : null,
                Text = string.IsNullOrEmpty(data.Text) ? null : data.Text,
                Visible = Given(data.Visible) ? ElementStepHelper.ParseBool(Step, "Visible", data.Visible!) : null,
                IsPublic = Given(data.IsPublic) ? ElementStepHelper.ParseBool(Step, "IsPublic", data.IsPublic!) : null,
                Layer = Given(data.Layer) ? ElementStepHelper.ParseLayer(Step, data.Layer!) : null,
            };
            if (changes.IsEmpty)
                throw new ActionProcessException($"{Step}: nothing to change. Give at least one of X, Y, Angle, Scale, Color, Text, Visible, IsPublic, Layer.");

            await elements.UpdateAsync(GameCall.AsSystem(mediator, gameLobby), elementId, changes);
        }

        private static bool Given(string? value) => !string.IsNullOrWhiteSpace(value);
    }

    public class DeleteElementStepDefinition : IActionStepDefinition
    {
        public string Name => "Delete Element";
        public string Value => "DeleteElement";

        private readonly IElementService elements;

        public DeleteElementStepDefinition(IElementService elements) => this.elements = elements;
        public IReadOnlyList<string> Keywords => new[] { "remove", "token", "element" };
        public string Category => "Map";
        public string Description => "Removes an element (e.g. a token) from its map.";
        public string? Summary => "Delete element {ElementId}";
        public Type DataType => typeof(DeleteElementStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<DeleteElementStepData>();
            var elementId = ElementStepHelper.ParseGuid("DeleteElement", "ElementId", stepData.ElementId);

            await elements.DeleteAsync(GameCall.AsSystem(mediator, gameLobby), elementId);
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
    }
}
