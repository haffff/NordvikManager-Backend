using Microsoft.EntityFrameworkCore;
using NordvikManager.Application.Mapping;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Services;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Domain.Entities.BattleMap;

namespace NordvikManager.Application.Commands.Properties.GetProperties
{
    public class GetPropertiesCommandHandler : HandlerBase<GetPropertiesCommand, List<PropertyDTO>>
    {
        private readonly IPermissionService permissionService;

        public GetPropertiesCommandHandler(IDbContext dbContext, IMapper mapper, IPermissionService permissionService) : base(dbContext, mapper)
        {
            this.permissionService = permissionService;
        }

        public async override Task<List<PropertyDTO>> Handle(GetPropertiesCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            if (!permissionService.CheckIfHasPermissions(request.Player, request.ParentID, Domain.Enums.Permission.Read))
            {
                return new List<PropertyDTO>();
            }
            IQueryable<PropertyModel> properties = null;

            if (request.Ids != null && request.Ids.Length > 0)
            {
                properties = dbContext.Properties.Where(x => request.Ids.Contains(x.Id));
            }
            else
            {
                properties = dbContext.Properties.Where(x => x.ParentID == request.ParentID);
            }
            if (request.PropertyName != null)
            {
                properties = properties.Where(x => x.Name == request.PropertyName);
            }
            // Not from what this context loaded before: another one may have changed it since (an
            // action keeps one context for all its steps, and its changes go through the lobby's).
            return properties.AsNoTracking().AsEnumerable().Select(x =>
            {
                var dto = mapper.Map<PropertyDTO>(x);
                if (x.IsProtected)
                    dto.Value = null;
                return dto;
            }).ToList();
        }
    }
}
