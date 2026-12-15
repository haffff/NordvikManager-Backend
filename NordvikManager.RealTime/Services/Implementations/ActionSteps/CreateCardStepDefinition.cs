using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Interfaces;
using MediatR;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    public class CreateCardStepDefinition : IActionStepDefinition
    {
        private readonly ICardService cards;

        public CreateCardStepDefinition(ICardService cards) => this.cards = cards;

        public string Name => "Create Card";
        public string Value => "CreateCard";
        public IReadOnlyList<string> Keywords => new[] { "new card", "copy", "character", "monster", "item" };
        public string Description => "Creates a new card from a template, storing the new card's id in a variable.";
        public string Category => "Data";
        public string? Summary => "New card {Name}[ from {TemplateId}][ → {Output}]";
        public Type DataType => typeof(CreateCardStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<CreateCardStepData>();

            var id = await cards.CreateAsync(GameCall.AsSystem(mediator, gameLobby), new NewCard
            {
                Name = stepData.Name,
                Key = stepData.Key,
                FreeKey = true,
                TemplateId = Guid.TryParse(stepData.TemplateId, out var templateId) ? templateId : null,
                Owner = Guid.TryParse(stepData.Owner, out var owner) ? owner : null,
                Folder = stepData.Folder,
                IsTemplate = stepData.IsTemplate,
            });

            if (!string.IsNullOrWhiteSpace(stepData.Output))
                variables[stepData.Output] = id.ToString();
        }
    }
}
