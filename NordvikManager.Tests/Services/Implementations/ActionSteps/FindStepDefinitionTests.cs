using NordvikManager.Application.Commands.Actions.Find;
using NordvikManager.Application.Commands.BattleMap;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets;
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

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // Find: "the tokens" means the tokens of the map the player is looking at, unless the
    // action says otherwise; Near takes a point or a token; First gives one result.
    public class FindStepDefinitionTests
    {
        private readonly Mock<IMediator> _mediator = new();
        private readonly List<FindCommand> _finds = new();
        private readonly Guid _onlyViewMap = Guid.NewGuid();
        private List<BattleMapDto> _views;
        private readonly GameLobby _lobby;

        public FindStepDefinitionTests()
        {
            _views = new List<BattleMapDto> { new() { Id = Guid.NewGuid(), Name = "Table", MapId = _onlyViewMap } };
            _mediator.Setup(m => m.Send(It.IsAny<FindCommand>(), It.IsAny<CancellationToken>()))
                .Callback<IRequest<List<JObject>>, CancellationToken>((c, _) => _finds.Add((FindCommand)c))
                .ReturnsAsync(() => new List<JObject> { new JObject { ["id"] = "a" }, new JObject { ["id"] = "b" } });
            _mediator.Setup(m => m.Send(It.IsAny<GetBattleMapsCommand>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => _views);

            _lobby = TestLobby.Create();
        }

        private async Task<Dictionary<string, object>> Run(object data, Dictionary<string, object> variables = null)
        {
            variables ??= new Dictionary<string, object>();
            await new FindStepDefinition().Execute(_mediator.Object, variables, _lobby,
                new ActionStep { Type = "Find", Data = JObject.FromObject(data) });
            return variables;
        }

        // Near a card's id (%cardId%) finds nothing, as the card isn't on the map: say so instead.
        [Fact]
        public async Task NearACard_SaysToUseItsToken()
        {
            var card = Guid.NewGuid();
            _mediator.Setup(m => m.Send(It.IsAny<FindCommand>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((IRequest<List<JObject>> c, CancellationToken _) => ((FindCommand)c) is { What: "cards", Id: var id } && id == card
                    ? new List<JObject> { new() { ["id"] = card.ToString(), ["name"] = "Wizard" } }
                    : new List<JObject>());

            var e = await Assert.ThrowsAsync<ActionProcessException>(() =>
                Run(new { What = "tokens", Near = card.ToString(), Radius = "2", Output = "t" }, new Dictionary<string, object> { ["mapId"] = Guid.NewGuid().ToString() }));

            Assert.Contains("is a card", e.Message);
        }

        [Fact]
        public async Task NearAToken_FindingNothing_IsNoError()
        {
            _mediator.Setup(m => m.Send(It.IsAny<FindCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(new List<JObject>());

            var vars = await Run(new { What = "tokens", Near = Guid.NewGuid().ToString(), Radius = "2", Output = "t" }, new Dictionary<string, object> { ["mapId"] = Guid.NewGuid().ToString() });

            Assert.Empty((JArray)vars["t"]);
        }

        [Fact]
        public async Task Tokens_DefaultToTheMapThePlayerIsLookingAt()
        {
            var activeMap = Guid.NewGuid();

            await Run(new { What = "tokens", Output = "t" }, new Dictionary<string, object> { ["mapId"] = activeMap.ToString() });

            Assert.Equal(activeMap, _finds[0].MapId);
            Assert.Equal("tokens", _finds[0].What);
        }

        [Fact]
        public async Task Tokens_WithNoActiveMap_UseTheBattleMapViewsMap()
        {
            await Run(new { What = "tokens", Output = "t" });

            Assert.Equal(_onlyViewMap, _finds[0].MapId);
        }

        [Fact]
        public async Task Tokens_AllMaps_SearchesEveryMap()
        {
            await Run(new { What = "tokens", AllMaps = true, Output = "t" }, new Dictionary<string, object> { ["mapId"] = Guid.NewGuid().ToString() });

            Assert.Null(_finds[0].MapId);
        }

        [Fact]
        public async Task Near_TakesAPointVariableOrAToken()
        {
            await Run(new { What = "tokens", Near = "{\"x\": 150, \"y\": 125.5}", Radius = "4", Output = "t" });
            Assert.Equal(150, _finds[0].NearX);
            Assert.Equal(125.5, _finds[0].NearY);
            Assert.Equal(4, _finds[0].Radius);

            var token = Guid.NewGuid();
            await Run(new { What = "tokens", Near = token.ToString(), Radius = "2", Output = "t" });
            Assert.Equal(token, _finds[1].NearElementId);

            await Run(new { What = "tokens", Near = "10, 20", Radius = "1", Output = "t" });
            Assert.Equal(10, _finds[2].NearX);
            Assert.Equal(20, _finds[2].NearY);
        }

        // A token from Find or Request Targets (%target%) is a place too: its id is taken.
        [Fact]
        public async Task Near_TakesATokenObject()
        {
            var token = Guid.NewGuid();

            await Run(new { What = "tokens", Near = $"{{\"id\":\"{token}\",\"name\":\"Wizard\",\"x\":1,\"y\":2}}", Radius = "2", Output = "t" });

            Assert.Equal(token, _finds[0].NearElementId);
        }

        // Request Targets with Max 1 gives a list of one: that token is the place.
        [Fact]
        public async Task Near_TakesAListOfOneToken()
        {
            var token = Guid.NewGuid();

            await Run(new { What = "tokens", Near = $"[{{\"id\":\"{token}\",\"name\":\"Wizard\"}}]", Radius = "2", Output = "t" });

            Assert.Equal(token, _finds[0].NearElementId);
        }

        // The same area arguments as the markers: a cone from the caster toward a point or a token.
        [Fact]
        public async Task ACone_TowardAPointOrAToken()
        {
            var caster = Guid.NewGuid();
            var target = Guid.NewGuid();

            await Run(new { What = "tokens", Near = caster.ToString(), Shape = "cone", Radius = "3", Angle = "60", Toward = "{\"x\": 300, \"y\": 100}", Output = "t" });
            await Run(new { What = "tokens", Near = caster.ToString(), Shape = "Line", Radius = "6", Width = "2", Toward = target.ToString(), Output = "t" });

            Assert.Equal(("cone", 3.0, 60.0, 300.0, 100.0), (_finds[0].Shape, _finds[0].Radius!.Value, _finds[0].Angle!.Value, _finds[0].TowardX!.Value, _finds[0].TowardY!.Value));
            Assert.Equal(("line", 2.0, target), (_finds[1].Shape, _finds[1].Width!.Value, _finds[1].TowardElementId!.Value));
        }

        [Fact]
        public async Task ALineOrCone_NeedsToward()
        {
            await Assert.ThrowsAsync<NordvikManager.Application.Exceptions.ActionProcessException>(() =>
                Run(new { What = "tokens", Near = "1,2", Shape = "cone", Radius = "3", Output = "t" }));
        }

        [Fact]
        public async Task AnAreaShape_NeedsNear()
        {
            await Assert.ThrowsAsync<NordvikManager.Application.Exceptions.ActionProcessException>(() =>
                Run(new { What = "tokens", Shape = "rect", Width = "3", Height = "3", Output = "t" }));
        }

        [Fact]
        public async Task AnUnknownShape_IsAnError()
        {
            await Assert.ThrowsAsync<NordvikManager.Application.Exceptions.ActionProcessException>(() =>
                Run(new { What = "tokens", Near = "1,2", Shape = "hex", Radius = "3", Output = "t" }));
        }

        [Fact]
        public async Task Output_IsTheList_OrWithFirstOneItem()
        {
            var all = await Run(new { What = "cards", Output = "cards" });
            Assert.Equal(2, ((JArray)all["cards"]).Count);

            var first = await Run(new { What = "cards", First = true, Output = "card" });
            Assert.Equal("a", (string)((JObject)first["card"])["id"]);
        }

        [Fact]
        public async Task First_WithNothingFound_IsEmpty()
        {
            _mediator.Setup(m => m.Send(It.IsAny<FindCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(new List<JObject>());

            var vars = await Run(new { What = "cards", First = true, Output = "card" });

            Assert.Null(vars["card"]);
        }

        [Fact]
        public async Task BattleMaps_First_IsThePlayersView_ThenTheOnlyOrFirstOne()
        {
            var second = new BattleMapDto { Id = Guid.NewGuid(), Name = "Side", MapId = Guid.NewGuid() };
            _views = new List<BattleMapDto> { _views[0], second };

            var playersView = await Run(new { What = "battleMaps", First = true, Output = "bm" },
                new Dictionary<string, object> { ["battleMapId"] = second.Id.ToString() });
            Assert.Equal(second.Id, _finds[0].Id);

            await Run(new { What = "battleMaps", First = true, Output = "bm" });
            Assert.Equal(_views[0].Id, _finds[1].Id);

            // Asked for by a part of its name: the first of those, not the one on screen.
            await Run(new { What = "battleMaps", First = true, NameContains = "sid", Output = "bm" });
            Assert.Null(_finds[2].Id);
        }

        [Fact]
        public async Task UnknownKind_IsAnActionError()
        {
            await Assert.ThrowsAsync<NordvikManager.Application.Exceptions.ActionProcessException>(() => Run(new { What = "", Output = "x" }));
        }

        // ── Playlists: what is playing is the running game's, added to what the database has ──

        private readonly Guid _playing = Guid.NewGuid(), _paused = Guid.NewGuid(), _together = Guid.NewGuid(),
            _stopped = Guid.NewGuid(), _board = Guid.NewGuid(), _track = Guid.NewGuid();

        private void SomePlaylists()
        {
            JObject Playlist(Guid id, string kind = "music") => new() { ["id"] = id.ToString(), ["kind"] = kind };
            _mediator.Setup(m => m.Send(It.Is<FindCommand>(c => c.What == "playlists"), It.IsAny<CancellationToken>()))
                .Callback<IRequest<List<JObject>>, CancellationToken>((c, _) => _finds.Add((FindCommand)c))
                .ReturnsAsync(() => new List<JObject> { Playlist(_stopped), Playlist(_board, "soundboard"), Playlist(_paused), Playlist(_playing), Playlist(_together) });

            void Playback(Guid id, bool paused = false, PlaybackMode mode = PlaybackMode.Sequential) =>
                _lobby.ActivePlaylistPlaybacks[id] = new PlaylistPlaybackState
                {
                    PlaylistId = id, IsPaused = paused, Mode = mode, CurrentTrackIndex = 1,
                    TrackOrder = new List<Guid> { Guid.NewGuid(), _track },
                    TrackNames = new Dictionary<Guid, string> { [_track] = "Tavern" },
                };
            Playback(_playing);
            Playback(_paused, paused: true);
            Playback(_together, mode: PlaybackMode.Concurrent);
        }

        private string Named(string id) => id == _playing.ToString() ? "playing" : id == _paused.ToString() ? "paused"
            : id == _together.ToString() ? "together" : id == _stopped.ToString() ? "stopped" : "board";

        [Theory]
        [InlineData(null, "stopped,board,paused,playing,together")]
        [InlineData("any", "stopped,board,paused,playing,together")]
        [InlineData("Active", "paused,playing,together")]
        [InlineData("playing", "playing,together")]
        [InlineData("paused", "paused")]
        [InlineData("stopped", "stopped")]
        public async Task Playlists_ByState(string state, string expected)
        {
            SomePlaylists();

            var vars = await Run(new { What = "playlists", State = state, Output = "p" });

            Assert.Equal(expected, string.Join(",", ((JArray)vars["p"]).Select(p => Named((string)p["id"]))));
        }

        // The first playlist found is stopped: First must pick among those in the wanted state.
        [Fact]
        public async Task Playlists_FirstActive_WithItsCurrentTrack()
        {
            SomePlaylists();

            var playing = (JObject)(await Run(new { What = "playlists", State = "playing", First = true, Output = "p" }))["p"];

            Assert.Equal("playing", (string)playing["state"]);
            Assert.Equal(_track.ToString(), (string)playing["currentTrackId"]);
            Assert.Equal("Tavern", (string)playing["currentTrackName"]);
        }

        [Fact]
        public async Task Playlists_ConcurrentOrStopped_HaveNoCurrentTrack_AndASoundboardNoState()
        {
            SomePlaylists();

            var found = (JArray)(await Run(new { What = "playlists", Output = "p" }))["p"];
            JToken Of(Guid id) => found.Single(p => (string)p["id"] == id.ToString());

            Assert.Equal(JTokenType.Null, Of(_together)["currentTrackId"].Type);
            Assert.Equal(JTokenType.Null, Of(_stopped)["currentTrackId"].Type);
            Assert.Equal(JTokenType.Null, Of(_board)["state"].Type);
        }

        [Fact]
        public async Task Playlists_FirstActive_WhenNothingPlays_IsNothing()
        {
            SomePlaylists();
            _lobby.ActivePlaylistPlaybacks.Clear();

            Assert.Null((await Run(new { What = "playlists", State = "active", First = true, Output = "p" }))["p"]);
        }

        [Fact]
        public async Task Playlists_AreMusicUnlessAskedOrFoundById()
        {
            await Run(new { What = "playlists", Output = "p" });
            await Run(new { What = "playlists", Kind = "Soundboard", Output = "p" });
            await Run(new { What = "playlists", Kind = "any", Output = "p" });
            await Run(new { What = "playlists", Id = Guid.NewGuid().ToString(), Output = "p" });

            Assert.Equal(new PlaylistKind?[] { PlaylistKind.Music, PlaylistKind.Soundboard, null, null }, _finds.Select(f => f.PlaylistKind));
        }

        // Left from when What was tokens: hidden now, so it mustn't stop the action.
        [Fact]
        public async Task AreaFields_AreIgnored_ForKindsNotOnAMap()
        {
            await Run(new { What = "playlists", Shape = "cone", Near = Guid.NewGuid().ToString(), Output = "p" });

            Assert.Null(_finds[0].Shape);
            Assert.Null(_finds[0].NearElementId);
        }

        [Fact]
        public async Task Materials_PassTheirFilters()
        {
            await Run(new { What = "materials", Type = "Image", Key = " my.key ", NameContains = "map", Output = "m" });
            await Run(new { What = "materials", Type = "any", Output = "m" });

            Assert.Equal(("image", "my.key", "map"), (_finds[0].MaterialType, _finds[0].Key, _finds[0].NameContains));
            Assert.Null(_finds[1].MaterialType);
        }

        [Theory]
        [InlineData("playlists", "State", "loud")]
        [InlineData("playlists", "Kind", "songs")]
        [InlineData("materials", "Type", "picture")]
        public async Task UnknownChoice_SaysWhichThereAre(string what, string argument, string value)
        {
            var data = new JObject { ["What"] = what, [argument] = value, ["Output"] = "x" };

            var error = await Assert.ThrowsAsync<ActionProcessException>(() => Run(data));

            Assert.Contains($"'{argument}' must be one of", error.Message);
        }
    }
}
