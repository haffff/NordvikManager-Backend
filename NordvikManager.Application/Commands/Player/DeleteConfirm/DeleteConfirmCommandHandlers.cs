using NordvikManager.Application.Mapping;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;

namespace NordvikManager.Application.Commands.Player.DeleteConfirm
{
    internal static class SkippedDeleteConfirms
    {
        public const int MaxPrefixes = 200;
        public const int MaxPrefixLength = 100;

        public static List<string> Read(PlayerModel? player)
        {
            if (string.IsNullOrWhiteSpace(player?.SkipDeleteConfirmFor))
                return new List<string>();
            try { return JsonConvert.DeserializeObject<List<string>>(player.SkipDeleteConfirmFor) ?? new List<string>(); }
            catch (JsonException) { return new List<string>(); }
        }
    }

    internal class GetSkippedDeleteConfirmsCommandHandler : HandlerBase<GetSkippedDeleteConfirmsCommand, List<string>>
    {
        public GetSkippedDeleteConfirmsCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper) { }

        public override async Task<List<string>> Handle(GetSkippedDeleteConfirmsCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            var player = await dbContext.Players.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == request.PlayerId && p.Game.Id == request.GameId, cancellationToken);
            return SkippedDeleteConfirms.Read(player);
        }
    }

    internal class SetSkipDeleteConfirmCommandHandler : HandlerBase<SetSkipDeleteConfirmCommand, CommandResponse>
    {
        public SetSkipDeleteConfirmCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper) { }

        public override async Task<CommandResponse> Handle(SetSkipDeleteConfirmCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            var prefix = request.Prefix?.Trim() ?? string.Empty;
            if (prefix.Length > SkippedDeleteConfirms.MaxPrefixLength)
                return CommandResponse.WrongArguments;

            var player = await dbContext.Players
                .FirstOrDefaultAsync(p => p.Id == request.PlayerId && p.Game.Id == request.GameId, cancellationToken);
            if (player == null)
                return CommandResponse.WrongArguments;

            var skipped = SkippedDeleteConfirms.Read(player);
            var has = skipped.Contains(prefix, StringComparer.Ordinal);
            if (has == request.Skip)
                return CommandResponse.NoChange;
            if (request.Skip)
            {
                if (skipped.Count >= SkippedDeleteConfirms.MaxPrefixes)
                    return CommandResponse.WrongArguments;
                skipped.Add(prefix);
            }
            else
                skipped.RemoveAll(p => p == prefix);

            player.SkipDeleteConfirmFor = skipped.Count == 0 ? null : JsonConvert.SerializeObject(skipped);
            await dbContext.SaveChangesAsync(cancellationToken);
            return CommandResponse.Ok;
        }
    }
}
