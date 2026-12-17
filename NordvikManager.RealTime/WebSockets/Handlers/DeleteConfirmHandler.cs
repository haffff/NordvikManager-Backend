using MediatR;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Player.DeleteConfirm;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;
using NordvikManager.WebSockets.Core;
using System;
using System.Threading.Tasks;

namespace NordvikManager.WebSockets.Handlers
{
    /// <summary>
    /// A player's own "Yes, don't ask again" answers to the action engine's delete question
    /// (DeleteConfirmation), for Player Settings: the list, and asking again for one prefix.
    /// Always the sender's own, answered to the sender alone. Nothing here adds one: only
    /// answering the question does.
    /// </summary>
    public class DeleteConfirmHandler : IWebSocketHandler
    {
        private readonly IMediator mediator;

        public DeleteConfirmHandler(IMediator mediator)
        {
            this.mediator = mediator;
        }

        public async Task<CommandResponse?> Handle(WebSocketCommand parsedMsg, PlayerDTO player)
        {
            switch (parsedMsg.Command)
            {
                case WebSocketCommandNames.DeleteConfirmList:
                    parsedMsg.OnlyToSender = true;
                    parsedMsg.Data = JArray.FromObject(await mediator.Send(new GetSkippedDeleteConfirmsCommand
                    {
                        GameId = parsedMsg.GameId ?? Guid.Empty,
                        PlayerId = player.Id ?? Guid.Empty,
                    }));
                    return CommandResponse.Ok;
                case WebSocketCommandNames.DeleteConfirmForget:
                    parsedMsg.OnlyToSender = true;
                    var prefix = parsedMsg.Data?.Type == JTokenType.Object ? parsedMsg.Data["prefix"]?.ToString() : parsedMsg.Data?.ToString();
                    if (prefix == null)
                        return CommandResponse.WrongArguments;
                    var result = await mediator.Send(new SetSkipDeleteConfirmCommand
                    {
                        GameId = parsedMsg.GameId ?? Guid.Empty,
                        PlayerId = player.Id ?? Guid.Empty,
                        Prefix = prefix,
                        Skip = false,
                    });
                    parsedMsg.Data = new JObject { ["prefix"] = prefix };
                    return result;
                default:
                    return null;
            }
        }
    }
}
