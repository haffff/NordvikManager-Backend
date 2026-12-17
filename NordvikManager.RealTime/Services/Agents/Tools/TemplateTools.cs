using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Card.GetCard;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Application.Commands.Card.GetAllCards;
using NordvikManager.Application.Commands.Resources;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Services;
using NordvikManager.WebSockets.Core;
using NordvikManager.Services.Interfaces;

namespace NordvikManager.Services.Agents.Tools
{
    // Card templates for AIs: making, changing and deleting them as the Templates panel does
    // (template_* commands), and switching a card to a template or updating it from its own,
    // as the card's Template tab does.

    internal static class AgentTemplates
    {
        /// <summary>The template with that id, among those the actor sees, or an error.</summary>
        public static async Task<CardDto> RequireAsync(AgentToolContext context, Guid id)
        {
            var (_, templates) = await context.Mediator.Send(new GetAllCardsCommand
            {
                GameId = context.GameId,
                Player = context.Call.Actor,
                Templates = true,
                Flat = true,
            });
            return templates?.FirstOrDefault(t => t.Id == id)
                ?? throw new AgentToolException("There is no such template, or you can't see it (list_templates).");
        }

        /// <summary>The template or card as it is now, to merge a change into (the update commands replace it whole).</summary>
        public static async Task<CardDto> CurrentAsync(AgentToolContext context, Guid id)
        {
            var card = await context.Mediator.Send(new GetCardCommand { Id = id, GameID = context.GameId, Player = context.Call.Actor })
                ?? throw new AgentToolException("There is no such card, or you can't see it.");
            card.Properties = null!;
            return card;
        }

        /// <summary>A material by id or key ("page" arguments): its id.</summary>
        public static async Task<Guid> MaterialIdAsync(AgentToolContext context, string text)
        {
            var (_, resources) = await context.Mediator.Send(new GetResourcesCommand { GameId = context.GameId, Player = context.Call.Actor });
            var byId = Guid.TryParse(text, out var id);
            return resources?.FirstOrDefault(r => byId ? r.Id == id : r.Key == text)?.Id
                ?? throw new AgentToolException($"No material \"{AgentJson.Clip(text, 100)}\" that you can see (list_materials).");
        }

        public static JObject Camel(CardDto card) => JObject.FromObject(card, PropertyListStepHelper.CamelSerializer);
    }

    public sealed class CreateTemplateTool : IAgentTool
    {
        private readonly IPropertyService properties;

        public CreateTemplateTool(IPropertyService properties) => this.properties = properties;

