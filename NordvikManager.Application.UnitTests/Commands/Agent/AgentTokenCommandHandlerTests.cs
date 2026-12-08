using NordvikManager.Application.Commands.Agent;
using NordvikManager.Application.Commands.Game.DeleteGame;
using NordvikManager.Application.Commands.Game.RemoveGame;
using NordvikManager.Application.Commands.Player.AddAgentPlayer;
using NordvikManager.Application.DataTransferObjects.Agent;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Entities;
using NordvikManager.Domain.Entities.Auth;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Entities.Interfaces;
using NordvikManager.Domain.Enums;
using Moq;

namespace NordvikManager.Application.UnitTests.Commands.Agent
{
    // Agent tokens: what a user's own AI client connects to /mcp with, to act in one game as one
    // player they may drive. Checked again on every request.
    public class AgentTokenCommandHandlerTests : HandlerTestBase
    {
        private readonly Guid aliceId = Guid.NewGuid();
        private readonly GameModel game;
        private readonly User gm = new() { Id = "central-gm", UserName = "gm" };
        private readonly User alice = new() { Id = "central-alice", UserName = "alice" };

        public AgentTokenCommandHandlerTests()
        {
            game = BuildGame();
            game.MasterId = PlayerId;
            game.Players.Single(p => p.Id == PlayerId).CentralServerUserId = gm.Id;
            var alicePlayer = new PlayerModel { Id = aliceId, Name = "Alice", CentralServerUserId = alice.Id };
            Db.Players.Add(alicePlayer);
            game.Players.Add(alicePlayer);
            Db.SaveChanges();
            SwitchAi(game.Id, llms: true, aiPlayers: true);
            // MCP is opt in: on, as the server's owner turns it on.
            ServerSettings.Update(s => s.Mcp.Enabled = true);
            PermissionsMock.Setup(p => p.CheckIfHasPermissions(aliceId, It.IsAny<IEntity>(), It.IsAny<Permission>())).Returns(false);
        }

        private Task<PlayerDTO> AddAgent(string name, Guid? owner = null) =>
            new AddAgentPlayerCommandHandler(Db, Mapper).Handle(
                new AddAgentPlayerCommand { GameId = game.Id, Player = Player(), Name = name, OwnerPlayerId = owner }, CancellationToken.None);

        private Task<CreatedAgentTokenDTO> Create(User user, Guid? actAs = null, string? name = null, int? days = null) =>
            new CreateAgentTokenCommandHandler(Db, Mapper, ServerSettings).Handle(
                new CreateAgentTokenCommand { User = user, GameId = game.Id, ActAsPlayerId = actAs, Name = name, ExpiresInDays = days }, CancellationToken.None);

        private Task<AgentTokenIdentity?> Resolve(string token) =>
            new ResolveAgentTokenCommandHandler(Db, Mapper, ServerSettings).Handle(new ResolveAgentTokenCommand { Token = token }, CancellationToken.None);

        private Task<List<AgentTokenDTO>> List(User user) =>
            new GetAgentTokensCommandHandler(Db, Mapper).Handle(new GetAgentTokensCommand { User = user, GameId = game.Id }, CancellationToken.None);

        private Task<bool> Revoke(User user, Guid id) =>
            new RevokeAgentTokenCommandHandler(Db, Mapper).Handle(new RevokeAgentTokenCommand { User = user, Id = id }, CancellationToken.None);

        private void Change(Guid tokenId, Action<AgentTokenModel> change)
        {
            change(Db.AgentTokens.Find(tokenId)!);
            Db.SaveChanges();
        }

        [Fact]
        public async Task Create_ForTheirOwnPlayer_StoresOnlyTheHash_AndResolvesToThatPlayer()
        {
            var created = await Create(alice);

            Assert.StartsWith("nmat_", created.Token);
            Assert.Equal(aliceId, created.Info.ActAsPlayerId);
            Assert.Equal("AI as Alice", created.Info.Name);
            using (var check = SeedContext())
            {
                var stored = check.AgentTokens.Single();
                Assert.NotEqual(created.Token, stored.TokenHash);
                Assert.Equal(AgentTokens.Hash(created.Token), stored.TokenHash);
            }

            var identity = await Resolve(created.Token);

            Assert.NotNull(identity);
            Assert.Equal(game.Id, identity!.GameId);
            Assert.Equal(aliceId, identity.Player.Id);
            Assert.Equal("Alice", identity.OwnerName);
        }

