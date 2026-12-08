using NordvikManager.Application.Commands.BattleMap;
using NordvikManager.Application.Commands.Game.Player.GetPlayer;
using NordvikManager.Application.Commands.Player.AddAgentPlayer;
using NordvikManager.Application.Commands.Player.GetDrivablePlayers;
using NordvikManager.Application.Commands.Player.RemovePlayer;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Entities.Auth;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Entities.Interfaces;
using NordvikManager.Domain.Enums;
using Moq;

namespace NordvikManager.Application.UnitTests.Commands.Player
{
    // Agent players: AI-driven players a GM adds. They act with their own permissions, and
    // only GMs (and the player the GM assigns) may drive them.
    public class AgentPlayerCommandHandlerTests : HandlerTestBase
    {
        private readonly Guid aliceId = Guid.NewGuid();
        private readonly GameModel game;

        public AgentPlayerCommandHandlerTests()
        {
            game = BuildGame();
            game.MasterId = PlayerId;
            var alice = new PlayerModel { Id = aliceId, Name = "Alice", CentralServerUserId = "central-alice" };
            Db.Players.Add(alice);
            game.Players.Add(alice);
            Db.SaveChanges();
            SwitchAi(game.Id, llms: true, aiPlayers: true);
            // MCP is opt in: on, as the server's owner turns it on.
            ServerSettings.Update(s => s.Mcp.Enabled = true);
            // Alice doesn't run the game: no Edit on it.
            PermissionsMock.Setup(p => p.CheckIfHasPermissions(aliceId, It.IsAny<IEntity>(), It.IsAny<Permission>())).Returns(false);
        }

        private PlayerDTO Gm() => Player();
        private PlayerDTO Alice() => new() { Id = aliceId, Name = "Alice" };

        private Task<PlayerDTO> Add(PlayerDTO by, string name, Guid? owner = null) =>
            new AddAgentPlayerCommandHandler(Db, Mapper).Handle(
                new AddAgentPlayerCommand { GameId = game.Id, Player = by, Name = name, OwnerPlayerId = owner }, CancellationToken.None);

        private Task<List<PlayerDTO>> Drivable(Guid playerId) =>
            new GetDrivablePlayersCommandHandler(Db, Mapper, ServerSettings).Handle(
                new GetDrivablePlayersCommand { GameId = game.Id, PlayerId = playerId }, CancellationToken.None);

        [Fact]
        public async Task Add_ByTheGm_MakesAnAgentPlayer_WithReadOnTheGame()
        {
            var agent = await Add(Gm(), "  Narrator ", owner: aliceId);

            Assert.True(agent.IsAgent);
            Assert.Equal("Narrator", agent.Name);
            Assert.Equal(aliceId, agent.AgentOwnerPlayerId);
            using var check = SeedContext();
            var stored = check.Players.Find(agent.Id!.Value)!;
            Assert.True(stored.IsAgent);
            Assert.Null(stored.CentralServerUserId);
            PermissionsMock.Verify(p => p.SetPermissions(agent.Id!.Value, It.IsAny<IEntity>(), Permission.Read), Times.Once);
        }

        [Fact]
        public async Task Add_ByAPlayerWhoDoesNotRunTheGame_IsRefused()
        {
            await Assert.ThrowsAsync<PermissionException>(() => Add(Alice(), "Sneaky"));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("Tester")] // the GM's name
        [InlineData("alice")]  // names compare case-insensitively
        public async Task Add_WithoutAName_OrATakenOne_IsRefused(string name)
        {
            await Assert.ThrowsAsync<WrongArgumentsException>(() => Add(Gm(), name));
        }

        [Fact]
        public async Task Add_WithAnOwnerWhoIsNotAHumanPlayerOfTheGame_IsRefused()
        {
            var narrator = await Add(Gm(), "Narrator");

            await Assert.ThrowsAsync<WrongArgumentsException>(() => Add(Gm(), "Echo", owner: narrator.Id));
            await Assert.ThrowsAsync<WrongArgumentsException>(() => Add(Gm(), "Ghost", owner: Guid.NewGuid()));
        }

        [Fact]
        public async Task Drivable_FollowsTheServersMcpSettings()
        {
            await Add(Gm(), "Familiar", owner: aliceId);

            ServerSettings.Update(s => s.Mcp.GmOnly = true);
            Assert.Empty(await Drivable(aliceId));
            Assert.NotEmpty(await Drivable(PlayerId));

            ServerSettings.Update(s => s.Mcp.Enabled = false);
            Assert.Empty(await Drivable(PlayerId));
        }

        [Fact]
        public async Task Drivable_GmGetsEveryAgent_PlayerOnlyTheirOwn_AgentNobody()
        {
            var narrator = await Add(Gm(), "Narrator");
            var familiar = await Add(Gm(), "Familiar", owner: aliceId);

            Assert.Equal(new[] { "Familiar", "Narrator", "Tester" }, (await Drivable(PlayerId)).Select(p => p.Name).OrderBy(n => n));
            Assert.Equal(new[] { "Alice", "Familiar" }, (await Drivable(aliceId)).Select(p => p.Name).OrderBy(n => n));
            Assert.Empty(await Drivable(narrator.Id!.Value));
            Assert.Empty(await Drivable(familiar.Id!.Value));
        }

        [Fact]
        public async Task AiPlayersOff_NoneCanBeAdded_NorPickedToDrive()
        {
            await Add(Gm(), "Narrator");
            SwitchAi(game.Id, llms: true, aiPlayers: false);

            var refused = await Assert.ThrowsAsync<WrongArgumentsException>(() => Add(Gm(), "Familiar"));
            Assert.Contains("AI players are switched off", refused.Message);
            Assert.Equal(new[] { "Tester" }, (await Drivable(PlayerId)).Select(p => p.Name));
        }

        [Fact]
        public async Task RemovingTheOwner_LeavesTheirAgentToTheGms()
        {
            var familiar = await Add(Gm(), "Familiar", owner: aliceId);

            await new RemovePlayerCommandHandler(Db, Mapper).Handle(
                new RemovePlayerCommand { GameID = game.Id, Player = Gm(), PlayerID = aliceId }, CancellationToken.None);

            using var check = SeedContext();
            var stored = check.Players.Find(familiar.Id!.Value)!;
            Assert.Null(stored.AgentOwnerPlayerId);
        }

        [Fact]
        public async Task GetPlayer_ForAUserWithoutAnId_FindsNobody_NotAnAgentPlayer()
        {
            await Add(Gm(), "Narrator");

            var found = await new GetPlayerCommandHandler(Db, Mapper).Handle(
                new GetPlayerCommand { GameID = game.Id, User = new User { Id = null!, UserName = "nobody" } }, CancellationToken.None);

            Assert.Null(found.Player);
        }
    }
}
