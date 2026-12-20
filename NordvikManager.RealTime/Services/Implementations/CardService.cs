using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Card.AddCard;
using NordvikManager.Application.Commands.Card.GetCard;
using NordvikManager.Application.Commands.Properties.AddProperties;
using NordvikManager.Application.Commands.TreeEntry.EnsureFolderPath;
using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Services;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Implementations
{
    /// <summary>Cards (<see cref="ICardService"/>): what the card steps and the AI's card tools do.</summary>
    public sealed class CardService : ICardService
    {
        /// <summary>The property naming a card's player (as a card_add with an owner and a template sets it).</summary>
        public const string OwnerProperty = "player_owner";

        public async Task<Guid> CreateAsync(GameCall call, NewCard card)
        {
            var dto = new CardDto
            {
                Name = card.Name,
                Key = string.IsNullOrWhiteSpace(card.Key) ? null : card.Key,
                TemplateId = card.TemplateId,
                Owner = card.Owner,
            };

            var entryType = TreeEntryTypes.ForCard(card.IsTemplate, isCustomUi: false);
            Guid? folderId = null;
            var newFolders = new List<TreeEntryDto>();
            if (!string.IsNullOrWhiteSpace(card.Folder))
            {
                (folderId, newFolders) = await call.Mediator.Send(new EnsureFolderPathCommand
                {
                    GameID = call.GameId,
                    Player = call.Player,
                    EntryType = entryType,
                    Path = card.Folder,
                });
            }

            // The template's properties are copied and the owner given rights by the command itself.
            var (_, id) = await call.Mediator.Send(new AddCardCommand
            {
                Dto = dto,
                Player = call.Player,
                GameID = call.GameId,
                IsCustomUi = false,
                IsTemplate = card.IsTemplate,
                FreeKey = card.FreeKey,
                TreeParentId = folderId,
            });

            if (card.Owner != null && card.TemplateId != null && !card.IsTemplate)
            {
                await call.Mediator.Send(new AddPropertiesCommand
                {
                    GameID = call.GameId,
                    Player = call.Player,
                    Properties = new[]
                    {
                        new PropertyDTO { ParentID = id, Name = OwnerProperty, Value = card.Owner.Value.ToString(), EntityName = "CardModel" },
                    },
                });
            }

            // Tell open Cards / Templates panels, as a player's card_add would. Through
            // HandlePostCommand, so only players who can read the new card hear of it.
            var created = await call.Mediator.Send(new GetCardCommand { Id = id, GameID = call.GameId, Player = call.Player })
                          ?? new CardDto { Id = id, Name = dto.Name, TemplateId = dto.TemplateId };
            await call.TellAsync(card.IsTemplate ? WebSocketCommandNames.TemplateAdd : WebSocketCommandNames.CardAdd,
                JObject.FromObject(created, PropertyListStepHelper.CamelSerializer));

            // Even with no new folder: open panels reload the tree for the entry they don't know,
            // which puts the card in its folder.
            if (folderId != null)
                await call.AnnounceFoldersAsync(newFolders, entryType);
            return id;
        }

        // card_delete carries the bare id as its data (CardHandler.DeleteCard).
        public Task DeleteAsync(GameCall call, Guid cardId) =>
            call.RunAsync(WebSocketCommandNames.CardDelete, new JValue(cardId.ToString()));
    }
}
