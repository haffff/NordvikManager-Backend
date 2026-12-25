using Newtonsoft.Json.Linq;
using NordvikManager.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>
    /// A step type that was folded into another step: an old "ChangeMap" runs as
    /// "Map" with Operation "Show". The old step's fields keep their names in the new step,
    /// unless <see cref="Rename"/> says otherwise.
    /// </summary>
    public sealed record StepAlias(string Old, string New, IReadOnlyDictionary<string, string> Set, IReadOnlyDictionary<string, string> Rename);

    /// <summary>
    /// Old step types that still work. Actions stay as they were stored (in games' databases and
    /// released addon packages, which nobody can change): each old step is translated as it runs,
    /// by <see cref="Translate(JObject)"/>. The step picker lists only the new steps; the editor
    /// shows an action's old steps in their new form (the catalogue sends this table), so saving
    /// it stores them so. Never remove an entry: old addons and actions live on.
    /// </summary>
    public static class StepAliases
    {
        public static readonly IReadOnlyList<StepAlias> All = new[]
        {
            Alias("ChangeMap", "Map", ("Operation", "Show")),
            Alias("AddElement", "Element", ("Operation", "Add")),
            Alias("UpdateElement", "Element", ("Operation", "Update")) with { Rename = Renames(("Angle", "Rotation")) },
            Alias("MoveElement", "Element", ("Operation", "Move")),
            Alias("DeleteElement", "Element", ("Operation", "Delete")),
            Alias("CreateCard", "Card", ("Operation", "Create")),
            Alias("DeleteCard", "Card", ("Operation", "Delete")),
            Alias("AddToTurnOrder", "TurnOrder", ("Operation", "Add")),
            Alias("RemoveFromTurnOrder", "TurnOrder", ("Operation", "Remove")),
            Alias("SetInitiative", "TurnOrder", ("Operation", "Initiative")),
            Alias("NextTurn", "TurnOrder", ("Operation", "Next")),
            Alias("PreviousTurn", "TurnOrder", ("Operation", "Previous")),
            Alias("SortTurnOrder", "TurnOrder", ("Operation", "Sort")),
            Alias("ResetTurnOrder", "TurnOrder", ("Operation", "Reset")),
            Alias("GetTurnOrder", "TurnOrder", ("Operation", "Get")) with { Rename = Renames(("Output", "Result")) },
            Alias("PlayPlaylist", "Playlist", ("Operation", "Play")),
            Alias("PausePlaylist", "Playlist", ("Operation", "Pause")),
            Alias("StopPlaylist", "Playlist", ("Operation", "Stop")),
            Alias("SetResource", "Material", ("Operation", "Save")),
            Alias("UpdateResource", "Material", ("Operation", "Update")),
            Alias("ReadResource", "Material", ("Operation", "Read")),
            Alias("DeleteResource", "Material", ("Operation", "Delete")),
            Alias("SetProperty", "Property", ("Operation", "Set")),
            Alias("SetProperties", "Property", ("Operation", "SetMany")),
            Alias("GetPropertyValue", "Property", ("Operation", "Get")),
            Alias("DeleteProperty", "Property", ("Operation", "Delete")),
            Alias("AddPropertyListItem", "PropertyList", ("Operation", "Add")),
            Alias("UpdatePropertyListItem", "PropertyList", ("Operation", "Update")),
            Alias("RemovePropertyListItem", "PropertyList", ("Operation", "Remove")),
            Alias("PlaySound", "Sound", ("Operation", "Play")),
            Alias("StopSound", "Sound", ("Operation", "Stop")),
            Alias("RunClientCommand", "ClientCommand", ("Operation", "Run")),
            Alias("FireClientMediator", "ClientCommand", ("Operation", "Event")) with { Rename = Renames(("Payload", "Data")) },
        };

        private static readonly Dictionary<string, StepAlias> ByOld = All.ToDictionary(a => a.Old, StringComparer.Ordinal);

        public static StepAlias? Find(string? type) =>
            type != null && ByOld.TryGetValue(type, out var alias) ? alias : null;

        /// <summary>
        /// A copy of the step ({ "Type", "Data", ... }) as its new step, or the step itself when its
        /// type is no old one. Only the step's own data changes: blocks inside it (an If's Then) are
        /// translated when they run.
        /// </summary>
        public static JObject Translate(JObject step)
        {
            var alias = Find(step[WebSocketsTypeKey]?.ToString());
            if (alias == null)
                return step;
            var copy = (JObject)step.DeepClone();
            copy[WebSocketsTypeKey] = alias.New;
            copy[DataKey(copy)] = TranslateData(alias, copy[DataKey(copy)] as JObject);
            return copy;
        }

        /// <summary>An old step's data for the new step (a copy); for game.step("ChangeMap", ...) in scripts.</summary>
        public static JObject TranslateData(StepAlias alias, JObject? data)
        {
            var result = data != null ? (JObject)data.DeepClone() : new JObject();
            foreach (var (from, to) in alias.Rename)
            {
                var property = result.Property(from, StringComparison.OrdinalIgnoreCase);
                if (property == null)
                    continue;
                property.Remove();
                result[to] = property.Value;
            }
            foreach (var (field, value) in alias.Set)
            {
                result.Property(field, StringComparison.OrdinalIgnoreCase)?.Remove();
                result[field] = value;
            }
            return result;
        }

        /// <summary>
        /// Rewrites every old step in an action's steps (at any depth: blocks hold steps) to its new
        /// form, in place; how many were rewritten. For actions being saved, never for running ones.
        /// </summary>
        public static int Upgrade(JToken? content)
        {
            var count = 0;
            switch (content)
            {
                case JArray array:
                    for (var i = 0; i < array.Count; i++)
                    {
                        if (array[i] is JObject step && IsStep(step) && Find(step[WebSocketsTypeKey]!.ToString()) != null)
                        {
                            array[i] = Translate(step);
                            count++;
                        }
                        count += Upgrade(array[i]);
                    }
                    break;
                case JObject obj:
                    foreach (var property in obj.Properties().ToList())
                        if (property.Value is JContainer)
                            count += Upgrade(property.Value);
                    break;
            }
            return count;
        }

        public static StepAliasResponse[] Describe() => All.Select(a => new StepAliasResponse
        {
            Old = a.Old,
            New = a.New,
            Set = a.Set.Select(x => new StepAliasField { Field = x.Key, Value = x.Value }).ToArray(),
            Rename = a.Rename.Select(x => new StepAliasRename { From = x.Key, To = x.Value }).ToArray(),
        }).ToArray();

        private const string WebSocketsTypeKey = NordvikManager.WebSockets.Core.WebSocketCommandNames.StepTypeKey;

        private static bool IsStep(JObject obj) =>
            obj[WebSocketsTypeKey]?.Type == JTokenType.String && obj.Property("Data", StringComparison.OrdinalIgnoreCase) != null;

        private static string DataKey(JObject step) =>
            step.Property("Data", StringComparison.OrdinalIgnoreCase)?.Name ?? "Data";

        private static StepAlias Alias(string old, string @new, params (string Field, string Value)[] set) =>
            new(old, @new, set.ToDictionary(x => x.Field, x => x.Value), new Dictionary<string, string>());

        private static IReadOnlyDictionary<string, string> Renames(params (string From, string To)[] renames) =>
            renames.ToDictionary(x => x.From, x => x.To);
    }
}
