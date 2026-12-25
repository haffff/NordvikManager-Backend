using Microsoft.EntityFrameworkCore;
using NordvikManager.Application.Mapping;
using NordvikManager.Infrastructure.Interfaces;

namespace NordvikManager.Application.Commands.Resources.FindContentResources
{
    internal class FindContentResourcesCommandHandler : HandlerBase<FindContentResourcesCommand, Dictionary<string, Guid>>
    {
        public FindContentResourcesCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<Dictionary<string, Guid>> Handle(FindContentResourcesCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            var ids = request.ContentIds.ToList();
            var found = await dbContext.Resources
                .Where(r => r.GameId == request.GameId && r.CentralContentId != null && ids.Contains(r.CentralContentId))
                .Select(r => new { r.Id, r.CentralContentId })
                .ToListAsync(cancellationToken);
            // Twice in the game (an import, two clicks at once): any of them.
            return found.GroupBy(r => r.CentralContentId!).ToDictionary(g => g.Key, g => g.First().Id);
        }
    }
}
