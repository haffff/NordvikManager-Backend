using NordvikManager.Application.Commands.BattleMap;
using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Commands.TurnOrder;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebRTC;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Newtonsoft.Json.Linq;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // Turn order steps change the order as System through the lobby's turnorder_* command
    // (ITurnOrderService), so everyone (and the hooks) hear of it as of a player's change.
    public class TurnOrderStepDefinitionsTests
    {
        private sealed class RecordingConnection : IPlayerConnection
        {
            public List<WebSocketCommand> Sent { get; } = new();
            public Task<bool> SendMessageToPlayer(object message) { if (message is WebSocketCommand c) Sent.Add(c); return Task.FromResult(true); }
        }

        private readonly Mock<IMediator> _mediator = new();
        private readonly GameLobby _lobby;
        private readonly RecordingConnection _everyone = new();
        private readonly Guid _mapId = Guid.NewGuid();
        private readonly Guid _added = Guid.NewGuid();
        private readonly List<TurnOrderCommand> _sent = new();

        public TurnOrderStepDefinitionsTests()
        {
            _mediator.Setup(m => m.Send(It.IsAny<TurnOrderCommand>(), It.IsAny<CancellationToken>()))
                     .Callback<IRequest<(CommandResponse, TurnOrderNotice?)>, CancellationToken>((c, _) => _sent.Add((TurnOrderCommand)c))
                     .ReturnsAsync(() => (CommandResponse.Ok, new TurnOrderNotice { MapId = _mapId, Round = 1, TurnChanged = true, AddedEntryIds = new() { _added } }));
            var scopes = new ServiceCollection()
                .AddSingleton(_mediator.Object)
                .AddSingleton(new Mock<IActionProcessingService>().Object)
                .AddScoped<NordvikManager.WebSockets.Handlers.IWebSocketHandler, NordvikManager.WebSockets.Handlers.TurnOrderHandler>()
                .BuildServiceProvider()
                .GetRequiredService<IServiceScopeFactory>();
            _lobby = new GameLobby(scopes) { GameId = Guid.NewGuid(), SystemPlayer = new PlayerDTO { Id = Guid.NewGuid(), Name = "System" } };
            _lobby.ConnectedPlayers[new PlayerDTO { Id = Guid.NewGuid(), Name = "Player" }] = new List<IPlayerConnection> { _everyone };
        }

        private async Task<Dictionary<string, object>> Run(object data, Dictionary<string, object> variables = null)
        {
            var step = new TurnOrderStepDefinition(TurnOrder);
            variables ??= new Dictionary<string, object>();
            await step.Execute(_mediator.Object, variables, _lobby, new ActionStep { Type = step.Value, Data = JObject.FromObject(data) });
            return variables;
        }

        private static readonly ITurnOrderService TurnOrder = new TurnOrderService();

        private TurnOrderCommand Sent => Assert.Single(_sent);

        [Fact]
        public async Task Next_AdvancesAsSystem_AndTellsEveryone()
        {
            await Run(new { Operation = "Next", MapId = _mapId.ToString() });

            Assert.Equal((TurnOrderOperation.Advance, 1), (Sent.Operation, Sent.Direction));
            Assert.Equal((_lobby.GameId, _mapId), (Sent.GameId, Sent.MapId));
            Assert.Same(_lobby.SystemPlayer, Sent.Player);
            var told = Assert.Single(_everyone.Sent);
            Assert.Equal(WebSocketCommandNames.TurnOrderAdvance, told.Command);
            Assert.True(told.Data["turnChanged"]!.Value<bool>());
        }

        [Fact]
        public async Task Previous_StepsBack()
        {
            await Run(new { Operation = "Previous", MapId = _mapId.ToString() });

            Assert.Equal((TurnOrderOperation.Advance, -1), (Sent.Operation, Sent.Direction));
        }

        [Fact]
        public async Task Add_AddsAnEntry_AndOutputsItsId()
        {
            var token = Guid.NewGuid();

            var variables = await Run(new { Operation = "Add", MapId = _mapId.ToString(), ElementId = token.ToString(), Initiative = "17", Hidden = "true", Output = "entry" });

            var entry = Assert.Single(Sent.Entries!);
            Assert.Equal((token, 17.0, true), (entry.ElementId!.Value, entry.Initiative!.Value, entry.Hidden!.Value));
            Assert.Equal(_added.ToString(), variables["entry"]);
        }

        [Fact]
        public async Task Initiative_ForAToken_CanSortAfterwards()
        {
            var token = Guid.NewGuid();

            await Run(new { Operation = "Initiative", MapId = _mapId.ToString(), ElementId = token.ToString(), Initiative = "12.5", Sort = "true" });

            Assert.Equal((TurnOrderOperation.Update, (Guid?)token, 12.5, true), (Sent.Operation, Sent.ElementId, Sent.Initiative!.Value, Sent.SortAfter));
        }

        [Fact]
        public async Task Get_OutputsTheState()
        {
            var state = new TurnOrderDto { MapId = _mapId, Round = 3 };
            _mediator.Setup(m => m.Send(It.IsAny<GetTurnOrderCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(state);

            var variables = await Run(new { Operation = "Get", MapId = _mapId.ToString(), Result = "order" });

            Assert.Equal(3, JObject.FromObject(variables["order"])["Round"]!.Value<int>());
        }

        // A player's client sends the map they are looking at; several views are no longer an error.
        [Fact]
        public async Task NoMapId_UsesTheMapThePlayerIsLookingAt()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetBattleMapsCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new List<BattleMapDto> { new() { Id = Guid.NewGuid(), MapId = Guid.NewGuid() }, new() { Id = Guid.NewGuid(), MapId = Guid.NewGuid() } });

            await Run(new { Operation = "Sort", MapId = "" }, new Dictionary<string, object> { ["mapId"] = _mapId.ToString() });

            Assert.Equal(_mapId, Sent.MapId);
        }

        [Fact]
        public async Task NoMapId_UsesTheGamesOnlyBattleMap()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetBattleMapsCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new List<BattleMapDto> { new() { Id = Guid.NewGuid(), MapId = _mapId } });

            await Run(new { Operation = "Sort", MapId = "" });

            Assert.Equal((TurnOrderOperation.Sort, _mapId), (Sent.Operation, Sent.MapId));
        }

        [Fact]
        public async Task InvalidNumbers_AreReported()
        {
            var ex = await Assert.ThrowsAsync<ActionProcessException>(() =>
                Run(new { Operation = "Add", MapId = _mapId.ToString(), Name = "Lair", Initiative = "fast" }));
            Assert.Contains("'Initiative'", ex.Message);
        }

        [Theory]
        [InlineData("true", true)]
        [InlineData("", false)]
        public async Task Reset_ClearsOnlyWhenAsked(string clear, bool expected)
        {
            await Run(new { Operation = "Reset", MapId = _mapId.ToString(), Clear = clear });

            Assert.Equal((TurnOrderOperation.Reset, expected), (Sent.Operation, Sent.Clear));
        }

        [Fact]
        public async Task Remove_NeedsAnEntryOrAToken()
        {
            var ex = await Assert.ThrowsAsync<ActionProcessException>(() => Run(new { Operation = "Remove", MapId = _mapId.ToString() }));
            Assert.Equal("TurnOrder: give an 'EntryId' or an 'ElementId'.", ex.Message);
        }

        [Fact]
        public async Task Get_NeedsAResult()
        {
            var ex = await Assert.ThrowsAsync<ActionProcessException>(() => Run(new { Operation = "Get", MapId = _mapId.ToString() }));
            Assert.Contains("'Result' is required", ex.Message);
        }
    }
}
