using MediatR;
using Moq;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.WebRTC;
using NordvikManager.Services;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.WebSockets;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    public class ClientCommandStepDefinitionTests
    {
        private readonly GameLobby _lobby = TestLobby.Create();
        private readonly List<WebSocketCommand> _alice = new(), _bob = new();
        private readonly PlayerDTO _aliceDto;

        public ClientCommandStepDefinitionTests()
        {
            _aliceDto = Join("Alice", _alice);
            Join("Bob", _bob);
        }

        private PlayerDTO Join(string name, List<WebSocketCommand> heard)
        {
            var player = new PlayerDTO { Id = Guid.NewGuid(), Name = name };
            var connection = new Mock<IPlayerConnection>();
            connection.Setup(c => c.SendMessageToPlayer(It.IsAny<object>())).Callback<object>(m => heard.Add((WebSocketCommand)m)).ReturnsAsync(true);
            _lobby.ConnectedPlayers[player] = new List<IPlayerConnection> { connection.Object };
            return player;
        }

        private Task Run(object data, Dictionary<string, object>? variables = null) =>
            new ClientCommandStepDefinition().Execute(Mock.Of<IMediator>(), variables ?? new(), _lobby,
                new ActionStep { Type = "ClientCommand", Data = JObject.FromObject(data) });

        [Fact]
        public async Task Reply_AnswersTheCardThatAsked_AndNobodyElse()
        {
            await Run(new { Operation = "Reply", Data = "{\"ok\":true}" },
                new() { ["replyTo"] = "addon_w1_poll", ["playerId"] = _aliceDto.Id!.Value });

            var sent = Assert.Single(_alice);
            Assert.Equal("run_client_command", sent.Command);
            Assert.Equal(("addon_w1_poll", "Reply", "{\"ok\":true}"), ((string)sent.Data["panel"]!, (string)sent.Data["command"]!, (string)sent.Data["data"]!));
            Assert.Empty(_bob);
        }

        [Fact]
        public async Task Reply_WhenNoCardAsked_DoesNothing()
        {
            await Run(new { Operation = "Reply", Data = "{}" }, new() { ["playerId"] = _aliceDto.Id!.Value });

            Assert.Empty(_alice);
            Assert.Empty(_bob);
        }

        // Without a player it must not go to everyone: the answer may be private.
        [Fact]
        public async Task Reply_WithoutAPlayer_IsAnError_NotABroadcast()
        {
            await Assert.ThrowsAsync<ActionProcessException>(() => Run(new { Operation = "Reply" }, new() { ["replyTo"] = "addon_x" }));
            Assert.Empty(_bob);
        }

        [Fact]
        public async Task Run_IsTheDefault_AndGoesToThePlayerNamed()
        {
            await Run(new { Panel = "BattleMap_token", Command = "CreateToken", Player = " alice " });

            Assert.Equal("CreateToken", (string)Assert.Single(_alice).Data["command"]!);
            Assert.Empty(_bob);
        }

        [Fact]
        public async Task Event_GoesToEveryone_WithItsDataAsPayload()
        {
            await Run(new { Operation = "Event", EventName = "poll:changed", Data = "{}" });

            Assert.Equal("client_mediator_fire", Assert.Single(_alice).Command);
            Assert.Equal(("poll:changed", "{}"), ((string)_alice[0].Data["eventName"]!, (string)_alice[0].Data["payload"]!));
            Assert.Single(_bob);
        }

        [Fact]
        public async Task MissingFields_AreErrors()
        {
            await Assert.ThrowsAsync<ActionProcessException>(() => Run(new { Command = "x" }));
            await Assert.ThrowsAsync<ActionProcessException>(() => Run(new { Panel = "x" }));
            await Assert.ThrowsAsync<ActionProcessException>(() => Run(new { Operation = "Event" }));
        }
    }
}
