using NordvikManager.Application.Commands.Soundboard.GetSoundPlayback;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebRTC;
using NordvikManager.WebSockets;
using NordvikManager.Models;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // Covers the Sound action step, added so an action can trigger a
    // soundboard one-shot (e.g. "on crit, play horn") for everyone or a single player,
    // emitting the same sound_play / sound_stop event the soundboard panel does.
    public class SoundStepDefinitionsTests
    {
        private readonly Mock<IMediator> _mediator = new();
        private readonly SoundStepDefinition _play = new();
        private readonly SoundStepDefinition _stop = new();

        public SoundStepDefinitionsTests()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetSoundPlaybackCommand>(), It.IsAny<System.Threading.CancellationToken>()))
                     .ReturnsAsync(new SoundPlayback(1, Loop: false));
        }

        private static ActionStep MakeStep(string type, string resourceId, string player = null) =>
            new ActionStep
            {
                Type = "Sound",
                Data = JObject.FromObject(new { Operation = type, ResourceId = resourceId, Player = player }),
            };

        private static Mock<IPlayerConnection> AddPlayer(GameLobby lobby, out PlayerDTO player, string name = "Alice")
        {
            player = new PlayerDTO { Id = Guid.NewGuid(), Name = name };
            var conn = new Mock<IPlayerConnection>();
            conn.Setup(c => c.SendMessageToPlayer(It.IsAny<object>())).ReturnsAsync(true);
            lobby.ConnectedPlayers[player] = new List<IPlayerConnection> { conn.Object };
            return conn;
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("not-a-guid")]
        [InlineData(null)]
        public async Task PlaySound_InvalidResourceId_Throws(string? resourceId)
        {
            await Assert.ThrowsAsync<ActionProcessException>(() =>
                _play.Execute(_mediator.Object, new(), TestLobby.Create(), MakeStep("Play", resourceId)));
        }

        [Fact]
        public async Task PlaySound_NoPlayer_BroadcastsSoundPlayWithResourceId()
        {
            var lobby = TestLobby.Create();
            var conn = AddPlayer(lobby, out _);
            var resourceId = Guid.NewGuid();

            await _play.Execute(_mediator.Object, new(), lobby, MakeStep("Play", resourceId.ToString()));

            conn.Verify(c => c.SendMessageToPlayer(It.Is<WebSocketCommand>(cmd =>
                cmd.Command == "sound_play" &&
                (Guid)cmd.Data["resourceId"] == resourceId)), Times.Once);
        }

        [Fact]
        public async Task PlaySound_TargetedPlayer_OnlyThatPlayerReceivesIt()
        {
            var lobby = TestLobby.Create();
            var aliceConn = AddPlayer(lobby, out var alice, "Alice");
            var bobConn = AddPlayer(lobby, out _, "Bob");

            await _play.Execute(_mediator.Object, new(), lobby,
                MakeStep("Play", Guid.NewGuid().ToString(), player: "Alice"));

            aliceConn.Verify(c => c.SendMessageToPlayer(It.IsAny<object>()), Times.Once);
            bobConn.Verify(c => c.SendMessageToPlayer(It.IsAny<object>()), Times.Never);
        }

        [Fact]
        public async Task PlaySound_UnknownPlayer_Throws()
        {
            var lobby = TestLobby.Create();
            AddPlayer(lobby, out _, "Alice");

            await Assert.ThrowsAsync<ActionProcessException>(() =>
                _play.Execute(_mediator.Object, new(), lobby,
                    MakeStep("Play", Guid.NewGuid().ToString(), player: "Nobody")));
        }

        [Fact]
        public async Task StopSound_NoPlayer_BroadcastsSoundStopWithResourceId()
        {
            var lobby = TestLobby.Create();
            var conn = AddPlayer(lobby, out _);
            var resourceId = Guid.NewGuid();

            await _stop.Execute(_mediator.Object, new(), lobby, MakeStep("Stop", resourceId.ToString()));

            conn.Verify(c => c.SendMessageToPlayer(It.Is<WebSocketCommand>(cmd =>
                cmd.Command == "sound_stop" &&
                (Guid)cmd.Data["resourceId"] == resourceId)), Times.Once);
        }

        [Fact]
        public async Task StopSound_InvalidResourceId_Throws()
        {
            await Assert.ThrowsAsync<ActionProcessException>(() =>
                _stop.Execute(_mediator.Object, new(), TestLobby.Create(), MakeStep("Stop", "nope")));
        }

        [Theory]
        [InlineData(null, 1)]
        [InlineData("Alice", 0)]
        public async Task StopAll_StopsEverySound_ForEveryoneOrOnePlayer(string? player, int bobHears)
        {
            var lobby = TestLobby.Create();
            var alice = AddPlayer(lobby, out _, "Alice");
            var bob = AddPlayer(lobby, out _, "Bob");

            await _stop.Execute(_mediator.Object, new(), lobby, MakeStep("StopAll", null!, player));

            alice.Verify(c => c.SendMessageToPlayer(It.Is<WebSocketCommand>(cmd => cmd.Command == "sound_stop_all")), Times.Once);
            bob.Verify(c => c.SendMessageToPlayer(It.IsAny<object>()), Times.Exactly(bobHears));
        }

        [Fact]
        public void DataFields_DeclareEditorPickerTypes()
        {
            static string UiType(Type t, string prop) =>
                t.GetProperty(prop)!.GetCustomAttribute<UITypeAttribute>()?.Type;

            Assert.Equal("audioresourceid", UiType(_play.DataType, "ResourceId"));
            Assert.Equal("audioresourceid", UiType(_stop.DataType, "ResourceId"));
            Assert.Equal("playerid", UiType(_play.DataType, "Player"));
            Assert.Equal("playerid", UiType(_stop.DataType, "Player"));
        }
    }
}
