using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Guards;
using NordvikManager.Application.Mapping;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;
using NordvikManager.Application.ActionTemplates;

namespace NordvikManager.Application.Commands.ActionTemplates
{
    internal class GetActionTemplatesCommandHandler : HandlerBase<GetActionTemplatesCommand, List<ActionTemplateDto>>
    {
        public GetActionTemplatesCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<List<ActionTemplateDto>> Handle(GetActionTemplatesCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            var game = await dbContext.Games.FirstOrDefaultAsync(g => g.Id == request.GameId, cancellationToken);
            Guard.NotFound(game, "Game", request.GameId);
            game.ThrowIfNoPermission(request.Player.Id ?? default, Permission.Edit);

            var mine = request.UserId == null
                ? new List<ActionTemplateModel>()
                : await dbContext.ActionTemplates.AsNoTracking().Where(t => t.UserId == request.UserId).ToListAsync(cancellationToken);

            var addons = await dbContext.Games
                .Where(g => g.Id == request.GameId)
                .SelectMany(g => g.Addons)
                .Where(a => a.IsEnabled && a.ActionTemplates!.Any())
                .Include(a => a.ActionTemplates)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var result = Listed(mine, "mine").Concat(Listed(BuiltInActionTemplates.All, "builtin")).ToList();
            foreach (var addon in addons)
                foreach (var template in Listed(addon.ActionTemplates!, "addon"))
                {
                    template.AddonKey = addon.Key;
                    template.AddonName = addon.Name;
                    template.AddonNetwork = addon.Network == null ? null : new AddonNetworkDto { Hosts = addon.Network.Hosts, UserHosts = addon.Network.UserHosts };
                    result.Add(template);
                }
            return result.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private IEnumerable<ActionTemplateDto> Listed(IEnumerable<ActionTemplateModel> templates, string from) =>
            templates.Select(template =>
            {
                var dto = mapper.Map<ActionTemplateDto>(template);
                dto.From = from;
                return dto;
            });
    }
}
