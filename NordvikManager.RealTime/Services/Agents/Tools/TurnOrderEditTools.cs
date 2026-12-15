using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using NordvikManager.Application.Commands.TurnOrder;
using NordvikManager.Services.Interfaces;

namespace NordvikManager.Services.Agents.Tools
{
    internal static class AgentTurnOrder
    {
        public const int MaxEntries = 100;

        public static JsonObject MapSchema(JsonObject schema)
        {
            schema["properties"]!["mapId"] = new JsonObject { ["type"] = "string", ["description"] = AgentMaps.MapIdDescription };
            return schema;
        }

        /// <summary>An optional list of ids.</summary>
        public static List<Guid>? Ids(JsonElement args, string name)
        {
            if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var given) || given.ValueKind == JsonValueKind.Null)
                return null;
            if (given.ValueKind != JsonValueKind.Array)
                throw new AgentToolException($"\"{name}\" must be a list of ids.");
            var ids = new List<Guid>();
            foreach (var item in given.EnumerateArray())
                ids.Add(item.ValueKind == JsonValueKind.String && Guid.TryParse(item.GetString(), out var id)
                    ? id
                    : throw new AgentToolException($"\"{name}\" must hold ids (GUIDs)."));
            if (ids.Count > MaxEntries)
                throw new AgentToolException($"At most {MaxEntries} ids in \"{name}\".");
            return ids;
        }

        public static JsonObject IdList(string description) => new()
        {
            ["type"] = "array",
            ["description"] = description,
            ["items"] = new JsonObject { ["type"] = "string" },
        };
    }

    public sealed class AddToTurnOrderTool : IAgentTool
    {
        private readonly ITurnOrderService turnOrder;

        public AddToTurnOrderTool(ITurnOrderService turnOrder) => this.turnOrder = turnOrder;

        public string Name => "add_to_turn_order";
        public bool ChangesGame => true;
        public string Description =>
            "Adds entries to a map's turn order (initiative): tokens by elementId (list_elements; their name comes along) " +
            "and/or named entries without a token (e.g. \"Lair action\"), with their initiative if known. hidden: only the GM " +
            "sees the entry. Needs the right to edit the order (GMs).";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentTurnOrder.MapSchema(AgentArgs.Schema());
                schema["properties"]!["entries"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "The entries to add.",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["elementId"] = new JsonObject { ["type"] = "string", ["description"] = "A token's id." },
                            ["name"] = new JsonObject { ["type"] = "string", ["description"] = "The name shown (default: the token's)." },
                            ["initiative"] = new JsonObject { ["type"] = "number" },
                            ["hidden"] = new JsonObject { ["type"] = "boolean" },
                        },
                    },
                };
                schema["required"] = new JsonArray("entries");
                return schema;
            }
        }
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("entries", out var given) || given.ValueKind != JsonValueKind.Array)
                throw new AgentToolException("\"entries\" must be a list.");
            var entries = new List<TurnOrderEntryInput>();
            foreach (var item in given.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    throw new AgentToolException("Each entry is an object: {elementId?, name?, initiative?, hidden?}.");
                var elementId = AgentArgs.Guid(item, "elementId");
                var name = AgentArgs.String(item, "name")?.Trim();
                if (elementId == null && string.IsNullOrEmpty(name))
                    throw new AgentToolException("Each entry needs an elementId or a name.");
                entries.Add(new TurnOrderEntryInput
                {
                    ElementId = elementId,
                    Name = string.IsNullOrEmpty(name) ? null : name,
                    Initiative = AgentArgs.Number(item, "initiative"),
                    Hidden = UpdateElementTool.Has(item, "hidden") ? AgentArgs.Bool(item, "hidden") : null,
                });
            }
            if (entries.Count is 0 or > AgentTurnOrder.MaxEntries)
                throw new AgentToolException($"Give 1 to {AgentTurnOrder.MaxEntries} entries.");

            var mapId = await AgentMaps.ResolveAsync(context, args);
            var notice = await turnOrder.ChangeAsync(context.Game, mapId, new TurnOrderCommand { Operation = TurnOrderOperation.Add, Entries = entries });
            return AgentToolResult.Json(new { mapId, added = notice.AddedEntryIds });
        }
    }

    public sealed class SetInitiativeTool : IAgentTool
    {
        private readonly ITurnOrderService turnOrder;

        public SetInitiativeTool(ITurnOrderService turnOrder) => this.turnOrder = turnOrder;

        public string Name => "set_initiative";
        public bool ChangesGame => true;
        public string Description =>
            "Sets the initiative of a turn order entry (by entryId from get_turn_order, or the token's elementId), and " +
            "optionally renames or hides it. sort: re-sort the order afterwards. Needs the right to edit the order.";
        public JsonObject InputSchema => AgentTurnOrder.MapSchema(AgentArgs.Schema(
            ("entryId", "string", "The entry (get_turn_order).", false),
            ("elementId", "string", "Or the token whose entry it is.", false),
            ("initiative", "number", "The initiative.", false),
            ("name", "string", "A new name.", false),
            ("hidden", "boolean", "Only the GM sees it.", false),
            ("sort", "boolean", "Sort the order by initiative afterwards (default true).", false)));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var entryId = AgentArgs.Guid(args, "entryId");
            var elementId = AgentArgs.Guid(args, "elementId");
            if (entryId == null && elementId == null)
                throw new AgentToolException("Give \"entryId\" or \"elementId\".");
            var change = new TurnOrderCommand
            {
                Operation = TurnOrderOperation.Update,
                SortAfter = AgentArgs.Bool(args, "sort", true),
                EntryId = entryId,
                ElementId = entryId == null ? elementId : null,
                Initiative = AgentArgs.Number(args, "initiative"),
                Name = AgentArgs.String(args, "name")?.Trim() is { Length: > 0 } name ? name : null,
                Hidden = UpdateElementTool.Has(args, "hidden") ? AgentArgs.Bool(args, "hidden") : null,
            };
            if (change.Initiative == null && change.Name == null && change.Hidden == null)
                throw new AgentToolException("Nothing to change: give initiative, name or hidden.");

            await turnOrder.ChangeAsync(context.Game, await AgentMaps.ResolveAsync(context, args), change);
            return AgentToolResult.Ok("Updated.");
        }
    }

    public sealed class RemoveFromTurnOrderTool : IAgentTool
    {
        private readonly ITurnOrderService turnOrder;

        public RemoveFromTurnOrderTool(ITurnOrderService turnOrder) => this.turnOrder = turnOrder;

        public string Name => "remove_from_turn_order";
        public bool ChangesGame => true;
        public string Description =>
            "Removes entries from a map's turn order, by entryIds (get_turn_order) and/or the tokens' elementIds. " +
            "Needs the right to edit the order.";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentTurnOrder.MapSchema(AgentArgs.Schema());
                schema["properties"]!["entryIds"] = AgentTurnOrder.IdList("Entries to remove.");
                schema["properties"]!["elementIds"] = AgentTurnOrder.IdList("Tokens whose entries to remove.");
                return schema;
            }
        }
        public bool ReadOnly => false;
        public bool Destructive => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var entryIds = AgentTurnOrder.Ids(args, "entryIds");
            var elementIds = AgentTurnOrder.Ids(args, "elementIds");
            if ((entryIds?.Count ?? 0) + (elementIds?.Count ?? 0) == 0)
                throw new AgentToolException("Give \"entryIds\" or \"elementIds\".");
            await turnOrder.ChangeAsync(context.Game, await AgentMaps.ResolveAsync(context, args),
                new TurnOrderCommand { Operation = TurnOrderOperation.Remove, EntryIds = entryIds, ElementIds = elementIds });
            return AgentToolResult.Ok("Removed.");
        }
    }

    public sealed class SortTurnOrderTool : IAgentTool
    {
        private readonly ITurnOrderService turnOrder;

        public SortTurnOrderTool(ITurnOrderService turnOrder) => this.turnOrder = turnOrder;

        public string Name => "sort_turn_order";
        public bool ChangesGame => true;
        public string Description => "Sorts a map's turn order by initiative, highest first. Needs the right to edit the order.";
        public JsonObject InputSchema => AgentTurnOrder.MapSchema(AgentArgs.Schema());
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var mapId = await AgentMaps.ResolveAsync(context, args);
            await turnOrder.ChangeAsync(context.Game, mapId, new TurnOrderCommand { Operation = TurnOrderOperation.Sort });
            return AgentToolResult.Ok("Sorted.");
        }
    }

    public sealed class ResetTurnOrderTool : IAgentTool
    {
        private readonly ITurnOrderService turnOrder;

        public ResetTurnOrderTool(ITurnOrderService turnOrder) => this.turnOrder = turnOrder;

        public string Name => "reset_turn_order";
        public bool ChangesGame => true;
        public string Description =>
            "Starts a map's turn order over at round 1; clear: true also removes every entry (end of the fight). " +
            "Needs the right to edit the order. Ask first unless the user clearly asked for it.";
        public JsonObject InputSchema => AgentTurnOrder.MapSchema(AgentArgs.Schema(
            ("clear", "boolean", "Also remove every entry.", false)));
        public bool ReadOnly => false;
        public bool Destructive => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var clear = AgentArgs.Bool(args, "clear");
            var mapId = await AgentMaps.ResolveAsync(context, args);
            await turnOrder.ChangeAsync(context.Game, mapId, new TurnOrderCommand { Operation = TurnOrderOperation.Reset, Clear = clear });
            return AgentToolResult.Ok(clear ? "The turn order is cleared." : "The turn order is back at round 1.");
        }
    }
}
