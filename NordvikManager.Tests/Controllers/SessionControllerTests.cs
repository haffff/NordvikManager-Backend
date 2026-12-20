using NordvikManager.Application.Commands.Game.GetGameCentralSessionId;
using NordvikManager.Application.Commands.Game.GameExists;
using NordvikManager.Application.Commands.Game.GetGameSessionDetails;
using NordvikManager.Application.Commands.Game.Player.GetPlayer;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Controllers;
using NordvikManager.Domain.Entities.Auth;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebRTC;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Moq;
using NordvikManager.Services.Implementations;
using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.Controllers
{
    public class SessionControllerTests
    {
        private readonly Mock<IMediator> _mediator = new();
        private readonly Mock<IWebRTCSessionService> _webRtcSession = new();
        private readonly Mock<ICentralServerService> _central = new();
        private readonly Guid _gameId = Guid.NewGuid();

        public SessionControllerTests()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetPlayerCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new GetPlayerCommandResponse { Player = new PlayerDTO { Id = Guid.NewGuid(), Name = "GM", IsOwner = true } });
            _mediator.Setup(m => m.Send(It.IsAny<GameExistsCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(true);
            _mediator.Setup(m => m.Send(It.IsAny<GetGameCentralSessionIdCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync("central-session-1");
            _mediator.Setup(m => m.Send(It.IsAny<GetSystemPlayerCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new PlayerDTO { Id = Guid.NewGuid(), Name = "System" });
            _mediator.Setup(m => m.Send(It.IsAny<GetGameSessionDetailsCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new GetGameSessionDetailsResult { Name = "Game" });
        }

        private SessionController CreateController(LobbyRegistry? registry = null)
        {
            var controller = new SessionController(
                _mediator.Object,
                registry ?? new LobbyRegistry(),
                _webRtcSession.Object,
                LobbyScopeFactory(),
                _central.Object);

            var httpContext = new DefaultHttpContext();
            httpContext.Items["User"] = new User { Id = "gm-id", UserName = "gm" };
            httpContext.Request.Headers.Cookie = $"CentralToken={ValidCentralToken()}";
            controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
            return controller;
        }

        // GameLobby resolves these from its own scope on construction
        // (same setup as PlaylistControllerTests.MakeLobby).
        private static IServiceScopeFactory LobbyScopeFactory()
        {
            var provider = new Mock<IServiceProvider>();
            provider.Setup(p => p.GetService(typeof(IActionProcessingService)))
                    .Returns(new Mock<IActionProcessingService>().Object);
            provider.Setup(p => p.GetService(typeof(IEnumerable<NordvikManager.WebSockets.Handlers.IWebSocketHandler>)))
                    .Returns(new List<NordvikManager.WebSockets.Handlers.IWebSocketHandler>());

            var scope = new Mock<IServiceScope>();
            scope.Setup(s => s.ServiceProvider).Returns(provider.Object);

            var scopeFactory = new Mock<IServiceScopeFactory>();
            scopeFactory.Setup(f => f.CreateScope()).Returns(scope.Object);
            return scopeFactory.Object;
        }

        private static string ValidCentralToken()
        {
            var key = new SymmetricSecurityKey(new byte[32]);
            var token = new JwtSecurityToken(
                expires: DateTime.UtcNow.AddMinutes(15),
                signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        [Fact]
        public async Task StartSession_ReturnsConflictWithCentralMessage_WhenCentralRejectsGm()
        {
            const string message = "Your NordvikManager server is outdated (protocol 1, minimum 2). Please update it to start a session.";
            _webRtcSession.Setup(s => s.StartSessionAsync(_gameId, "central-session-1", It.IsAny<string>()))
                          .ThrowsAsync(new SignalingAuthException(message));

            var result = await CreateController().StartSession(_gameId);

            var conflict = Assert.IsType<ConflictObjectResult>(result);
            var error = conflict.Value!.GetType().GetProperty("error")!.GetValue(conflict.Value);
            Assert.Equal(message, error);
        }

        [Fact]
        public async Task StartSession_ReturnsConflictWithCentralMessage_WhenCentralRefusesTheGame()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetGameCentralSessionIdCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync((string?)null);
            _mediator.Setup(m => m.Send(It.IsAny<GetGameSessionDetailsCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new GetGameSessionDetailsResult { Name = "Game" });
            _central.Setup(c => c.CreateSessionAsync(It.IsAny<string>(), It.IsAny<GameItemDTO>()))
                    .ThrowsAsync(new CentralGameRefusedException("An account can have 20 games."));

            var conflict = Assert.IsType<ConflictObjectResult>(await CreateController().StartSession(_gameId));

            Assert.Equal("An account can have 20 games.", conflict.Value!.GetType().GetProperty("error")!.GetValue(conflict.Value));
        }

        // Players read the cover image from the Central Server's session list, before
        // any WebRTC connection exists, so it has to go along when the session is made.
        [Fact]
        public async Task StartSession_CreatesCentralSessionWithCoverImage_WhenGameHasNone()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetGameCentralSessionIdCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync((string?)null);
            _mediator.Setup(m => m.Send(It.IsAny<GetGameSessionDetailsCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new GetGameSessionDetailsResult { Name = "Game", Image = "data:image/png;base64,aGk=" });
            _central.Setup(c => c.CreateSessionAsync(It.IsAny<string>(), It.IsAny<GameItemDTO>()))
                    .ReturnsAsync("central-session-2");

            await CreateController().StartSession(_gameId);

            _central.Verify(c => c.CreateSessionAsync(It.IsAny<string>(),
                It.Is<GameItemDTO>(g => g.Image == "data:image/png;base64,aGk=")), Times.Once);
        }

        // Starting an existing session refreshes its listing on the Central Server, so a
        // cover image set or changed since the session was made reaches players too.
        [Fact]
        public async Task StartSession_UpdatesTheCentralListing_WhenSessionExists()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetGameSessionDetailsCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new GetGameSessionDetailsResult { Name = "Game", Summary = "S", Description = "D", Image = "data:image/png;base64,aGk=", IsPublic = true });

            await CreateController().StartSession(_gameId);

            _central.Verify(c => c.UpdateSessionAsync(It.IsAny<string>(), "central-session-1",
                It.Is<GameItemDTO>(g => g.Name == "Game" && g.ShortDescription == "S" && g.LongDescription == "D"
                    && g.Image == "data:image/png;base64,aGk=" && g.IsPublic)), Times.Once);
            _central.Verify(c => c.CreateSessionAsync(It.IsAny<string>(), It.IsAny<GameItemDTO>()), Times.Never);
        }

        [Fact]
        public async Task StartSession_StillStarts_WhenUpdatingTheListingFails()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetGameSessionDetailsCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new GetGameSessionDetailsResult { Name = "Game" });
            _central.Setup(c => c.UpdateSessionAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<GameItemDTO>()))
                    .ReturnsAsync(CentralSessionUpdate.Failed);
            _webRtcSession.Setup(s => s.StartSessionAsync(_gameId, "central-session-1", It.IsAny<string>()))
                          .Returns(Task.CompletedTask);

            var result = await CreateController().StartSession(_gameId);

            Assert.IsType<OkObjectResult>(result);
        }

        // Central signaling only admits members as players; a player who joined this game on
        // the GM server never joined it on Central, so starting the game joins them there.
        [Fact]
        public async Task StartSession_JoinsTheUserToTheCentralSession_WithTheGamePassword()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetGameSessionDetailsCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new GetGameSessionDetailsResult { Name = "Game", PasswordRequired = true, Password = "pw" });

            await CreateController().StartSession(_gameId);

            _central.Verify(c => c.JoinSessionAsync(It.IsAny<string>(), "central-session-1", "pw"), Times.Once);
        }

        [Fact]
        public async Task StartSession_JoinsTheUser_EvenWhenTheSessionIsAlreadyRunning()
        {
            var registry = new LobbyRegistry();
            registry.Games.TryAdd(_gameId, new GameLobby(LobbyScopeFactory()) { GameId = _gameId });
            _webRtcSession.Setup(s => s.IsConnected(_gameId)).Returns(true);
            _mediator.Setup(m => m.Send(It.IsAny<GetGameSessionDetailsCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new GetGameSessionDetailsResult { Name = "Game" });
            var controller = CreateController(registry);

            var result = await controller.StartSession(_gameId);

            Assert.IsType<OkObjectResult>(result);
            _central.Verify(c => c.JoinSessionAsync(It.IsAny<string>(), "central-session-1", null), Times.Once);
            _webRtcSession.Verify(s => s.StartSessionAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task StartSession_MakesANewCentralSession_WhenCentralExpiredTheOldOne()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetGameSessionDetailsCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new GetGameSessionDetailsResult { Name = "Game" });
            _central.Setup(c => c.UpdateSessionAsync(It.IsAny<string>(), "central-session-1", It.IsAny<GameItemDTO>()))
                    .ReturnsAsync(CentralSessionUpdate.Missing);
            _central.Setup(c => c.CreateSessionAsync(It.IsAny<string>(), It.IsAny<GameItemDTO>()))
                    .ReturnsAsync("central-session-2");

            await CreateController().StartSession(_gameId);

            _webRtcSession.Verify(s => s.StartSessionAsync(_gameId, "central-session-2", It.IsAny<string>()), Times.Once);
            _central.Verify(c => c.JoinSessionAsync(It.IsAny<string>(), "central-session-2", It.IsAny<string?>()), Times.Once);
        }

        // Making the Central session makes its owner, who may then connect as GM from anywhere;
        // only the game's GM (or the server's local admin) may do that.
        [Theory]
        [InlineData(false)] // the game never had a Central session
        [InlineData(true)]  // Central expired or deleted it
        public async Task StartSession_ByAPlayerWhoIsNotTheGm_NeverMakesTheCentralSession(bool hadOne)
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetPlayerCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new GetPlayerCommandResponse { Player = new PlayerDTO { Id = Guid.NewGuid(), Name = "Alice", IsOwner = false } });
            _mediator.Setup(m => m.Send(It.IsAny<GetGameCentralSessionIdCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(hadOne ? "central-session-1" : null);
            _central.Setup(c => c.UpdateSessionAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<GameItemDTO>()))
                    .ReturnsAsync(CentralSessionUpdate.Missing);

            var result = await CreateController().StartSession(_gameId);

            var conflict = Assert.IsType<ConflictObjectResult>(result);
            Assert.Contains("GM", conflict.Value!.GetType().GetProperty("error")!.GetValue(conflict.Value) as string);
            _central.Verify(c => c.CreateSessionAsync(It.IsAny<string>(), It.IsAny<GameItemDTO>()), Times.Never);
            _webRtcSession.Verify(s => s.StartSessionAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task StartSession_ByTheLocalAdmin_MayMakeTheCentralSession()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetPlayerCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new GetPlayerCommandResponse { Player = new PlayerDTO { Id = Guid.NewGuid(), Name = "Admin", IsOwner = false } });
            _mediator.Setup(m => m.Send(It.IsAny<GetGameCentralSessionIdCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync((string?)null);
            _central.Setup(c => c.CreateSessionAsync(It.IsAny<string>(), It.IsAny<GameItemDTO>())).ReturnsAsync("central-session-2");
            var controller = CreateController();
            controller.HttpContext.Items["User"] = new User { Id = "admin-id", UserName = "admin", IsLocalAdmin = true };

            await controller.StartSession(_gameId);

            _central.Verify(c => c.CreateSessionAsync(It.IsAny<string>(), It.IsAny<GameItemDTO>()), Times.Once);
        }

        [Fact]
        public async Task StartSession_ReturnsOk_WhenSignalingStarts()
        {
            _webRtcSession.Setup(s => s.StartSessionAsync(_gameId, "central-session-1", It.IsAny<string>()))
                          .Returns(Task.CompletedTask);

            var result = await CreateController().StartSession(_gameId);

            Assert.IsType<OkObjectResult>(result);
        }
    }
}
