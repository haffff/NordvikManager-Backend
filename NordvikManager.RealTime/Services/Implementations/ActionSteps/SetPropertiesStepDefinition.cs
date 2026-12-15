using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Services.Actions;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Extensions;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Interfaces;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>
    /// Batch form of SetProperty — replaces chains like create_item_from_srd's seven
    /// consecutive SetProperty steps with one step.
    /// </summary>
    public class SetPropertiesStepDefinition : IActionStepDefinition, IDeferredArgumentsStep
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IPropertyService properties;

        public SetPropertiesStepDefinition(IServiceScopeFactory scopeFactory, IPropertyService properties)
        {
            _scopeFactory = scopeFactory;
            this.properties = properties;
        }

        public string Name => "Set Properties";
        public string Value => "SetProperties";
        public IReadOnlyList<string> Keywords => new[] { "write", "change", "several values", "properties" };
        public string Category => "Data";
        public string Description => "Creates or updates several properties on one entity. Each line in Properties is 'propertyName=value'.";
        public string? Summary => "Set on {ParentId}: {Properties}";
        public Type DataType => typeof(SetPropertiesStepData);

        // Split lines first, substitute afterwards — a substituted value containing a line break
        // (e.g. an item description) must not be mistaken for another 'name=value' line.
        private static readonly string[] DeferredArgs = { nameof(SetPropertiesStepData.Properties) };
        public IReadOnlyCollection<string> DeferredArguments => DeferredArgs;

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<SetPropertiesStepData>();

            var parentGuid = await PropertyOwner.ResolveAsync(mediator, gameLobby, variables, "SetProperties", stepData.Of, stepData.ParentId);

            var assignments = ParseLines(stepData.Properties);
            if (assignments.Count == 0)
                return;

            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<IDbContext>();

            var entityName = await SetPropertyStepDefinition.DetectEntityNameAsync(dbContext, parentGuid, gameLobby.GameId)
                ?? throw new ActionProcessException($"SetProperties: no entity with ID '{parentGuid}' found in the current game.");

            var resolver = new ActionTokenResolver(dbContext, gameLobby.GameId);
            var call = GameCall.AsSystem(mediator, gameLobby);
            var how = new PropertyWrite { EntityName = entityName };
            foreach (var (name, rawValue) in assignments)
            {
                var value = await resolver.ResolveAsync(rawValue, variables);
                await properties.SetAsync(call, parentGuid, name, value, how);
            }
        }

        /// <summary>Parses 'name=value' lines (split on the first '='); blank and malformed lines are skipped.</summary>
        public static List<(string Name, string Value)> ParseLines(string text)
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
    }
}
