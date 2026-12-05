using NordvikManager.Application.DataTransferObjects.Assistant;
using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Mapping;
using NordvikManager.Domain.Entities;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Infrastructure.Services.Assistant;
using NordvikManager.Infrastructure.Services.Settings;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Assistant
{
    internal class GetGameAssistantSettingsCommandHandler : HandlerBase<GetGameAssistantSettingsCommand, GameAssistantSettingsDTO>
    {
        private readonly IServerSettingsStore store;

        public GetGameAssistantSettingsCommandHandler(IDbContext dbContext, IMapper mapper, IServerSettingsStore store) : base(dbContext, mapper)
        {
            this.store = store;
        }

        public override async Task<GameAssistantSettingsDTO> Handle(GetGameAssistantSettingsCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            var game = await dbContext.Games.FirstOrDefaultAsync(g => g.Id == request.GameId, cancellationToken)
                ?? throw new ResourceNotFoundException("Game not found.");
            game.ThrowIfNoPermission(request.Player?.Id ?? Guid.Empty, Permission.Read);

            var saved = await dbContext.AssistantSettings.FirstOrDefaultAsync(s => s.GameId == game.Id, cancellationToken)
                ?? new AssistantSettingsModel { GameId = game.Id };
            return ToDto(saved, store.Load().Assistant, game.IsRunBy(request.Player?.Id ?? Guid.Empty));
        }

        internal static GameAssistantSettingsDTO ToDto(AssistantSettingsModel saved, AssistantServerSettings server, bool canEdit) => new()
        {
            Enabled = saved.Enabled,
            Access = saved.Access,
            DailyLimitPerPlayer = saved.DailyLimitPerPlayer,
            ActAsPlayerId = saved.ActAsPlayerId,
            ServerConfigured = server.IsConfigured,
            Model = server.IsConfigured ? server.Model : null,
            CanEdit = canEdit,
        };
    }

    internal class SetGameAssistantSettingsCommandHandler : HandlerBase<SetGameAssistantSettingsCommand, GameAssistantSettingsDTO>
    {
        public const int MaxDailyLimit = 1000;
        private readonly IServerSettingsStore store;

        public SetGameAssistantSettingsCommandHandler(IDbContext dbContext, IMapper mapper, IServerSettingsStore store) : base(dbContext, mapper)
        {
            this.store = store;
        }

        public override async Task<GameAssistantSettingsDTO> Handle(SetGameAssistantSettingsCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            var game = await dbContext.Games.Include(g => g.Players).FirstOrDefaultAsync(g => g.Id == request.GameId, cancellationToken)
                ?? throw new ResourceNotFoundException("Game not found.");
            if (!game.IsRunBy(request.Player?.Id ?? Guid.Empty))
                throw new PermissionException(Permission.Edit);

            if (request.DailyLimitPerPlayer is < 0 or > MaxDailyLimit)
                throw WrongArgumentsException.Because($"The daily limit is 0 (none) to {MaxDailyLimit} questions.");
            if (!Enum.IsDefined(request.Access))
                throw WrongArgumentsException.Because("Unknown choice of who may ask.");
            if (request.ActAsPlayerId is Guid actAs && !game.Players.Any(p => p.Id == actAs && p.IsAgent))
                throw WrongArgumentsException.Because("The assistant can act only as one of this game's AI players.");

            var saved = await dbContext.AssistantSettings.FirstOrDefaultAsync(s => s.GameId == game.Id, cancellationToken);
            if (saved == null)
            {
                saved = new AssistantSettingsModel { GameId = game.Id };
                dbContext.AssistantSettings.Add(saved);
            }
            saved.Enabled = request.Enabled;
            saved.Access = request.Access;
            saved.DailyLimitPerPlayer = request.DailyLimitPerPlayer;
            saved.ActAsPlayerId = request.ActAsPlayerId;
            await dbContext.SaveChangesAsync(cancellationToken);

            return GetGameAssistantSettingsCommandHandler.ToDto(saved, store.Load().Assistant, true);
        }
    }

    internal class GetAssistantRunConfigCommandHandler : HandlerBase<GetAssistantRunConfigCommand, AssistantRunConfig?>
    {
        private readonly IServerSettingsStore store;

        public GetAssistantRunConfigCommandHandler(IDbContext dbContext, IMapper mapper, IServerSettingsStore store) : base(dbContext, mapper)
        {
            this.store = store;
        }

        public override async Task<AssistantRunConfig?> Handle(GetAssistantRunConfigCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            var server = store.Load().Assistant;
            if (!server.IsConfigured)
                return null;

            var game = await dbContext.Games.FirstOrDefaultAsync(g => g.Id == request.GameId, cancellationToken);
            if (game == null)
                return null;
            var saved = await dbContext.AssistantSettings.FirstOrDefaultAsync(s => s.GameId == game.Id, cancellationToken)
                ?? new AssistantSettingsModel { GameId = game.Id };

            return new AssistantRunConfig
            {
                Endpoint = EndpointOf(server),
                MaxToolRounds = server.MaxToolRounds,
                GameName = game.Name ?? string.Empty,
                Enabled = saved.Enabled,
                Access = saved.Access,
                DailyLimitPerPlayer = saved.DailyLimitPerPlayer,
                ActAsPlayerId = saved.ActAsPlayerId,
            };
        }

        internal static ChatModelEndpoint EndpointOf(AssistantServerSettings server) =>
            new(server.BaseUrl!, server.Model!, server.ApiKey, TimeSpan.FromSeconds(server.TimeoutSeconds));
    }
}
