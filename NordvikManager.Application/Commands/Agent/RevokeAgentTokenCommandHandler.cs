using NordvikManager.Application.Mapping;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Agent
{
    internal class RevokeAgentTokenCommandHandler : HandlerBase<RevokeAgentTokenCommand, bool>
    {
        public RevokeAgentTokenCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<bool> Handle(RevokeAgentTokenCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            if (string.IsNullOrEmpty(request.User?.Id))
                return false;

            var token = await dbContext.AgentTokens
                .FirstOrDefaultAsync(t => t.Id == request.Id && t.CentralUserId == request.User.Id, cancellationToken);
            if (token == null || token.Revoked)
                return false;

            token.Revoked = true;
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
    }
}
