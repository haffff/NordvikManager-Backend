using NordvikManager.Application.Commands.Properties.GetProperties;
using NordvikManager.Application.DataTransferObjects.Game;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace NordvikManager.Services.Agents
{
    /// <summary>
    /// A game's battle-map layers, for the AI tools: the three built-in ones (map, grid, token) and the
    /// GM's own, kept in the game's "customLayers" property list (an item per layer: name, layerId and
    /// the hidden / gmOnly flags; Application's CustomLayers commands keep it, the frontend's layers.js
    /// and layerVisibility.js read it). The AI reads them and puts elements on them; making, moving and
    /// removing layers stays with the GM's layer menu.
    /// </summary>
    internal static class AgentLayers
    {
        public const string ListPropertyName = "customLayers";

        /// <summary>One layer; Custom for the GM's own.</summary>
        public sealed record Layer(string Name, int Number, bool Custom, string Visibility);

        private static readonly Layer[] BuiltIn =
        {
            new("map", -100, false, "visible"),
            new("grid", 0, false, "visible"),
            new("token", 100, false, "visible"),
        };

        /// <summary>The game's layers from the bottom up.</summary>
        public static async Task<IReadOnlyList<Layer>> ReadAsync(AgentToolContext context)
        {
            var property = (await context.Mediator.Send(new GetPropertiesCommand
            {
                Player = context.Call.Actor,
                ParentID = context.GameId,
                PropertyName = ListPropertyName,
            })).FirstOrDefault(p => p.Name == ListPropertyName);

            var custom = new List<Layer>();
            if (!string.IsNullOrWhiteSpace(property?.Value))
            {
                List<PropertyListItemDTO>? items;
                try { items = JsonConvert.DeserializeObject<List<PropertyListItemDTO>>(property.Value); }
                catch (JsonException) { items = null; }
                foreach (var item in items ?? new List<PropertyListItemDTO>())
                {
                    if (!int.TryParse(item.Fields.GetValueOrDefault("layerId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                        continue;
                    var name = item.Fields.GetValueOrDefault("name");
                    custom.Add(new Layer(string.IsNullOrWhiteSpace(name) ? $"layer {number}" : name.Trim(), number, true, VisibilityOf(item.Fields)));
                }
            }
            return BuiltIn.Concat(custom).OrderBy(l => l.Number).ToList();
        }

        /// <summary>A layer's number from its name (any case) or number, as the model gives it.</summary>
        public static int Resolve(IReadOnlyList<Layer> layers, string text)
        {
            var wanted = text.Trim();
            var named = layers.Where(l => string.Equals(l.Name, wanted, StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count == 1)
                return named[0].Number;
            if (named.Count > 1)
                throw new AgentToolException($"More than one layer is called \"{wanted}\": give its number (list_layers).");
            if (int.TryParse(wanted, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                return number;
            throw new AgentToolException($"There's no layer \"{wanted}\". The game's layers: {string.Join(", ", layers.Select(l => l.Name))}.");
        }

        /// <summary>A layer number's name, or null for one that isn't a layer of the game (e.g. a deleted one).</summary>
        public static string? NameOf(IReadOnlyList<Layer> layers, int number) =>
            layers.FirstOrDefault(l => l.Number == number)?.Name;

        /// <summary>visible, gmOnly or hidden, as the frontend reads the two flags (layerVisibility.js).</summary>
        private static string VisibilityOf(Dictionary<string, string?> fields) =>
            Flag(fields, "hidden") ? "hidden" : Flag(fields, "gmOnly") ? "gmOnly" : "visible";

        private static bool Flag(Dictionary<string, string?> fields, string name) =>
            bool.TryParse(fields.GetValueOrDefault(name), out var value) && value;
    }
}
