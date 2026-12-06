using NordvikManager.Application.Commands.Chat.RemoveMessages;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Entities.Chat;
using NordvikManager.Domain.Entities.Security;
using NordvikManager.Domain.Enums;

namespace NordvikManager.Application.UnitTests.Commands.Chat
{
    // The GM (and co-GMs, Edit on the game) clean up the chat: one message or all of it,
    // with the messages' permission rows; never another game's messages.
    public class RemoveMessagesCommandHandlerTests : SqliteHandlerTestBase
    {
        private readonly Guid gameId = Guid.NewGuid();
        private readonly Guid otherGameId = Guid.NewGuid();
        private readonly Guid coGmId = Guid.NewGuid();
        private readonly Guid playerOnlyId = Guid.NewGuid();
        private readonly Guid firstId = Guid.NewGuid();
        private readonly Guid secondId = Guid.NewGuid();
        private readonly Guid otherGameMessageId = Guid.NewGuid();

        // PlayerId (from the base) owns the game.
        public RemoveMessagesCommandHandlerTests()
        {
            using var seed = SeedContext();
            seed.Games.AddRange(
                new GameModel
                {
                    Id = gameId, Name = "Campaign", MasterId = PlayerId, SystemPlayerId = Guid.NewGuid(),
                    Players = new List<PlayerModel>
                    {
                        new PlayerModel { Id = PlayerId, Name = "GM" },
                        new PlayerModel { Id = coGmId, Name = "Co" },
                        new PlayerModel { Id = playerOnlyId, Name = "Alice" },
                    },
                },
                new GameModel { Id = otherGameId, Name = "Other", MasterId = PlayerId, SystemPlayerId = Guid.NewGuid() });
            seed.Messages.AddRange(
                Message(firstId, gameId, "hello"),
                Message(secondId, gameId, "psst"),
                Message(otherGameMessageId, otherGameId, "elsewhere"));
            seed.Permissions.AddRange(
                Row(gameId, PlayerId, Permission.All),
                Row(gameId, coGmId, Permission.Read | Permission.Edit),
                Row(gameId, playerOnlyId, Permission.Read),
                Row(otherGameId, PlayerId, Permission.All),
                Row(firstId, Guid.Empty, Permission.Read, all: true),
                Row(secondId, playerOnlyId, Permission.Read),
                Row(otherGameMessageId, Guid.Empty, Permission.Read, all: true));
            seed.SaveChanges();
        }

        private static MessageModel Message(Guid id, Guid game, string text) =>
            new() { Id = id, GameId = game, PlayerId = Guid.NewGuid(), Content = text, Created = DateTime.UtcNow };

        private static PermissionModel Row(Guid model, Guid player, Permission permission, bool all = false) =>
            new() { Id = Guid.NewGuid(), ModelID = model, PlayerID = player, Permission = permission, All = all };

        private Task<CommandResponse> Remove(Guid by, Guid? messageId = null) =>
            new RemoveMessagesCommandHandler(Db, Mapper).Handle(
                new RemoveMessagesCommand { GameID = gameId, Player = new PlayerDTO { Id = by }, MessageId = messageId }, CancellationToken.None);

        private List<Guid> MessagesLeft() => SeedContext().Messages.Select(m => m.Id).ToList();
        private List<Guid> PermissionRowsOf(params Guid[] ids) => SeedContext().Permissions.Where(p => ids.Contains(p.ModelID)).Select(p => p.ModelID).ToList();

        [Fact]
        public async Task Handle_DeletesOneMessageAndItsPermissions_WhenTheGmNamesIt()
        {
            Assert.Equal(CommandResponse.Ok, await Remove(PlayerId, secondId));

            Assert.Equal(new[] { firstId, otherGameMessageId }.OrderBy(x => x), MessagesLeft().OrderBy(x => x));
            Assert.Empty(PermissionRowsOf(secondId));
            Assert.Single(PermissionRowsOf(firstId));
        }

        [Fact]
        public async Task Handle_ClearsTheWholeChatOfThisGameOnly_WithoutAMessageId()
        {
            Assert.Equal(CommandResponse.Ok, await Remove(PlayerId));

            Assert.Equal(new[] { otherGameMessageId }, MessagesLeft());
            Assert.Empty(PermissionRowsOf(firstId, secondId));
            Assert.Single(PermissionRowsOf(otherGameMessageId));
        }

        [Fact]
        public async Task Handle_IsAllowed_ForACoGm()
        {
            Assert.Equal(CommandResponse.Ok, await Remove(coGmId));

            Assert.Equal(new[] { otherGameMessageId }, MessagesLeft());
        }

        [Fact]
        public async Task Handle_Refuses_APlayerWhoCantEditTheGame()
        {
            await Assert.ThrowsAsync<PermissionException>(() => Remove(playerOnlyId));
            await Assert.ThrowsAsync<PermissionException>(() => Remove(playerOnlyId, firstId));

            Assert.Equal(3, MessagesLeft().Count);
        }

        [Fact]
        public async Task Handle_ReturnsNoChange_ForAMessageOfAnotherGame()
        {
            Assert.Equal(CommandResponse.NoChange, await Remove(PlayerId, otherGameMessageId));

            Assert.Contains(otherGameMessageId, MessagesLeft());
        }
    }
}
