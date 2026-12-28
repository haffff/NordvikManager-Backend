using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Interfaces;
using MediatR;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>Creates or deletes a card, through ICardService (shared with the AI's card tools).</summary>
    public class CardStepDefinition : IActionStepDefinition
    {
        public const string Step = "Card";

        private readonly ICardService cards;

        public CardStepDefinition(ICardService cards) => this.cards = cards;

        public string Name => "Card";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[] { "new card", "copy", "character", "monster", "item", "template", "remove card", "delete card" };
        public string Description => "Creates a card from a template, storing the new card's id in a variable, or deletes a card and its properties. " +
            "It runs as the game itself: put Require Permission before a Delete players can start.";
        public string Category => StepCategories.Data;
        public string? Summary => "{Operation} card[ {Name}][ from {TemplateId}][ {CardId}][ → {Output}]";
        public Type DataType => typeof(CardStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<CardStepData>() ?? new CardStepData();
            var operation = StepOperation.Parse(Step, data.Operation, "Create", "Delete");
            var call = GameCall.AsSystem(mediator, gameLobby);

            if (operation == "Delete")
            {
                var cardId = ElementStepHelper.ParseGuid(Step, "CardId", data.CardId!);
                await DeleteConfirmation.EnsureAsync(mediator, gameLobby, variables, Step, "a card");
                await cards.DeleteAsync(call, cardId);
                return;
            }

            var id = await cards.CreateAsync(call, new NewCard
            {
                Name = data.Name,
                Key = data.Key,
                FreeKey = true,
                TemplateId = Guid.TryParse(data.TemplateId, out var templateId) ? templateId : null,
                Owner = Guid.TryParse(data.Owner, out var owner) ? owner : null,
                Folder = data.Folder,
                IsTemplate = data.IsTemplate,
            });

            if (!string.IsNullOrWhiteSpace(data.Output))
                variables[data.Output] = id.ToString();
        }
    }
}
