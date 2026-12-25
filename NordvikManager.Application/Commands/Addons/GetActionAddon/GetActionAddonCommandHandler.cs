using NordvikManager.Application.ActionTemplates;
using NordvikManager.Application.Generic.Handlers;
using NordvikManager.Application.Mapping;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Addons.GetActionAddon
{
    internal class GetActionAddonCommandHandler : HandlerBase<GetActionAddonCommand, string?>
    {
        public GetActionAddonCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<string?> Handle(GetActionAddonCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            // The key only (an addon's actions are its Actions relation).
            var addon = await dbContext.Addons
                .Where(a => a.Actions!.Any(x => x.Id == request.ActionId))
                .Select(a => a.Key)
                .FirstOrDefaultAsync(cancellationToken);
            if (addon != null)
                return addon;

            // Made from an addon's template: that addon's network limits it.
            var source = await dbContext.Actions
                .Where(a => a.Id == request.ActionId)
                .Select(a => a.Source)
                .FirstOrDefaultAsync(cancellationToken);
            return ActionSource.OfAddon(source)?.AddonKey;
        }
    }
}
