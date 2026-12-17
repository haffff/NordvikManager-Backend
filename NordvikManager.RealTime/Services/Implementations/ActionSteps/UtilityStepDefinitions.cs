using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Interfaces;
using MediatR;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    public class DeleteCardStepDefinition : IActionStepDefinition
    {
        private readonly ICardService cards;

        public DeleteCardStepDefinition(ICardService cards) => this.cards = cards;

        public string Name => "Delete Card";
        public string Value => "DeleteCard";
        public IReadOnlyList<string> Keywords => new[] { "remove card" };
        public string Category => "Data";
        public string Description => "Permanently deletes a card and its properties.";
        public string? Summary => "Delete card {CardId}";
        public Type DataType => typeof(DeleteCardStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<DeleteCardStepData>();
            var cardId = ElementStepHelper.ParseGuid("DeleteCard", "CardId", stepData.CardId);

            await cards.DeleteAsync(GameCall.AsSystem(mediator, gameLobby), cardId);
        }
    }

    public class DeletePropertyStepDefinition : IActionStepDefinition
    {
        private readonly IPropertyService properties;

        public DeletePropertyStepDefinition(IPropertyService properties) => this.properties = properties;

        public string Name => "Delete Property";
        public string Value => "DeleteProperty";
        public IReadOnlyList<string> Keywords => new[] { "remove", "clear", "property" };
        public string Category => "Properties";
        public string Description => "Deletes a named property from an entity. Does nothing if the property doesn't exist.";
        public string? Summary => "Delete {PropertyName} of {ParentId}";
        public Type DataType => typeof(DeletePropertyStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<DeletePropertyStepData>();
            var parentId = await PropertyOwner.ResolveAsync(mediator, gameLobby, variables, "DeleteProperty", stepData.Of, stepData.ParentId);
            if (string.IsNullOrWhiteSpace(stepData.PropertyName))
                throw new ActionProcessException("DeleteProperty: 'PropertyName' is required.");

            var call = GameCall.AsSystem(mediator, gameLobby);
            if ((await properties.FindAsync(call, parentId, stepData.PropertyName))?.Id is { } propertyId)
                await properties.RemoveAsync(call, propertyId);
        }
    }

    public class DelayStepDefinition : IActionStepDefinition
    {
        public const int MaxMilliseconds = 60_000;

        public string Name => "Delay";
        public string Value => "Delay";
        public IReadOnlyList<string> Keywords => new[] { "wait", "pause", "later" };
        public string Category => "Control Flow";
        public string Description => $"Waits before running the next step (up to {MaxMilliseconds / 1000} seconds).";
        public string? Summary => "Wait {Milliseconds} ms";
        public Type DataType => typeof(DelayStepData);

        public Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<DelayStepData>();
            if (!int.TryParse(stepData.Milliseconds?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) || ms < 0)
                throw new ActionProcessException($"Delay: 'Milliseconds' value '{stepData.Milliseconds}' is not a non-negative whole number.");

            return Task.Delay(Math.Min(ms, MaxMilliseconds));
        }
    }

    public class LogStepDefinition : IActionStepDefinition
    {
        public string Name => "Log";
        public string Value => "Log";
        public string Category => "Control Flow";
        public string Description => "Writes a message to the game event log — useful for debugging actions.";
        public string? Summary => "Log {Message}";
        public Type DataType => typeof(LogStepData);

        public Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<LogStepData>();
            var level = stepData.Level?.Trim().ToLowerInvariant() switch
            {
                "warning" or "warn" => "Warning",
                "error" => "Error",
                _ => "Info",
            };

            variables.TryGetValue("actionName", out var actionName);
            gameLobby.EventLog.Log(level, "Action", stepData.Message ?? string.Empty,
                details: new { actionName });
            return Task.CompletedTask;
        }
    }
}
