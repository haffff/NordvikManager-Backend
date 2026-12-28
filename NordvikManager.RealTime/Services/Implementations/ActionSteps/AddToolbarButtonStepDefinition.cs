using NordvikManager.Application.DataTransferObjects.Game;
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
    public class AddToolbarButtonStepDefinition : IActionStepDefinition
    {
        public string Name => "Add Toolbar Button";
        public string Value => "AddToolbarButton";
        public IReadOnlyList<string> Keywords => new[] { "toolbar", "button", "menu" };
        public string Category => StepCategories.Screen;
        public string Description => "Adds a button to the main toolbar that runs an action, or, with a Menu Id, a dropdown menu that Add Menu Item steps can fill.";
        public string? Summary => "Toolbar button {UiName}[ → {Action}]";
        public Type DataType => typeof(AddToolbarButtonStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<AddToolbarButtonStepData>();

            if (string.IsNullOrWhiteSpace(stepData.Name))
                throw new ActionProcessException("AddToolbarButton: 'Name' argument is required.");

            var payload = JObject.FromObject(stepData);

            var command = new WebSocketCommand
            {
                Command = WebSocketCommandNames.CmdAddToolbarButton,
                Data = payload
            };

            await UiDelivery.SendAsync(mediator, gameLobby, variables, "AddToolbarButton", command, stepData.OnlyTriggeringPlayer, stepData.GmOnly);
        }
    }
}
