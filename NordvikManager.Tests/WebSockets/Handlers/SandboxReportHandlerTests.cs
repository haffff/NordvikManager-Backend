using NordvikManager.Application.Commands.Card.GetCard;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;
using NordvikManager.Services;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using NordvikManager.WebSockets.Handlers;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.WebSockets.Handlers
{
    // A card's sandbox block, reported by a player's client, goes to the game's event log once.
    public class SandboxReportHandlerTests
    {
        private readonly Mock<IMediator> _mediator = new();
        private readonly Mock<ILobbyService> _lobbies = new();
        private readonly GameLobby _lobby;
        private readonly Guid _cardId = Guid.NewGuid();
        private readonly PlayerDTO _player = new() { Id = Guid.NewGuid(), Name = "Alice" };
        private readonly SandboxReportHandler _handler;

        public SandboxReportHandlerTests()
        {
            var provider = new Mock<IServiceProvider>();
            provider.Setup(p => p.GetService(typeof(IActionProcessingService)))
                    .Returns(new Mock<IActionProcessingService>().Object);
            provider.Setup(p => p.GetService(typeof(IEnumerable<IWebSocketHandler>)))
                    .Returns(new List<IWebSocketHandler>());
            provider.Setup(p => p.GetService(typeof(IMediator))).Returns(_mediator.Object);
            var scope = new Mock<IServiceScope>();
            scope.Setup(s => s.ServiceProvider).Returns(provider.Object);
            var scopeFactory = new Mock<IServiceScopeFactory>();
            scopeFactory.Setup(f => f.CreateScope()).Returns(scope.Object);

            _lobby = new GameLobby(scopeFactory.Object)
            {
                GameId = Guid.NewGuid(),
                SystemPlayer = new PlayerDTO { Id = Guid.NewGuid(), Name = "System" },
            };
            _lobbies.Setup(l => l.GetLobby(_lobby.GameId)).Returns(_lobby);
            _mediator.Setup(m => m.Send(It.Is<GetCardCommand>(c => c.Id == _cardId), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new CardDto { Id = _cardId, Name = "Hero", AddonKey = "roll20compat" });
            var services = new Mock<IServiceProvider>();
            services.Setup(p => p.GetService(typeof(ILobbyService))).Returns(_lobbies.Object);
            _handler = new SandboxReportHandler(_mediator.Object, services.Object);
        }

        private WebSocketCommand Report(object cardId = null, string origin = "https://s3.amazonaws.com", string directive = "img-src") =>
            new()
            {
                Command = WebSocketCommandNames.SandboxBlocked,
                GameId = _lobby.GameId,
                Data = JObject.FromObject(new { cardId = (cardId ?? _cardId).ToString(), origin, directive }),
            };

        private List<NordvikManager.Models.GameEventEntry> Entries() => _lobby.EventLog.GetEntries().ToList();

        [Fact]
        public async Task Handle_LogsAWarningForTheSenderOnly_ValidReport()
        {
            var cmd = Report();

            var result = await _handler.Handle(cmd, _player);

            Assert.Equal(CommandResponse.Ok, result);
            Assert.True(cmd.OnlyToSender);
            var entry = Assert.Single(Entries());
            Assert.Equal(("Warning", "Addon", "Alice"), (entry.Level, entry.Category, entry.Player));
            Assert.Contains("\"Hero\"", entry.Message);
            Assert.Contains("an image from https://s3.amazonaws.com", entry.Message);
        }

        [Fact]
        public async Task Handle_LogsOnce_SameReportTwice()
        {
            await _handler.Handle(Report(), _player);
            var again = await _handler.Handle(Report(origin: "HTTPS://S3.amazonaws.com"), _player);

            Assert.Equal(CommandResponse.NoChange, again);
            Assert.Single(Entries());
        }

        [Fact]
        public async Task Handle_LogsAgain_OtherDirective()
        {
            await _handler.Handle(Report(), _player);
            await _handler.Handle(Report(directive: "font-src"), _player);

            Assert.Equal(2, Entries().Count);
        }

        [Theory]
        [InlineData("https://evil.example/path?x=<b>", "img-src")]
        [InlineData("javascript:alert(1)", "img-src")]
        [InlineData("https://s3.amazonaws.com", "anything-goes")]
        [InlineData("https://s3.amazonaws.com", "")]
        public async Task Handle_Refuses_BadOriginOrDirective(string origin, string directive)
        {
            var result = await _handler.Handle(Report(origin: origin, directive: directive), _player);

            Assert.Equal(CommandResponse.WrongArguments, result);
            Assert.Empty(Entries());
        }

        [Fact]
        public async Task Handle_Refuses_CardThePlayerCannotRead()
        {
            var other = Guid.NewGuid();
            _mediator.Setup(m => m.Send(It.Is<GetCardCommand>(c => c.Id == other), It.IsAny<CancellationToken>()))
                     .ThrowsAsync(new UnauthorizedAccessException());

            var result = await _handler.Handle(Report(cardId: other), _player);

            Assert.Equal(CommandResponse.WrongArguments, result);
            Assert.Empty(Entries());
        }

        [Fact]
        public async Task Handle_Refuses_CardIdNotAGuid()
        {
            var result = await _handler.Handle(Report(cardId: "nope"), _player);

            Assert.Equal(CommandResponse.WrongArguments, result);
        }

        [Fact]
        public async Task Handle_ReturnsNull_OtherCommand()
        {
            var cmd = Report();
            cmd.Command = WebSocketCommandNames.CmdChatPush;

            Assert.Null(await _handler.Handle(cmd, _player));
            Assert.False(cmd.OnlyToSender);
        }
    }
}
