using NordvikManager.Application.Commands.BattleMap;
using NordvikManager.Application.Commands.BattleMap.GetGame;
using NordvikManager.Application.Commands.Layouts.AssignLayout;
using NordvikManager.Application.Commands.Layouts.GetLayouts;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Entities;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Enums;
using Moq;

namespace NordvikManager.Application.UnitTests.Commands.Layouts
{
    // A player's own layout: the one they get on joining in place of the game's default.
    public class AssignLayoutCommandHandlerTests : HandlerTestBase
    {
        private AssignLayoutCommandHandler Handler() => new(Db, Mapper);

        private readonly Guid aliceId = Guid.NewGuid();

        private (GameModel game, LayoutModel main, LayoutModel gm) Seed()
        {
            var game = BuildGame();
            game.MasterId = PlayerId;
            Db.Players.Add(new PlayerModel { Id = aliceId, Name = "Alice", Game = game });
            var main = new LayoutModel { Id = Guid.NewGuid(), Name = "Players", Value = "{\"p\":1}", Default = true, GameModelId = game.Id, Game = game };
            var gm = new LayoutModel { Id = Guid.NewGuid(), Name = "GM", Value = "{\"gm\":1}", GameModelId = game.Id, Game = game };
            Db.Layouts.AddRange(main, gm);
            Db.SaveChanges();
            return (game, main, gm);
        }

        private Task<CommandResponse> Assign(Guid gameId, Guid playerId, Guid? layoutId, PlayerDTO? by = null) =>
            Handler().Handle(new AssignLayoutCommand { Player = by ?? Player(), GameID = gameId, PlayerId = playerId, LayoutId = layoutId }, CancellationToken.None);

        private Task<GetGameCommandResponse> Join(Guid gameId, Guid playerId) =>
            new GetGameCommandHandler(Db, Mapper).Handle(new GetGameCommand { GameID = gameId, PlayerID = playerId }, CancellationToken.None);

        [Fact]
        public async Task TheAssignedPlayerGetsTheirLayout_TheOthersTheDefault()
        {
            var (game, _, gm) = Seed();

            Assert.Equal(CommandResponse.Ok, await Assign(game.Id, PlayerId, gm.Id));

            Assert.Equal("GM", (await Join(game.Id, PlayerId)).DefaultLayout!.Name);
            Assert.Equal("Players", (await Join(game.Id, aliceId)).DefaultLayout!.Name);
        }

        [Fact]
        public async Task Null_PutsThePlayerBackOnTheDefault()
        {
            var (game, _, gm) = Seed();
            await Assign(game.Id, aliceId, gm.Id);

            Assert.Equal(CommandResponse.Ok, await Assign(game.Id, aliceId, null));
            Assert.Equal(CommandResponse.NoChange, await Assign(game.Id, aliceId, null));

            Assert.Equal("Players", (await Join(game.Id, aliceId)).DefaultLayout!.Name);
        }

        [Fact]
        public async Task ARemovedLayout_ReadsAsTheDefault()
        {
            var (game, _, gm) = Seed();
            await Assign(game.Id, aliceId, gm.Id);
            Db.Layouts.Remove(gm);
            Db.SaveChanges();

            Assert.Equal("Players", (await Join(game.Id, aliceId)).DefaultLayout!.Name);
        }

        [Fact]
        public async Task TheLayoutList_SaysWhoGetsEachLayout()
        {
            var (game, main, gm) = Seed();
            await Assign(game.Id, PlayerId, gm.Id);
            await Assign(game.Id, aliceId, gm.Id);

            foreach (var flat in new[] { true, false })
            {
                var layouts = await new GetLayoutsCommandHandler(Db, Mapper).Handle(
                    new GetLayoutsCommand { GameID = game.Id, Player = Player(), Flat = flat }, CancellationToken.None);
                Assert.Equal(new[] { PlayerId, aliceId }.OrderBy(x => x), layouts.Single(l => l.Id == gm.Id).PlayerIds!.OrderBy(x => x));
                Assert.Empty(layouts.Single(l => l.Id == main.Id).PlayerIds!);
            }
        }

        [Fact]
        public async Task WithoutEditOnTheGame_IsRefused()
        {
            var (game, _, gm) = Seed();
            PermissionsMock.Setup(p => p.CheckIfHasPermissions(aliceId, It.IsAny<NordvikManager.Domain.Entities.Interfaces.IEntity>(), Permission.Edit))
                .Returns(false);

            await Assert.ThrowsAsync<PermissionException>(() => Assign(game.Id, aliceId, gm.Id, new PlayerDTO { Id = aliceId }));
        }

        [Fact]
        public async Task ALayoutOrPlayerOfAnotherGame_IsNotFound()
        {
            var (game, _, gm) = Seed();
            var other = OtherGame();
            var foreign = new LayoutModel { Id = Guid.NewGuid(), Name = "X", Value = "{}", GameModelId = other.Id, Game = other };
            var stranger = new PlayerModel { Id = Guid.NewGuid(), Name = "Bob", Game = other };
            Db.Players.Add(stranger);
            Db.Layouts.Add(foreign);
            Db.SaveChanges();

            await Assert.ThrowsAsync<ResourceNotFoundException>(() => Assign(game.Id, aliceId, foreign.Id));
            await Assert.ThrowsAsync<ResourceNotFoundException>(() => Assign(game.Id, stranger.Id, gm.Id));
        }
    }
}
