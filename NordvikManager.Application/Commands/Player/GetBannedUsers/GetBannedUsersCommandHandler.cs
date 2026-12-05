using NordvikManager.Application.Mapping;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Player.GetBannedUsers
{
    // A ban deletes the user's players, so banned users are never in the player list: the
    // GM's dialog lists them from here to offer an unban.
    internal class GetBannedUsersCommandHandler : HandlerBase<GetBannedUsersCommand, List<BannedUserDTO>>
    {
        public GetBannedUsersCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<List<BannedUserDTO>> Handle(GetBannedUsersCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            var banned = await dbContext.BannedUsers.ToListAsync(cancellationToken);
            return banned
                .OrderByDescending(b => b.BannedAt)
                .Select(b => new BannedUserDTO { CentralServerUserId = b.CentralServerUserId, BannedAt = b.BannedAt })
                .ToList();
        }
    }
}
