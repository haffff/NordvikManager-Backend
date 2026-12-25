using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using MediatR;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>
    /// Backend to browser: runs a panel's command for one player (e.g. BattleMap_token/CreateToken),
    /// answers the card that started the action, or fires an event cards listen for. The browser
    /// decides which commands actions may run (CardAPI's ACTION_CLIENT_COMMANDS).
    /// </summary>
    public class ClientCommandStepDefinition : IActionStepDefinition
    {
        public const string Step = "ClientCommand";

        public string Name => "Client Command";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[] { "reply", "answer", "card", "panel", "browser", "event", "mediator", "run" };
        public string Category => StepCategories.Advanced;
        public string Description => "For cards: runs a command of a panel in a player's browser, replies to the card that started the action, or sends an event to cards.";
        public string? Summary => "{Operation} {Panel}{EventName}[ · {Command}][ for {Player}][ with {Data}]";
        public Type DataType => typeof(ClientCommandStepData);

        public Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<ClientCommandStepData>() ?? new ClientCommandStepData();
            switch (StepOperation.Parse(Step, data.Operation, "Run", "Reply", "Event"))
            {
                case "Reply":
                    // Started some other way (by the GM, a hook): nobody waits for an answer.
                    if (Variable(variables, "replyTo") is not { } replyTo)
                        break;
                    var player = Variable(variables, "playerId")
                        ?? throw new ActionProcessException($"{Step}: no player started this action, so there is nobody to reply to.");
                    Send(gameLobby, WebSocketCommandNames.CmdRunClientCommand, new JObject { ["panel"] = replyTo, ["command"] = "Reply" }, "data", data.Data, player);
                    break;

                case "Event":
                    if (string.IsNullOrWhiteSpace(data.EventName))
                        throw new ActionProcessException($"{Step}: 'EventName' is required.");
                    Send(gameLobby, WebSocketCommandNames.CmdFireClientMediator, new JObject { ["eventName"] = data.EventName }, "payload", data.Data, data.Player);
                    break;

                default:
                    if (string.IsNullOrWhiteSpace(data.Panel))
                        throw new ActionProcessException($"{Step}: 'Panel' is required.");
                    if (string.IsNullOrWhiteSpace(data.Command))
                        throw new ActionProcessException($"{Step}: 'Command' is required.");
                    Send(gameLobby, WebSocketCommandNames.CmdRunClientCommand, new JObject { ["panel"] = data.Panel, ["command"] = data.Command }, "data", data.Data, data.Player);
                    break;
            }
            return Task.CompletedTask;
        }

        private static string? Variable(Dictionary<string, object> variables, string name) =>
            variables.TryGetValue(name, out var value) && value?.ToString() is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

        private static void Send(GameLobby gameLobby, string command, JObject payload, string dataKey, string? data, string? player)
        {
            if (!string.IsNullOrWhiteSpace(data))
                payload[dataKey] = data;
            ClientSend.ToPlayerOrAll(gameLobby, new WebSocketCommand { Command = command, Data = payload }, player, Step);
        }
    }
}
