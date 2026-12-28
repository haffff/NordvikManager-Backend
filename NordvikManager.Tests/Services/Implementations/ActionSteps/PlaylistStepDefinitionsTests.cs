using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Services.Interfaces;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // Covers the Playlist step, which delegates to IPlaybackService so an action can drive
    // music the same way the Playlists panel does.
    public class PlaylistStepDefinitionsTests
    {
        private readonly Mock<IMediator> _mediator = new();
        private readonly Mock<IPlaybackService> _playback = new();

        private readonly PlaylistStepDefinition _step;

        public PlaylistStepDefinitionsTests()
        {
            _step = new PlaylistStepDefinition(_playback.Object);
        }

        private static ActionStep MakeStep(string operation, string playlistId) =>
            new ActionStep { Type = "Playlist", Data = JObject.FromObject(new { Operation = operation, PlaylistId = playlistId }) };

        [Theory]
        [InlineData("Play", "")]
        [InlineData("Play", "nope")]
        [InlineData("Play", null)]
        [InlineData("Pause", "")]
        [InlineData("Stop", "nope")]
        public async Task InvalidPlaylistId_Throws(string operation, string? playlistId)
        {
            await Assert.ThrowsAsync<ActionProcessException>(() =>
                _step.Execute(_mediator.Object, new(), TestLobby.Create(), MakeStep(operation, playlistId)));
        }

        [Fact]
        public async Task Play_ValidId_DelegatesToPlaybackServiceWithSystemPlayer()
        {
            var lobby = TestLobby.Create();
            var playlistId = Guid.NewGuid();
            _playback.Setup(p => p.PlayPlaylistAsync(_mediator.Object, lobby, lobby.SystemPlayer, playlistId))
                     .ReturnsAsync(CommandResponse.Ok);

            await _step.Execute(_mediator.Object, new(), lobby, MakeStep("", playlistId.ToString())); // empty: Play

            _playback.Verify(p => p.PlayPlaylistAsync(_mediator.Object, lobby, lobby.SystemPlayer, playlistId), Times.Once);
        }

        [Fact]
        public async Task Play_PlaybackReturnsNoResource_Throws()
        {
            var lobby = TestLobby.Create();
            _playback.Setup(p => p.PlayPlaylistAsync(It.IsAny<IMediator>(), It.IsAny<GameLobby>(), It.IsAny<PlayerDTO>(), It.IsAny<Guid>()))
                     .ReturnsAsync(CommandResponse.NoResource);

            await Assert.ThrowsAsync<ActionProcessException>(() =>
                _step.Execute(_mediator.Object, new(), lobby, MakeStep("Play", Guid.NewGuid().ToString())));
        }

        [Fact]
        public async Task Pause_ValidId_Delegates()
        {
            var lobby = TestLobby.Create();
            var playlistId = Guid.NewGuid();
            _playback.Setup(p => p.PausePlaylistAsync(It.IsAny<IMediator>(), It.IsAny<GameLobby>(), It.IsAny<PlayerDTO>(), It.IsAny<Guid>()))
                     .ReturnsAsync(CommandResponse.NoChange);

            await _step.Execute(_mediator.Object, new(), lobby, MakeStep("Pause", playlistId.ToString()));

            _playback.Verify(p => p.PausePlaylistAsync(_mediator.Object, lobby, lobby.SystemPlayer, playlistId), Times.Once);
        }

        [Fact]
        public async Task Stop_ValidId_Delegates()
        {
            var lobby = TestLobby.Create();
            var playlistId = Guid.NewGuid();
            _playback.Setup(p => p.StopPlaylistAsync(It.IsAny<IMediator>(), It.IsAny<GameLobby>(), It.IsAny<PlayerDTO>(), It.IsAny<Guid>()))
                     .ReturnsAsync(CommandResponse.Ok);

            await _step.Execute(_mediator.Object, new(), lobby, MakeStep("Stop", playlistId.ToString()));

            _playback.Verify(p => p.StopPlaylistAsync(_mediator.Object, lobby, lobby.SystemPlayer, playlistId), Times.Once);
        }

        [Theory]
        [InlineData("Next", false)]
        [InlineData("previous", true)]
        public async Task NextAndPrevious_ChangeThePlayingTrack(string operation, bool back)
        {
            var lobby = TestLobby.Create();
            var playlistId = Guid.NewGuid();
            lobby.ActivePlaylistPlaybacks[playlistId] = new PlaylistPlaybackState { PlaylistId = playlistId };
            _playback.Setup(p => p.ChangeTrackAsync(It.IsAny<IMediator>(), It.IsAny<GameLobby>(), It.IsAny<PlayerDTO>(), It.IsAny<Guid>(), It.IsAny<bool>(), null))
                     .ReturnsAsync(new TrackChangeResult());

            await _step.Execute(_mediator.Object, new(), lobby, MakeStep(operation, playlistId.ToString()));

            _playback.Verify(p => p.ChangeTrackAsync(_mediator.Object, lobby, lobby.SystemPlayer, playlistId, back, null), Times.Once);
        }

        [Fact]
        public async Task Next_WhenNotPlaying_Throws()
        {
            var ex = await Assert.ThrowsAsync<ActionProcessException>(() =>
                _step.Execute(_mediator.Object, new(), TestLobby.Create(), MakeStep("Next", Guid.NewGuid().ToString())));
            Assert.Contains("isn't playing", ex.Message);
        }

        [Fact]
        public void Definition_ExposesSoundCategoryMetadata()
        {
            Assert.Equal("Playlist", _step.Value);
            Assert.Equal("Sound", _step.Category);
            Assert.Equal(typeof(PlaylistStepData), _step.DataType);
        }
    }
}
