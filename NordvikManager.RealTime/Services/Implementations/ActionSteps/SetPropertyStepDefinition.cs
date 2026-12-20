using NordvikManager.Application.Exceptions;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    public class SetPropertyStepDefinition : IActionStepDefinition
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IPropertyService properties;

        public SetPropertyStepDefinition(IServiceScopeFactory scopeFactory, IPropertyService properties)
        {
            _scopeFactory = scopeFactory;
            this.properties = properties;
        }

        public string Name => "Set Property";
        public string Value => "SetProperty";
        public IReadOnlyList<string> Keywords => new[] { "write", "change", "value", "hp", "damage", "heal", "stat", "property", "set" };
        public string Category => "Data";
        public string Description => "Creates or updates a named property on any entity, identified by its ID.";
        public string? Summary => "Set {PropertyName} of {ParentId} = {PropertyValue}";
        public Type DataType => typeof(SetPropertyStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<SetPropertyStepData>();

            if (string.IsNullOrWhiteSpace(stepData.PropertyName))
                throw new ActionProcessException("SetProperty: 'PropertyName' is required.");

            var parentGuid = await PropertyOwner.ResolveAsync(mediator, gameLobby, variables, "SetProperty", stepData.Of, stepData.ParentId);

            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<IDbContext>();

            var entityName = await DetectEntityNameAsync(dbContext, parentGuid, gameLobby.GameId)
                ?? throw new ActionProcessException($"SetProperty: no entity with ID '{parentGuid}' found in the current game.");

            // A protected property (or one asked to be) stays protected; its value never goes out to clients.
            await properties.SetAsync(GameCall.AsSystem(mediator, gameLobby), parentGuid, stepData.PropertyName, stepData.PropertyValue,
                new PropertyWrite { EntityName = entityName, Protect = stepData.Protected });
        }

        internal static async Task<string?> DetectEntityNameAsync(IDbContext db, Guid id, Guid gameId)
        {
            if (await db.Elements.AnyAsync(e => e.Id == id && e.Map.Game.Id == gameId)) return "ElementModel";
            if (await db.Maps.AnyAsync(m => m.Id == id && m.Game.Id == gameId))         return "MapModel";
            if (await db.Cards.AnyAsync(c => c.Id == id && c.GameId == gameId))         return "CardModel";
            if (await db.Games.AnyAsync(g => g.Id == id && g.Id == gameId))             return "GameModel";
            return null;
        }
    }
}
