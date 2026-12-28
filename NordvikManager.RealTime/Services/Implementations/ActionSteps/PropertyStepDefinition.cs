using NordvikManager.Application.Commands.Properties.GetPropertiesByQuery;
using NordvikManager.Application.Exceptions;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Application.Services.Actions;
using NordvikManager.Services.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>Sets, changes, reads or deletes a property, through IPropertyService (shared with the AI's property tools).</summary>
    public class PropertyStepDefinition : IActionStepDefinition, IDeferredArgumentsStep
    {
        public const string Step = "Property";

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IPropertyService properties;

        public PropertyStepDefinition(IServiceScopeFactory scopeFactory, IPropertyService properties)
        {
            _scopeFactory = scopeFactory;
            this.properties = properties;
        }

        public string Name => "Property";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[]
        {
            "set", "write", "change", "read", "get", "delete", "remove", "clear", "value", "several values", "properties",
            "hp", "health", "damage", "heal", "stat", "add", "subtract", "counter",
        };
        public string Category => StepCategories.Properties;
        public string Description => "Sets, changes, reads or deletes a property of a token, card, map or the game. " +
            "Change adds to a number or takes away from it, within limits: damage, healing, counters.";
        public string? Summary => "{Operation} {PropertyName} of {ParentId}[ = {PropertyValue}][ by {Amount}][: {Properties}][ → {Output}]";
        public Type DataType => typeof(PropertyStepData);

        // Split lines first, substitute afterwards — a substituted value containing a line break
        // (e.g. an item description) must not be mistaken for another 'name=value' line.
        private static readonly string[] DeferredArgs = { nameof(PropertyStepData.Properties) };
        public IReadOnlyCollection<string> DeferredArguments => DeferredArgs;

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<PropertyStepData>() ?? new PropertyStepData();
            var operation = StepOperation.Parse(Step, data.Operation, "Set", "SetMany", "Change", "Get", "Delete");

            if (operation == "Get")
            {
                await Get(mediator, variables, gameLobby, data);
                return;
            }
            if (operation != "SetMany" && string.IsNullOrWhiteSpace(data.PropertyName))
                throw new ActionProcessException($"{Step}: 'PropertyName' is required.");

            var owner = await PropertyOwner.ResolveAsync(mediator, gameLobby, variables, Step, data.Of, data.ParentId);
            switch (operation)
            {
                case "SetMany":
                    await SetMany(mediator, variables, gameLobby, data, owner);
                    break;
                case "Change":
                    await Change(mediator, variables, gameLobby, data, owner);
                    break;
                case "Delete":
                    var call = GameCall.AsSystem(mediator, gameLobby);
                    if ((await properties.FindAsync(call, owner, data.PropertyName!))?.Id is { } propertyId)
                        await properties.RemoveAsync(call, propertyId);
                    break;
                default: // Set. A protected property (or one asked to be) stays protected; its value never goes out to clients.
                    using (var scope = _scopeFactory.CreateScope())
                    {
                        var entityName = await EntityName(scope.ServiceProvider.GetRequiredService<IDbContext>(), owner, gameLobby);
                        await properties.SetAsync(GameCall.AsSystem(mediator, gameLobby), owner, data.PropertyName!, data.PropertyValue!,
                            new PropertyWrite { EntityName = entityName, Protect = data.Protected });
                    }
                    break;
            }
        }

        private async Task SetMany(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, PropertyStepData data, Guid owner)
        {
            var assignments = ParseLines(data.Properties);
            if (assignments.Count == 0)
                return;

            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var how = new PropertyWrite { EntityName = await EntityName(dbContext, owner, gameLobby) };
            var resolver = new ActionTokenResolver(dbContext, gameLobby.GameId);
            var call = GameCall.AsSystem(mediator, gameLobby);
            foreach (var (name, rawValue) in assignments)
                await properties.SetAsync(call, owner, name, await resolver.ResolveAsync(rawValue, variables), how);
        }

        private async Task Change(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, PropertyStepData data, Guid owner)
        {
            var amount = Number(data.Amount)
                ?? throw new ActionProcessException($"{Step}: 'Amount' value '{data.Amount}' is not a number.");
            var start = string.IsNullOrWhiteSpace(data.DefaultValue) ? (decimal?)null : Number(data.DefaultValue)
                ?? throw new ActionProcessException($"{Step}: 'DefaultValue' value '{data.DefaultValue}' is not a number.");

            var call = GameCall.AsSystem(mediator, gameLobby);
            var min = await Limit(call, owner, nameof(data.Min), data.Min);
            var max = await Limit(call, owner, nameof(data.Max), data.Max);

            using var scope = _scopeFactory.CreateScope();
            var entityName = await EntityName(scope.ServiceProvider.GetRequiredService<IDbContext>(), owner, gameLobby);
            var value = await properties.ChangeAsync(call, owner, data.PropertyName!,
                new PropertyChange { Amount = amount, Min = min, Max = max, Start = start, EntityName = entityName });

            if (!string.IsNullOrWhiteSpace(data.Output))
                variables[data.Output] = PropertyChange.Text(value);
        }

        /// <summary>A limit of Change: a number, or the owner's property of that name.</summary>
        private async Task<decimal?> Limit(GameCall call, Guid owner, string field, string? given)
        {
            if (string.IsNullOrWhiteSpace(given))
                return null;
            if (Number(given) is { } number)
                return number;
            var property = await properties.FindAsync(call, owner, given.Trim())
                ?? throw new ActionProcessException($"{Step}: '{field}' is '{given}': neither a number nor a property it has.");
            return Number(property.Value)
                ?? throw new ActionProcessException($"{Step}: '{field}' is the property '{given}', whose value is not a number.");
        }

        private static decimal? Number(string? text)
        {
            text = text?.Trim();
            // "-%damage%" where the damage is itself negative.
            if (text != null && text.StartsWith("--", StringComparison.Ordinal))
                text = text[2..];
            return PropertyChange.Number(text);
        }

        private static async Task Get(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, PropertyStepData data)
        {
            if (string.IsNullOrWhiteSpace(data.Output))
                return;

            // No such owner (no id given, a token without a card…): the default, as for a missing property.
            Guid owner;
            try
            {
                owner = await PropertyOwner.ResolveAsync(mediator, gameLobby, variables, Step, data.Of, data.ParentId);
            }
            catch (ActionProcessException)
            {
                variables[data.Output] = data.DefaultValue!;
                return;
            }

            var result = await mediator.Send(new GetPropertiesByQueryCommand
            {
                GameId = gameLobby.GameId,
                Player = gameLobby.SystemPlayer,
                ParentIDs = new[] { owner },
                PropertyNames = new[] { data.PropertyName },
            });
            variables[data.Output] = result?.FirstOrDefault()?.Value ?? data.DefaultValue!;
        }

        private static async Task<string> EntityName(IDbContext db, Guid owner, GameLobby gameLobby) =>
            await DetectEntityNameAsync(db, owner, gameLobby.GameId)
                ?? throw new ActionProcessException($"{Step}: no entity with ID '{owner}' found in the current game.");

        /// <summary>Parses 'name=value' lines (split on the first '='); blank and malformed lines are skipped.</summary>
        public static List<(string Name, string Value)> ParseLines(string? text)
        {
            var result = new List<(string, string)>();
            if (string.IsNullOrWhiteSpace(text))
                return result;

            foreach (var line in text.Split('\n'))
            {
                var trimmed = line.Trim();
                var eqIdx = trimmed.IndexOf('=');
                if (eqIdx <= 0)
                    continue;

                var name = trimmed[..eqIdx].Trim();
                if (name.Length > 0)
                    result.Add((name, trimmed[(eqIdx + 1)..].Trim()));
            }
            return result;
        }

        private static async Task<string?> DetectEntityNameAsync(IDbContext db, Guid id, Guid gameId)
        {
            if (await db.Elements.AnyAsync(e => e.Id == id && e.Map.Game.Id == gameId)) return "ElementModel";
            if (await db.Maps.AnyAsync(m => m.Id == id && m.Game.Id == gameId))         return "MapModel";
            if (await db.Cards.AnyAsync(c => c.Id == id && c.GameId == gameId))         return "CardModel";
            if (await db.Games.AnyAsync(g => g.Id == id && g.Id == gameId))             return "GameModel";
            return null;
        }
    }
}
