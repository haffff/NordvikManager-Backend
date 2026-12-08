using NordvikManager.Application.DataTransferObjects.ServerSettings;
using NordvikManager.Application.Mapping;
using NordvikManager.Infrastructure.Interfaces;

namespace NordvikManager.Application.Commands.ServerSettings
{
    internal class SetMcpServerSettingsCommandHandler : HandlerBase<SetMcpServerSettingsCommand, ServerSettingsDTO>
    {
        private readonly ServerSettingsView settings;

        public SetMcpServerSettingsCommandHandler(IDbContext dbContext, IMapper mapper, ServerSettingsView settings) : base(dbContext, mapper)
        {
            this.settings = settings;
        }

        public override async Task<ServerSettingsDTO> Handle(SetMcpServerSettingsCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            settings.ThrowIfLocked();
            settings.Store.Update(s =>
            {
                s.Mcp.Enabled = request.Enabled ?? s.Mcp.Enabled;
                s.Mcp.GmOnly = request.GmOnly ?? s.Mcp.GmOnly;
            });
            return settings.ToDto();
        }
    }
}
