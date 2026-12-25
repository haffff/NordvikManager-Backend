using MediatR;
using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Interfaces;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>Card templates, through ITemplateService (shared with the AI's template tools).</summary>
    public class TemplateStepDefinition : IActionStepDefinition
    {
        public const string Step = "Template";

        private readonly ITemplateService templates;

        public TemplateStepDefinition(ITemplateService templates) => this.templates = templates;

        public string Name => "Template";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[] { "template", "blueprint", "character sheet", "monster", "apply template", "update from template", "card type" };
        public string Category => StepCategories.Data;
        public string Description => "Creates, changes or deletes a card template, or applies one to a card: switches the card to it, or updates " +
            "the card from its own (its page and token), as the card's Template tab does. Set a template's starting values with Set Properties " +
            "on its id; make cards from it with the Card step. It runs as the game itself: put Require Permission before a Delete players can start.";
        public string? Summary => "{Operation} template[ {Name}][ {TemplateId}][ on {CardId}][ → {Output}]";
        public Type DataType => typeof(TemplateStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<TemplateStepData>() ?? new TemplateStepData();
            var operation = StepOperation.Parse(Step, data.Operation, "Create", "Update", "Delete", "Apply");
            var call = GameCall.AsSystem(mediator, gameLobby);

            switch (operation)
            {
                case "Create":
                {
                    if (string.IsNullOrWhiteSpace(data.Name))
                        throw new ActionProcessException($"{Step}: 'Name' is required.");
                    var id = await templates.CreateAsync(call, new NewTemplate
                    {
                        Name = data.Name,
                        Description = data.Description,
                        PageId = await PageAsync(call, data.Page),
                        Folder = StepOperation.Text(data.Folder),
                    });
                    if (!string.IsNullOrWhiteSpace(data.Output))
                        variables[data.Output] = id.ToString();
                    break;
                }
                case "Update":
                    await templates.UpdateAsync(call, ElementStepHelper.ParseGuid(Step, "TemplateId", data.TemplateId!), new TemplateChanges
                    {
                        Name = StepOperation.Text(data.Name),
                        Description = StepOperation.Text(data.Description),
                        PageId = await PageAsync(call, data.Page),
                    });
                    break;
                case "Delete":
                {
                    var templateId = ElementStepHelper.ParseGuid(Step, "TemplateId", data.TemplateId!);
                    await DeleteConfirmation.EnsureAsync(mediator, gameLobby, variables, Step, "a card template");
                    await templates.DeleteAsync(call, templateId);
                    break;
                }
                default: // Apply
                    await templates.ApplyAsync(call, ElementStepHelper.ParseGuid(Step, "CardId", data.CardId!),
                        StepOperation.Guid(Step, "TemplateId", data.TemplateId));
                    break;
            }
        }

        private async Task<Guid?> PageAsync(GameCall call, string? page) =>
            string.IsNullOrWhiteSpace(page) ? null : await templates.MaterialIdAsync(call, page);
    }
}
