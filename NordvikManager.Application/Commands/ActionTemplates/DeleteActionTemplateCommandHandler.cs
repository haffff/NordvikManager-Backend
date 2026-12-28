using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Guards;
using NordvikManager.Application.Mapping;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.ActionTemplates
{
    internal class DeleteActionTemplateCommandHandler : HandlerBase<DeleteActionTemplateCommand, bool>
    {
        public DeleteActionTemplateCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<bool> Handle(DeleteActionTemplateCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            Guard.Argument(!string.IsNullOrEmpty(request.UserId), nameof(request.UserId));

            // Only their own: an addon's go with the addon.
            var template = await dbContext.ActionTemplates.FirstOrDefaultAsync(t => t.Id == request.Id && t.UserId == request.UserId, cancellationToken);
            Guard.NotFound(template, "Action template", request.Id);
            dbContext.ActionTemplates.Remove(template);
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
    }
}
