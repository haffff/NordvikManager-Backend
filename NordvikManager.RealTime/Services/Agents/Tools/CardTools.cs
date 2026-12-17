using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Card.GetCard;
using NordvikManager.Application.Commands.Card.GetAllCards;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Interfaces;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    public sealed class ListTemplatesTool : IAgentTool
    {
        public string Name => "list_templates";
        public string Description =>
            "The card templates you can see (character sheet, monster, item, note...): make cards from them with create_card. " +
            "Each says the folder it's in (as in the Templates panel); folder narrows the list to one.";
        public JsonObject InputSchema => AgentArgs.Schema(
            (AgentFolders.ArgName, "string", AgentFolders.ArgHelp, false));
        public bool ReadOnly => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var (response, templates) = await context.Mediator.Send(new GetAllCardsCommand
            {
                GameId = context.GameId,
                Player = context.Call.Actor,
                Templates = true,
                Flat = true,
            });
            if (response != CommandResponse.Ok || templates == null)
                throw new AgentToolException("The templates can't be listed now.");
            var folders = await AgentFolders.LoadAsync(context, NordvikManager.Application.Services.TreeEntryTypes.CardTemplate);
            var inFolder = folders.Filter(args);
            return AgentToolResult.Json(templates.Where(t => inFolder(t.Id)).Select(t => new
            {
                id = t.Id,
                name = t.Name,
                key = string.IsNullOrEmpty(t.Key) ? null : t.Key,
                folder = folders.Of(t.Id),
                description = AgentJson.Clip(t.Description, 200),
            }));
        }
    }

    public sealed class ListCardsTool : IAgentTool
    {
        public const int MaxListed = 200;

        public string Name => "list_cards";
        public string Description =>
            "The cards you can see (characters, monsters, items, notes...; not templates, see list_templates), as in the " +
            "Cards panel: each with its id, name, template and the folder it's in. The answer lists every folder: folder " +
            "narrows it to one. Read a card's values (its owner too: player_owner) with get_properties.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("search", "string", "Only cards whose name contains this (case ignored).", false),
            (AgentFolders.ArgName, "string", AgentFolders.ArgHelp, false),
            ("limit", "integer", $"How many to list (1-{MaxListed}, default 50).", false));
        public bool ReadOnly => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var search = AgentArgs.String(args, "search")?.Trim();
            var limit = AgentArgs.Int(args, "limit", 50, 1, MaxListed);

            var (response, cards) = await context.Mediator.Send(new GetAllCardsCommand
            {
                GameId = context.GameId,
                Player = context.Call.Actor,
                Flat = true,
            });
            if (response != CommandResponse.Ok || cards == null)
                throw new AgentToolException("The cards can't be listed now.");
            var folders = await AgentFolders.LoadAsync(context, NordvikManager.Application.Services.TreeEntryTypes.Card);
            var inFolder = folders.Filter(args);

            var matching = cards
                .Where(c => inFolder(c.Id))
                .Where(c => string.IsNullOrEmpty(search) || (c.Name?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
                .OrderBy(c => folders.Of(c.Id) ?? "", StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return AgentToolResult.Json(new
            {
                total = matching.Count,
                cards = matching.Take(limit).Select(c => new
                {
                    id = c.Id,
                    name = c.Name,
                    folder = folders.Of(c.Id),
                    templateId = c.TemplateId,
                }),
                folders = folders.Folders,
            });
        }
    }

    public sealed class CreateCardTool : IAgentTool
    {
        private readonly ICardService cards;
        private readonly IPropertyService properties;

        public CreateCardTool(ICardService cards, IPropertyService properties)
        {
            this.cards = cards;
            this.properties = properties;
        }

        public const int MaxProperties = 50;

        public string Name => "create_card";
        public bool ChangesGame => true;
        public string Description =>
            "Makes a card (a character sheet, monster, item, note...), usually from a template (list_templates), and sets " +
            "its properties, e.g. {\"hp\": \"12\"}. Give ownerPlayerId to make it a player's own (they can see and edit it). " +
            "Needs Edit on the game; a player may make a card from a template the GM shared with them. Returns its id.";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentArgs.Schema(
                    ("name", "string", "The card's name.", true),
                    ("templateId", "string", "The template to copy (list_templates).", false),
                    ("ownerPlayerId", "string", "The player it belongs to (get_game_overview).", false));
                schema["properties"]!["properties"] = new JsonObject
                {
                    ["type"] = "object",
                    ["description"] = "Properties to set on it, as text values.",
                    ["additionalProperties"] = new JsonObject { ["type"] = "string" },
                };
                return schema;
            }
        }
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var name = AgentArgs.RequiredString(args, "name").Trim();
            if (name.Length > 200)
                throw new AgentToolException("\"name\" is at most 200 characters.");
            var templateId = AgentArgs.Guid(args, "templateId");
            var owner = AgentArgs.Guid(args, "ownerPlayerId");
            var properties = AgentCards.TextObject(args, "properties", MaxProperties);

            var id = await cards.CreateAsync(context.Game, new NewCard { Name = name, TemplateId = templateId, Owner = owner });

            var failed = new List<string>();
            foreach (var (key, value) in properties)
            {
                try { await AgentProperties.SetAsync(context, this.properties, id, key, value); }
                catch (Exception e) when (e is AgentToolException or GameRefusedException) { failed.Add($"{key}: {e.Message}"); }
            }
            return AgentToolResult.Json(new { id, name, failed = failed.Count > 0 ? failed : null });
        }
    }

    public sealed class UpdateCardTool : IAgentTool
    {
        public string Name => "update_card";
        public bool ChangesGame => true;
        public string Description =>
            "Renames a card or changes its description. Only what you give changes; set its values with set_property. " +
            "Needs Edit on the card.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("cardId", "string", "The card's id.", true),
            ("name", "string", "New name.", false),
            ("description", "string", "New description.", false));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "cardId", required: true)!.Value;
            var name = AgentArgs.String(args, "name")?.Trim();
            var description = AgentArgs.String(args, "description");
            if (string.IsNullOrEmpty(name) && description == null)
                throw new AgentToolException("Nothing to change: give \"name\" or \"description\".");

            // card_update replaces the whole card: start from what it is now.
            var card = await context.Mediator.Send(new GetCardCommand { Id = id, GameID = context.GameId, Player = context.Call.Actor })
                ?? throw new AgentToolException("There is no such card, or you can't see it.");
            if (!string.IsNullOrEmpty(name)) card.Name = name;
            if (description != null) card.Description = description;
            card.Properties = null!;

            await context.RunCommandAsync(WebSocketCommandNames.CardUpdate, JObject.FromObject(card, PropertyListStepHelper.CamelSerializer));
            return AgentToolResult.Ok("Updated.");
        }
    }

    public sealed class DeleteCardTool : IAgentTool
    {
        private readonly ICardService cards;

        public DeleteCardTool(ICardService cards) => this.cards = cards;

        public string Name => "delete_card";
        public bool ChangesGame => true;
        public string Description =>
            "Deletes a card (a character sheet, item, note...) with its properties, for everyone. Needs Remove on the card. " +
            "Ask first unless the user clearly asked for it.";
        public JsonObject InputSchema => AgentArgs.Schema(("cardId", "string", "The card's id.", true));
        public bool ReadOnly => false;
        public bool Destructive => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "cardId", required: true)!.Value;
            await cards.DeleteAsync(context.Game, id);
            return AgentToolResult.Ok("Deleted.");
        }
    }

    public sealed class DeletePropertyTool : IAgentTool
    {
        private readonly IPropertyService properties;

        public DeletePropertyTool(IPropertyService properties) => this.properties = properties;

        public string Name => "delete_property";
        public bool ChangesGame => true;
        public string Description =>
            "Removes a property from an entity (an element, a card, a map, or \"game\"). Needs Edit on the entity. " +
            "Ask first unless the user clearly asked for it.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("parentId", "string", "The entity's id, or \"game\".", true),
            ("name", "string", "The property's name.", true));
        public bool ReadOnly => false;
        public bool Destructive => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var parentId = AgentProperties.Parent(context, args);
            var name = AgentArgs.RequiredString(args, "name").Trim();
            AgentProperties.RefuseSwitch(context, parentId, name);
            var existing = await properties.FindAsync(context.Game, parentId, name)
                ?? throw new AgentToolException($"There is no property \"{name}\" there (or you can't see it).");
            if (existing.IsProtected)
                throw new AgentToolException($"\"{name}\" is protected: only the game's actions change it.");
            await properties.RemoveAsync(context.Game, existing.Id!.Value);
            return AgentToolResult.Ok($"{name} removed.");
        }
    }

    internal static class AgentCards
    {
        /// <summary>An optional object of text values (numbers and booleans become text).</summary>
        public static List<(string Name, string Value)> TextObject(JsonElement args, string name, int max)
        {
            var list = new List<(string, string)>();
            if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var given) || given.ValueKind == JsonValueKind.Null)
                return list;
            if (given.ValueKind != JsonValueKind.Object)
                throw new AgentToolException($"\"{name}\" must be an object of text values.");
            foreach (var item in given.EnumerateObject())
            {
                if (string.IsNullOrWhiteSpace(item.Name))
                    throw new AgentToolException($"\"{name}\" has an empty name.");
                var value = item.Value.ValueKind switch
                {
                    JsonValueKind.String => item.Value.GetString()!,
                    JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => item.Value.GetRawText(),
                    _ => throw new AgentToolException($"\"{name}.{item.Name}\" must be text."),
                };
                list.Add((item.Name.Trim(), value));
            }
            if (list.Count > max)
                throw new AgentToolException($"At most {max} entries in \"{name}\".");
            return list;
        }
    }
}
