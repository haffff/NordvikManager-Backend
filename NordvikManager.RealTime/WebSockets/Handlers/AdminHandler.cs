using NordvikManager.Application.Commands.Player.AddAgentPlayer;
using NordvikManager.Application.Commands.Player.RemovePlayer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;
using NordvikManager.Extensions;
using NordvikManager.WebSockets.Core;
using MediatR;
using System;
using System.Threading.Tasks;

namespace NordvikManager.WebSockets.Handlers
{
    public class AdminHandler : IWebSocketHandler
    {
        private IMediator mediator;

        // What clients read: camelCase, like the other broadcasts.
        private static readonly JsonSerializer CamelSerializer = JsonSerializer.Create(new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
        });

        public AdminHandler(IMediator mediator)
        {
            this.mediator = mediator;
        }

        public async Task<CommandResponse?> Handle(WebSocketCommand parsedMsg, PlayerDTO player)
        {
            return parsedMsg.Command switch
            {
                WebSocketCommandNames.PlayerKick => await RemovePlayer(parsedMsg, player),
                WebSocketCommandNames.AgentPlayerAdd => await AddAgentPlayer(parsedMsg, player),
                _ => null,
            };
        }

        // Everyone gets the new player (their player lists update); a refusal goes back to the GM alone.
        private async Task<CommandResponse?> AddAgentPlayer(WebSocketCommand parsedMsg, PlayerDTO player)
        {
            var data = parsedMsg.Data as JObject ?? new JObject();
            var added = await mediator.Send(new AddAgentPlayerCommand
            {
                GameId = parsedMsg.GameId ?? default,
                Player = player,
                Name = data["name"]?.ToString() ?? string.Empty,
                Color = data["color"]?.ToString(),
                OwnerPlayerId = Guid.TryParse(data["ownerPlayerId"]?.ToString(), out var ownerId) ? ownerId : null,
            });
            parsedMsg.Data = JObject.FromObject(added, CamelSerializer);
            return CommandResponse.Ok;
        }

        private async Task<CommandResponse?> RemovePlayer(WebSocketCommand parsedMsg, PlayerDTO player)
        {
            RemovePlayerCommand removePlayerCommand = new RemovePlayerCommand()
            {
                Player = player,
                GameID = parsedMsg.GameId ?? default,
                PlayerID = parsedMsg.Data.ToGuid()
            };

            return await mediator.Send(removePlayerCommand);
        }
    }
}
