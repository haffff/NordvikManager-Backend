using NordvikManager.Application.Commands.Properties;
using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using MediatR;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>Adds, updates or removes a row of a list-typed property.</summary>
    public class PropertyListStepDefinition : IActionStepDefinition
    {
        public const string Step = "PropertyList";

        public string Name => "Property List";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[] { "list", "row", "item", "inventory", "table", "add", "append", "update", "remove", "property" };
        public string Category => StepCategories.Properties;
        public string Description => "Adds, updates or removes a row of a list property, e.g. an inventory (the property must already exist).";
        public string? Summary => "{Operation} row {ItemId} in {PropertyName} of {ParentId}[ → {Output}]";
        public Type DataType => typeof(PropertyListStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<PropertyListStepData>() ?? new PropertyListStepData();
            var operation = StepOperation.Parse(Step, data.Operation, "Add", "Update", "Remove");

            if (string.IsNullOrWhiteSpace(data.PropertyName))
                throw new ActionProcessException($"{Step}: 'PropertyName' is required.");
            if (operation != "Add" && string.IsNullOrWhiteSpace(data.ItemId))
                throw new ActionProcessException($"{Step}: 'ItemId' is required.");

            var owner = await PropertyOwner.ResolveAsync(mediator, gameLobby, variables, Step, data.Of, data.ParentId);
            var propertyId = await PropertyListStepHelper.ResolvePropertyIdAsync(mediator, gameLobby, owner, data.PropertyName, Step);

            switch (operation)
            {
                case "Update":
                    await Send(gameLobby, WebSocketCommandNames.PropertyListItemUpdate,
                        new { propertyId, itemId = data.ItemId, fields = PropertyListStepHelper.ParseFields(data.Fields, Step) });
                    break;
                case "Remove":
                    await Send(gameLobby, WebSocketCommandNames.PropertyListItemRemove, new { propertyId, itemId = data.ItemId });
                    break;
                default:
                    await Add(mediator, variables, gameLobby, data, propertyId);
                    break;
            }
        }

        // Through the lobby's own command, which also tells the players; no id needs to come back.
        private static Task Send(GameLobby gameLobby, string command, object data) =>
            gameLobby.HandleCommand(gameLobby.SystemPlayer, new WebSocketCommand { Command = command, Data = JObject.FromObject(data) });

        private static async Task Add(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, PropertyListStepData stepData, Guid propertyId)
        {
            var fields = PropertyListStepHelper.ParseFields(stepData.Fields, Step);

            // Dispatched directly (not via gameLobby.HandleCommand) so the new row's
            // generated id is available synchronously for Output — mirrors
            // CardStepDefinition, which needs the same thing for its own Output.
            var (_, dto) = await mediator.Send(new AddPropertyListItemCommand
            {
                Player = gameLobby.SystemPlayer,
                PropertyId = propertyId,
                Fields = fields,
            });

            // Broadcast via HandlePostCommand (not gameLobby.Broadcast) so this still goes
            // through the per-connected-player Read-permission filter on the property's
            // parentId — gameLobby.Broadcast sends to every connected player unconditionally,
            // which would leak a player-scoped list's contents to the whole lobby.
            await gameLobby.HandlePostCommand(gameLobby.SystemPlayer, new WebSockets.WebSocketCommand
            {
                Command = WebSockets.Core.WebSocketCommandNames.PropertyUpdate,
                Data = JObject.FromObject(dto, PropertyListStepHelper.CamelSerializer),
                Result = WebSockets.Core.WebSocketCommandNames.ResultOk,
            });

            if (!string.IsNullOrWhiteSpace(stepData.Output))
            {
                var items = JArray.Parse(dto.Value ?? "[]");
                variables[stepData.Output] = items.LastOrDefault()?["id"]?.ToString();
            }
        }
    }
}
