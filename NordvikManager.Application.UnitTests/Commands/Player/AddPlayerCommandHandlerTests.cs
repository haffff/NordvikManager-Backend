using NordvikManager.Application.Commands.BattleMap;
using NordvikManager.Domain.Entities.Auth;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace NordvikManager.Application.UnitTests.Commands.Player
{
    // Every joining player used to be named "Player".
    public class AddPlayerCommandHandlerTests : HandlerTestBase
    {
        private AddPlayerCommandHandler Handler() =>
            new(Db, Mapper, new Mock<IMediator>().Object, NullLogger<AddPlayerCommandHandler>.Instance);

        private string NameOfNewPlayer(User user)
        {
            var game = BuildGame();
            var id = Handler().Handle(new AddPlayerCommand { GameID = game.Id, User = user, SkipPasswordCheck = true }, CancellationToken.None).Result;
            using var check = SeedContext();
            return check.Players.Find(id!.Value)!.Name;
        }

        [Fact]
        public void Handle_NewPlayer_IsNamedAfterTheirUsername()
        {
            Assert.Equal("alice", NameOfNewPlayer(new User { Id = "central-1", UserName = "alice" }));
        }

        // A join without a user id must not take over a player without a Central account
        // (the system player, an agent player): it gets a new player.
        [Fact]
        public void Handle_UserWithoutAnId_NeverTakesOverAnAgentPlayer()
        {
            var game = BuildGame();
            var agent = new NordvikManager.Domain.Entities.BattleMap.PlayerModel { Id = Guid.NewGuid(), Name = "Narrator", IsAgent = true };
            Db.Players.Add(agent);
            game.Players.Add(agent);
            Db.SaveChanges();

            var id = Handler().Handle(new AddPlayerCommand { GameID = game.Id, User = new User { Id = null!, UserName = "ghost" }, SkipPasswordCheck = true }, CancellationToken.None).Result;

            Assert.NotEqual(agent.Id, id);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Handle_NoUsername_FallsBackToPlayer(string? userName)
        {
            Assert.Equal("Player", NameOfNewPlayer(new User { Id = "central-1", UserName = userName }));
        }
    }
}
