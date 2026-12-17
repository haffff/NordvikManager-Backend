using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Card.GetAllCards;
using NordvikManager.Application.Commands.Card.GetCard;
using NordvikManager.Application.Commands.Resources;
using NordvikManager.Application.Commands.TreeEntry.EnsureFolderPath;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Services;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Implementations
{
    /// <summary>Card templates (<see cref="ITemplateService"/>): what the Template step and the AI's template tools do.</summary>
    public sealed class TemplateService : ITemplateService
    {
        public const int MaxNameLength = 200;
        /// <summary>Apply without a template, to a card made from none.</summary>
        public const string NotLinked = "That card isn't linked to a template: give the template.";

        private readonly IPropertyService properties;

        public TemplateService(IPropertyService properties) => this.properties = properties;

        public async Task<Guid> CreateAsync(GameCall call, NewTemplate template)
        {
            var name = template.Name?.Trim() ?? "";
            if (name.Length is 0 or > MaxNameLength)
                throw new GameRefusedException($"A template's name is 1 to {MaxNameLength} characters.");

            Guid? folderId = null;
            if (!string.IsNullOrWhiteSpace(template.Folder))
            {
                (folderId, var created) = await call.Mediator.Send(new EnsureFolderPathCommand
                {
                    GameID = call.GameId,
                    Player = call.Player,
                    EntryType = TreeEntryTypes.CardTemplate,
                    Path = template.Folder,
                });
                if (created.Count > 0)
                    await call.AnnounceFoldersAsync(created, TreeEntryTypes.CardTemplate);
            }

            var processed = await call.RunAsync(WebSocketCommandNames.TemplateAdd, new JObject
            {
                ["name"] = name,
                ["description"] = template.Description ?? "",
                ["mainResource"] = template.PageId?.ToString(),
                ["treeParentId"] = folderId?.ToString(),
            });
            return Guid.Parse(processed.Data!["id"]!.ToString());
        }

        public async Task UpdateAsync(GameCall call, Guid templateId, TemplateChanges changes)
        {
            if (changes.IsEmpty)
                throw new GameRefusedException("Nothing to change: give a name, a description or a page.");
            await RequireAsync(call, templateId);

            // template_update replaces the template whole: read it, then change what's given.
            var template = await CurrentAsync(call, templateId);
            if (!string.IsNullOrEmpty(changes.Name)) template.Name = changes.Name.Trim();
            if (changes.Description != null) template.Description = changes.Description;
            if (changes.RemovePage) template.MainResource = null;
            else if (changes.PageId != null) template.MainResource = changes.PageId;

            await call.RunAsync(WebSocketCommandNames.TemplateUpdate, Camel(template));
        }

        public async Task<string> DeleteAsync(GameCall call, Guid templateId)
        {
            var template = await RequireAsync(call, templateId);
            await call.RunAsync(WebSocketCommandNames.TemplateDelete, new JValue(templateId.ToString()));
            return template.Name;
        }

        public async Task<(string Card, string Template, bool Switched)> ApplyAsync(GameCall call, Guid cardId, Guid? templateId)
        {
            var card = await CurrentAsync(call, cardId);
            var switching = templateId != null;
            if (templateId == null)
            {
                var own = await properties.FindAsync(call, cardId, "template_id");
                templateId = Guid.TryParse(own?.Value, out var linked) ? linked
                    : throw new GameRefusedException(NotLinked);
            }
            var template = await RequireAsync(call, templateId.Value);
            var full = await CurrentAsync(call, templateId.Value);

            var write = new PropertyWrite { RefuseProtected = true };
            if (switching)
            {
                await properties.SetAsync(call, cardId, "template_id", templateId.Value.ToString(), write);
                await properties.SetAsync(call, cardId, "template_key", template.Key ?? "", write);
            }
            if ((await properties.FindAsync(call, templateId.Value, "token"))?.Value is { Length: > 0 } token)
                await properties.SetAsync(call, cardId, "token", token, write);

            card.MainResource = full.MainResource;
            card.AdditionalResources = full.AdditionalResources ?? new List<Guid>();
            await call.RunAsync(WebSocketCommandNames.CardUpdate, Camel(card));
            return (card.Name, template.Name, switching);
        }

        public async Task<CardDto> RequireAsync(GameCall call, Guid templateId)
        {
            var (_, templates) = await call.Mediator.Send(new GetAllCardsCommand
            {
                GameId = call.GameId,
                Player = call.Player,
                Templates = true,
                Flat = true,
            });
            return templates?.FirstOrDefault(t => t.Id == templateId)
                ?? throw new GameRefusedException($"There is no template {templateId}, or it can't be seen.");
        }

        public async Task<Guid> MaterialIdAsync(GameCall call, string idOrKey)
        {
            idOrKey = idOrKey.Trim();
            var (_, resources) = await call.Mediator.Send(new GetResourcesCommand { GameId = call.GameId, Player = call.Player });
            var byId = Guid.TryParse(idOrKey, out var id);
            return resources?.FirstOrDefault(r => byId ? r.Id == id : r.Key == idOrKey)?.Id
                ?? throw new GameRefusedException($"No material \"{FolderTree.Clip(idOrKey, 100)}\" that can be seen.");
        }

        /// <summary>The template or card as it is now, to merge a change into (the update commands replace it whole).</summary>
        private static async Task<CardDto> CurrentAsync(GameCall call, Guid id)
        {
            var card = await call.Mediator.Send(new GetCardCommand { Id = id, GameID = call.GameId, Player = call.Player })
                ?? throw new GameRefusedException($"There is no card {id}, or it can't be seen.");
            card.Properties = null!;
            return card;
        }

        private static JObject Camel(CardDto card) => JObject.FromObject(card, PropertyListStepHelper.CamelSerializer);
    }
}