        public string Name => "create_template";
        public bool RunsGameOnly => true;
        public bool ChangesGame => true;
        public string Description =>
            "Makes a card template (a character sheet, monster, item... cards are made from, with create_card). Its " +
            "properties are the values new cards start with, e.g. {\"hp\": \"10\", \"ac\": \"12\"}; page is the HTML " +
            "material that shows it (write_material, or an addon's). Needs Edit on the game. Returns its id.";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentArgs.Schema(
                    ("name", "string", "The template's name.", true),
                    ("description", "string", "What it's for.", false),
                    ("page", "string", "The HTML material (id or key) that shows cards made from it.", false),
                    (AgentFolders.ArgName, "string", "A Templates folder to put it in (a path that exists).", false));
                schema["properties"]!["properties"] = new JsonObject
                {
                    ["type"] = "object",
                    ["description"] = "Its properties (new cards' starting values), as text values.",
                    ["additionalProperties"] = new JsonObject { ["type"] = "string" },
                };
                return schema;
            }
        }
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var name = AgentArgs.RequiredString(args, "name").Trim();
            if (name.Length == 0 || name.Length > 200)
                throw new AgentToolException("\"name\" is 1-200 characters.");
            var properties = AgentCards.TextObject(args, "properties", CreateCardTool.MaxProperties);
            var page = AgentArgs.String(args, "page")?.Trim();
            Guid? pageId = string.IsNullOrEmpty(page) ? null : await AgentTemplates.MaterialIdAsync(context, page);
            var folderArg = AgentArgs.String(args, AgentFolders.ArgName)?.Trim();
            var folder = string.IsNullOrEmpty(folderArg)
                ? null
                : (await AgentFolders.LoadAsync(context, TreeEntryTypes.CardTemplate)).RequireFolder(folderArg);

            var data = new JObject
            {
                ["name"] = name,
                ["description"] = AgentArgs.String(args, "description") ?? "",
                ["mainResource"] = pageId?.ToString(),
                ["treeParentId"] = folder?.Id?.ToString(),
            };
            var processed = await context.RunCommandAsync(WebSocketCommandNames.TemplateAdd, data);
            var id = Guid.Parse(processed.Data!["id"]!.ToString());

            var failed = new List<string>();
            foreach (var (key, value) in properties)
            {
                try { await AgentProperties.SetAsync(context, this.properties, id, key, value); }
                catch (Exception e) when (e is AgentToolException or GameRefusedException) { failed.Add($"{key}: {e.Message}"); }
            }
            return AgentToolResult.Json(new { id, name, failed = failed.Count > 0 ? failed : null });
        }
    }

    public sealed class UpdateTemplateTool : IAgentTool
    {
        public string Name => "update_template";
        public bool ChangesGame => true;
        public string Description =>
            "Renames a card template, changes its description or its page (HTML material). Only what you give changes; " +
            "set its starting values with set_property on the template's id. Cards made from it change only when " +
            "updated from it (apply_template). Needs Edit on it.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("templateId", "string", "The template's id (list_templates).", true),
            ("name", "string", "New name.", false),
            ("description", "string", "New description.", false),
            ("page", "string", "Its HTML material (id or key); \"\" for none.", false));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "templateId", required: true)!.Value;
            var name = AgentArgs.String(args, "name")?.Trim();
            var description = AgentArgs.String(args, "description");
            var page = AgentArgs.String(args, "page")?.Trim();
            if (string.IsNullOrEmpty(name) && description == null && page == null)
                throw new AgentToolException("Nothing to change: give \"name\", \"description\" or \"page\".");
            await AgentTemplates.RequireAsync(context, id);

            var template = await AgentTemplates.CurrentAsync(context, id);
            if (!string.IsNullOrEmpty(name)) template.Name = name;
            if (description != null) template.Description = description;
            if (page != null) template.MainResource = page.Length == 0 ? null : await AgentTemplates.MaterialIdAsync(context, page);

            await context.RunCommandAsync(WebSocketCommandNames.TemplateUpdate, AgentTemplates.Camel(template));
            return AgentToolResult.Ok("Updated.");
        }
    }

    public sealed class DeleteTemplateTool : IAgentTool
    {
        public string Name => "delete_template";
        public bool ChangesGame => true;
        public bool Destructive => true;
        public string Description =>
            "Deletes a card template for everyone. Cards made from it stay, but can't be updated from it any more. " +
            "Needs Remove on it. Ask first unless the user clearly asked for it.";
        public JsonObject InputSchema => AgentArgs.Schema(("templateId", "string", "The template's id (list_templates).", true));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "templateId", required: true)!.Value;
            var template = await AgentTemplates.RequireAsync(context, id);
            await context.RunCommandAsync(WebSocketCommandNames.TemplateDelete, new JValue(id.ToString()));
            return AgentToolResult.Ok($"Deleted the template \"{template.Name}\".");
        }
    }

    public sealed class ApplyTemplateTool : IAgentTool
    {
        private readonly IPropertyService properties;

        public ApplyTemplateTool(IPropertyService properties) => this.properties = properties;

        public string Name => "apply_template";
        public bool ChangesGame => true;
        public string Description =>
            "Switches a card to another template, or (without templateId) updates it from its own: it takes the " +
            "template's page and token, as the card's Template tab does. The card's own values stay. Needs Edit on the card.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("cardId", "string", "The card's id (list_cards).", true),
            ("templateId", "string", "The template to switch it to (list_templates); leave out to update it from its own.", false));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var cardId = AgentArgs.Guid(args, "cardId", required: true)!.Value;
            var card = await AgentTemplates.CurrentAsync(context, cardId);
            var templateId = AgentArgs.Guid(args, "templateId");
            var switching = templateId != null;
            if (templateId == null)
            {
                var own = await properties.FindAsync(context.Game, cardId, "template_id");
                templateId = Guid.TryParse(own?.Value, out var linked) ? linked
                    : throw new AgentToolException("That card isn't linked to a template: give \"templateId\".");
            }
            var template = await AgentTemplates.RequireAsync(context, templateId.Value);
            var full = await AgentTemplates.CurrentAsync(context, templateId.Value);

            if (switching)
            {
                await AgentProperties.SetAsync(context, properties, cardId, "template_id", templateId.Value.ToString());
                await AgentProperties.SetAsync(context, properties, cardId, "template_key", template.Key ?? "");
            }
            if ((await properties.FindAsync(context.Game, templateId.Value, "token"))?.Value is { Length: > 0 } token)
                await AgentProperties.SetAsync(context, properties, cardId, "token", token);

            card.MainResource = full.MainResource;
            card.AdditionalResources = full.AdditionalResources ?? new List<Guid>();
            await context.RunCommandAsync(WebSocketCommandNames.CardUpdate, AgentTemplates.Camel(card));
            return AgentToolResult.Ok(switching
                ? $"\"{card.Name}\" now uses the template \"{template.Name}\"."
                : $"\"{card.Name}\" is updated from \"{template.Name}\".");
        }
    }
}
