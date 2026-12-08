using NordvikManager.Application.Commands.Player.BanUser;
using NordvikManager.Application.Commands.Player.GetBannedUsers;
using NordvikManager.Application.Commands.Player.UnbanUser;
using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Entities;

namespace NordvikManager.Application.UnitTests.Commands.Player
{
    // A ban deletes the user's players, so the GM's dialog can only offer an unban from the
    // list of banned users.
    public class BannedUsersCommandHandlerTests : HandlerTestBase
    {
        private List<BannedUserDTO> Banned() =>
            new GetBannedUsersCommandHandler(Db, Mapper).Handle(new GetBannedUsersCommand(), CancellationToken.None).Result;

        [Fact]
        public void GetBannedUsers_ListsEveryBan_NewestFirst()
        {
            Db.BannedUsers.Add(new BannedUserModel { CentralServerUserId = "old", BannedAt = new DateTime(2026, 1, 1) });
            Db.BannedUsers.Add(new BannedUserModel { CentralServerUserId = "new", BannedAt = new DateTime(2026, 6, 1) });
            Db.SaveChanges();

            Assert.Equal(new[] { "new", "old" }, Banned().Select(b => b.CentralServerUserId));
        }

        [Fact]
        public async Task BannedUser_IsListed_UntilUnbanned()
        {
            await new BanUserCommandHandler(Db, Mapper).Handle(new BanUserCommand { CentralUserId = "central-1" }, CancellationToken.None);
            Assert.Equal("central-1", Assert.Single(Banned()).CentralServerUserId);

            await new UnbanUserCommandHandler(Db, Mapper).Handle(new UnbanUserCommand { CentralUserId = "central-1" }, CancellationToken.None);
            Assert.Empty(Banned());
        }

        [Fact]
        public async Task Unban_OfAUserWhoIsNotBanned_SaysSo()
        {
            var error = await Assert.ThrowsAsync<WrongArgumentsException>(() =>
                new UnbanUserCommandHandler(Db, Mapper).Handle(new UnbanUserCommand { CentralUserId = "nobody" }, CancellationToken.None));

            Assert.Equal("This user is not banned", error.Message);
        }
    }
}
