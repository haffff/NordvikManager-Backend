using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Services.Implementations.ChatTemplates;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using MediatR;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    public class SendChatStepDefinition : IActionStepDefinition
    {
        private static readonly JsonSerializerSettings _camel = new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver()
        };

        public string Name => "Send Chat";
        public string Value => "SendChat";
        public IReadOnlyList<string> Keywords => new[] { "chat", "message", "say", "announce", "whisper", "tell" };
        public string Category => StepCategories.Chat;
        public string Description => "Sends a formatted message to the game chat. Use Template='Roll' after a RollDice step to display a styled roll card, 'BigNumber' for a large value, or 'Text' for a plain message. It can carry a button that runs another action.";
        public string? Summary => "Chat[ to {Player}]:[ {Title}][ {Message}][ {Number}]";
        public Type DataType => typeof(SendChatStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<SendChatStepData>();

            ChatTemplate template = (stepData.Template?.ToLowerInvariant()) switch
            {
                "roll" => BuildRollTemplate(stepData, variables),
                "bignumber" => new BigNumberTemplate
                {
                    Number      = stepData.Number ?? string.Empty,
                    Title       = stepData.Title ?? string.Empty,
                    Message     = stepData.Message ?? string.Empty,
                    Color       = stepData.Color,
                    BorderColor = stepData.BorderColor,
                },
                _ => new ChatTemplate
                {
                    Title       = stepData.Title ?? string.Empty,
                    Message     = stepData.Message ?? string.Empty,
                    Color       = stepData.Color,
                    BorderColor = stepData.BorderColor,
                },
            };

            template.Actions = FollowUpActions.Build(stepData.FollowUpActionName, stepData.FollowUpActionLabel, stepData.FollowUpActionArgs);

            var json = JsonConvert.SerializeObject(template, Formatting.None, _camel);

            var command = new WebSocketCommand
            {
                Command = WebSocketCommandNames.CmdChatPush,
                Data    = JToken.Parse(json),
                GameId  = gameLobby.GameId,
                FromServer = true,
                // The whisper below skips ChatHandler, which would otherwise set this.
                IsTemplate = true,
            };

            if (!string.IsNullOrWhiteSpace(stepData.Player))
            {
                // Whisper: straight to one client, bypassing ChatHandler so it isn't persisted for everyone.
                var player = gameLobby.ConnectedPlayers.Keys.FirstOrDefault(
                    x => x.Name.Trim().ToLower() == stepData.Player.Trim().ToLower() ||
                         x.Id.Value.ToString() == stepData.Player.Trim())
                    ?? throw new ActionProcessException($"SendChat: player '{stepData.Player}' is not connected.");
                command.PlayerId = gameLobby.SystemPlayer?.Id;
                gameLobby.SendToPlayer(command, player);
                return;
            }

            await gameLobby.HandleCommand(gameLobby.SystemPlayer, command);
        }

        private static RollChatTemplate BuildRollTemplate(SendChatStepData stepData, Dictionary<string, object> variables)
        {
            if (string.IsNullOrWhiteSpace(stepData.RollVariable))
                throw new ActionProcessException("SendChat: 'RollVariable' is required when Template is 'Roll'.");

            if (!variables.TryGetValue(stepData.RollVariable, out var obj))
                throw new ActionProcessException($"SendChat: variable '{stepData.RollVariable}' not found.");

            var roll = obj as RollDefinition
                ?? throw new ActionProcessException($"SendChat: variable '{stepData.RollVariable}' is not a RollDefinition.");

            return new RollChatTemplate
            {
                Roll        = roll,
                Title       = stepData.Title ?? "Roll",
                Message     = stepData.Message ?? string.Empty,
                Color       = stepData.Color,
                BorderColor = stepData.BorderColor,
            };
        }
    }
}