        [Fact]
        public async Task Create_AsAnAgentPlayer_OnlyForThoseTheyDrive()
        {
            var familiar = await AddAgent("Familiar", owner: aliceId);
            var narrator = await AddAgent("Narrator");

            Assert.Equal(familiar.Id, (await Resolve((await Create(alice, familiar.Id)).Token))!.Player.Id);
            await Assert.ThrowsAsync<WrongArgumentsException>(() => Create(alice, narrator.Id));
            await Assert.ThrowsAsync<WrongArgumentsException>(() => Create(alice, PlayerId));
            // The GM drives every agent player.
            Assert.Equal(narrator.Id, (await Resolve((await Create(gm, narrator.Id)).Token))!.Player.Id);
        }

        [Fact]
        public async Task Tokens_FollowTheGamesAiSwitch_AndWorkAgainOnceItIsOn()
        {
            var token = (await Create(alice)).Token;

            SwitchAi(game.Id, llms: false, aiPlayers: true);
            Assert.Null(await Resolve(token));
            var refused = await Assert.ThrowsAsync<WrongArgumentsException>(() => Create(alice));
            Assert.Contains("AI is switched off", refused.Message);

            SwitchAi(game.Id, llms: true, aiPlayers: true);
            Assert.Equal(aliceId, (await Resolve(token))!.Player.Id);
        }

        [Fact]
        public async Task AgentPlayerTokens_StopWhenAiPlayersAreOff_TheUsersOwnDoNot()
        {
            var familiar = await AddAgent("Familiar", owner: aliceId);
            var asFamiliar = (await Create(alice, familiar.Id)).Token;
            var asAlice = (await Create(alice)).Token;

            SwitchAi(game.Id, llms: true, aiPlayers: false);

            Assert.Null(await Resolve(asFamiliar));
            Assert.NotNull(await Resolve(asAlice));
            await Assert.ThrowsAsync<WrongArgumentsException>(() => Create(alice, familiar.Id));
        }

        [Fact]
        public async Task AGame_WithoutTheSwitches_HasAiOff()
        {
            Db.Properties.RemoveRange(Db.Properties.Where(p => p.ParentID == game.Id));
            Db.SaveChanges();

            await Assert.ThrowsAsync<WrongArgumentsException>(() => Create(alice));
        }

        // Opt in, as every AI switch: a server whose owner never turned MCP on makes no tokens.
        [Fact]
        public async Task Mcp_IsOffUntilTheServersOwnerTurnsItOn()
        {
            Assert.False(new NordvikManager.Infrastructure.Services.Settings.ServerSettings().Mcp.Enabled);

            var untouched = new MemoryServerSettingsStore();
            var refused = await Assert.ThrowsAsync<WrongArgumentsException>(() =>
                new CreateAgentTokenCommandHandler(Db, Mapper, untouched).Handle(
                    new CreateAgentTokenCommand { User = gm, GameId = game.Id }, CancellationToken.None));
            Assert.Equal(McpAccess.Off, refused.Message);
        }

        [Fact]
        public async Task Tokens_FollowTheServersMcpSwitch_AndWorkAgainOnceItIsOn()
        {
            var token = (await Create(gm)).Token;

            ServerSettings.Update(s => s.Mcp.Enabled = false);
            Assert.Null(await Resolve(token));
            var refused = await Assert.ThrowsAsync<WrongArgumentsException>(() => Create(gm));
            Assert.Equal(McpAccess.Off, refused.Message);

            ServerSettings.Update(s => s.Mcp.Enabled = true);
            Assert.NotNull(await Resolve(token));
        }

        [Fact]
        public async Task McpGmOnly_StopsPlayersTokens_TheGmsWork()
        {
            var asAlice = (await Create(alice)).Token;
            var asGm = (await Create(gm)).Token;

            ServerSettings.Update(s => s.Mcp.GmOnly = true);

            Assert.Null(await Resolve(asAlice));
            Assert.NotNull(await Resolve(asGm));
            var refused = await Assert.ThrowsAsync<WrongArgumentsException>(() => Create(alice));
            Assert.Equal(McpAccess.GmOnly, refused.Message);
            Assert.NotNull(await Create(gm));
        }

