using NordvikManager.Application.Mapping;
using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Player.UnbanUser
{
    internal class UnbanUserCommandHandler : HandlerBase<UnbanUserCommand, CommandResponse>
    {
        public UnbanUserCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<CommandResponse> Handle(UnbanUserCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            var banned = await dbContext.BannedUsers
                .FirstOrDefaultAsync(b => b.CentralServerUserId == request.CentralUserId, cancellationToken);

            if (banned == null) throw WrongArgumentsException.Because("This user is not banned");

            dbContext.BannedUsers.Remove(banned);
            dbContext.SaveChanges();

            return CommandResponse.Ok;
        }
    }
}
