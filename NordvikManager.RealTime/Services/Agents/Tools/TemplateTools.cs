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
    // Card templates for AIs: making, changing and deleting them as the Templates panel does,
    // and switching a card to a template or updating it from its own, as the card's Template tab
    // does. What changes is ITemplateService's (shared with the Template step).

    public sealed class CreateTemplateTool : IAgentTool
    {
        private readonly IPropertyService properties;
        private readonly ITemplateService templates;

        public CreateTemplateTool(IPropertyService properties, ITemplateService templates)
        {
            this.properties = properties;
            this.templates = templates;
        }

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
            Guid? pageId = string.IsNullOrEmpty(page) ? null : await MaterialIdAsync(templates, context, page);
            var folderArg = AgentArgs.String(args, AgentFolders.ArgName)?.Trim();
            // The folder must exist (list_templates shows them), unlike the step's, which is made.
            if (!string.IsNullOrEmpty(folderArg))
                (await AgentFolders.LoadAsync(context, TreeEntryTypes.CardTemplate)).RequireFolder(folderArg);

            var id = await templates.CreateAsync(context.Game, new NewTemplate
            {
                Name = name,
                Description = AgentArgs.String(args, "description") ?? "",
                PageId = pageId,
                Folder = folderArg,
            });

            var failed = new List<string>();
            foreach (var (key, value) in properties)
            {
                try { await AgentProperties.SetAsync(context, this.properties, id, key, value); }
                catch (Exception e) when (e is AgentToolException or GameRefusedException) { failed.Add($"{key}: {e.Message}"); }
            }
            return AgentToolResult.Json(new { id, name, failed = failed.Count > 0 ? failed : null });
        }

        /// <summary>A "page" argument: a material's id or key, with a hint for the model when there's none.</summary>
        internal static async Task<Guid> MaterialIdAsync(ITemplateService templates, AgentToolContext context, string page)
        {
            try { return await templates.MaterialIdAsync(context.Game, page); }
            catch (GameRefusedException) { throw new AgentToolException($"No material \"{AgentJson.Clip(page, 100)}\" that you can see (list_materials)."); }
        }

        /// <summary>The template, with a hint for the model when it can't be seen.</summary>
        internal static async Task<CardDto> RequireAsync(ITemplateService templates, AgentToolContext context, Guid id)
        {
            try { return await templates.RequireAsync(context.Game, id); }
            catch (GameRefusedException) { throw new AgentToolException("There is no such template, or you can't see it (list_templates)."); }
        }
    }

    public sealed class UpdateTemplateTool : IAgentTool
    {
        private readonly ITemplateService templates;

        public UpdateTemplateTool(ITemplateService templates) => this.templates = templates;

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
            await CreateTemplateTool.RequireAsync(templates, context, id);

            await templates.UpdateAsync(context.Game, id, new TemplateChanges
            {
                Name = name,
                Description = description,
                RemovePage = page is { Length: 0 },
                PageId = page is { Length: > 0 } ? await CreateTemplateTool.MaterialIdAsync(templates, context, page) : null,
            });
            return AgentToolResult.Ok("Updated.");
        }
    }

    public sealed class DeleteTemplateTool : IAgentTool
    {
        private readonly ITemplateService templates;

        public DeleteTemplateTool(ITemplateService templates) => this.templates = templates;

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
            await CreateTemplateTool.RequireAsync(templates, context, id);
            var name = await templates.DeleteAsync(context.Game, id);
            return AgentToolResult.Ok($"Deleted the template \"{name}\".");
        }
    }

    public sealed class ApplyTemplateTool : IAgentTool
    {
        private readonly ITemplateService templates;

        public ApplyTemplateTool(ITemplateService templates) => this.templates = templates;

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
            var templateId = AgentArgs.Guid(args, "templateId");
            if (templateId != null)
                await CreateTemplateTool.RequireAsync(templates, context, templateId.Value);
            (string card, string template, bool switched) result;
            try { result = await templates.ApplyAsync(context.Game, cardId, templateId); }
            catch (GameRefusedException e) when (e.Message == TemplateService.NotLinked)
            {
                throw new AgentToolException("That card isn't linked to a template: give \"templateId\".");
            }
            var (card, template, switched) = result;
            return AgentToolResult.Ok(switched
                ? $"\"{card}\" now uses the template \"{template}\"."
                : $"\"{card}\" is updated from \"{template}\".");
        }
    }
}