        [Fact]
        public async Task McpAccess_SaysWhoMayConnect()
        {
            Task<McpAccessDTO> Access(User user) =>
                new GetMcpAccessCommandHandler(Db, Mapper, ServerSettings).Handle(new GetMcpAccessCommand { User = user, GameId = game.Id }, CancellationToken.None);

            Assert.True((await Access(alice)).Allowed);

            ServerSettings.Update(s => s.Mcp.GmOnly = true);
            var forAlice = await Access(alice);
            Assert.False(forAlice.Allowed);
            Assert.True(forAlice.GmOnly);
            Assert.Equal(McpAccess.GmOnly, forAlice.Reason);
            Assert.True((await Access(gm)).Allowed);

            ServerSettings.Update(s => s.Mcp.Enabled = false);
            Assert.Equal(McpAccess.Off, (await Access(gm)).Reason);
        }

        [Fact]
        public async Task Create_ForAUserWithoutAPlayerInTheGame_IsRefused()
        {
            await Assert.ThrowsAsync<PermissionException>(() => Create(new User { Id = "central-stranger" }));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(366)]
        public async Task Create_WithALifetimeOutOfRange_IsRefused(int days)
        {
            await Assert.ThrowsAsync<WrongArgumentsException>(() => Create(alice, days: days));
        }

        [Fact]
        public async Task Create_PastTheLimitOfWorkingTokens_IsRefused()
        {
            for (var i = 0; i < AgentTokens.MaxPerUserAndGame; i++)
                await Create(alice);

            await Assert.ThrowsAsync<WrongArgumentsException>(() => Create(alice));
            await Revoke(alice, (await List(alice))[0].Id);
            await Create(alice);
        }

        [Fact]
        public async Task Resolve_RefusesRevokedExpiredAndUnknownTokens()
        {
            var revoked = await Create(alice);
            var expired = await Create(alice, days: 1);
            Assert.True(await Revoke(alice, revoked.Info.Id));
            Change(expired.Info.Id, t => t.ExpiresAt = DateTime.UtcNow.AddMinutes(-1));

            Assert.Null(await Resolve(revoked.Token));
            Assert.Null(await Resolve(expired.Token));
            Assert.Null(await Resolve("nmat_" + new string('x', 43)));
            Assert.Null(await Resolve("not-a-token"));
        }

        [Fact]
        public async Task Resolve_RefusesABannedUsersToken()
        {
            var created = await Create(alice);
            Db.BannedUsers.Add(new BannedUserModel { CentralServerUserId = alice.Id });
            Db.SaveChanges();

            Assert.Null(await Resolve(created.Token));
        }

        [Fact]
        public async Task Resolve_RefusesAnAgentPlayerTheUserNoLongerDrives()
        {
            var familiar = await AddAgent("Familiar", owner: aliceId);
            var created = await Create(alice, familiar.Id);
            Db.Players.Find(familiar.Id!.Value)!.AgentOwnerPlayerId = null;
            Db.SaveChanges();

            Assert.Null(await Resolve(created.Token));
        }

        [Fact]
        public async Task Resolve_RecordsWhenTheTokenWasLastUsed()
        {
            var created = await Create(alice);

            await Resolve(created.Token);

            using var check = SeedContext();
            Assert.NotNull(check.AgentTokens.Single().LastUsedAt);
        }

        [Fact]
        public async Task ListAndRevoke_OnlyTheCallersOwnWorkingTokens()
        {
            var mine = await Create(alice, name: "Claude Desktop");
            var gms = await Create(gm);
            await Create(alice, days: 1);
            Change((await List(alice)).Single(t => t.Name != "Claude Desktop").Id, t => t.ExpiresAt = DateTime.UtcNow.AddMinutes(-1));

            var listed = Assert.Single(await List(alice));
            Assert.Equal("Claude Desktop", listed.Name);
            Assert.Equal("Alice", listed.ActAsPlayerName);

            Assert.False(await Revoke(alice, gms.Info.Id));
            Assert.NotNull(await Resolve(gms.Token));
            Assert.True(await Revoke(alice, mine.Info.Id));
            Assert.False(await Revoke(alice, mine.Info.Id));
            Assert.Empty(await List(alice));
        }

        [Fact]
        public async Task RemovingTheGame_DeletesItsTokens()
        {
            await Create(alice);

            await new RemoveGameCommandHandler(Db, Mapper).Handle(
                new RemoveGameCommand { GameID = game.Id, Player = Player(), AsLocalAdmin = true }, CancellationToken.None);

            using var check = SeedContext();
            Assert.Empty(check.AgentTokens);
        }
    }
}
