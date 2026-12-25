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
using NordvikManager.Application.Exceptions;

namespace NordvikManager.Application.Commands.ActionTemplates
{
    internal class ImportActionTemplatesCommandHandler : HandlerBase<ImportActionTemplatesCommand, List<string>>
    {
        public const int MaxPerUser = 200;

        public ImportActionTemplatesCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<List<string>> Handle(ImportActionTemplatesCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            Guard.Argument(!string.IsNullOrEmpty(request.UserId), nameof(request.UserId));

            // Whoever runs a game keeps templates; a player has no use for them.
            var game = await dbContext.Games.FirstOrDefaultAsync(g => g.Id == request.GameId, cancellationToken);
            Guard.NotFound(game, "Game", request.GameId);
            game.ThrowIfNoPermission(request.Player.Id ?? default, Permission.Edit);

            var given = ActionTemplateFile.ParseMany(request.Json ?? string.Empty);
            if (given.Count == 0)
                throw WrongArgumentsException.Because("There is no template in the file.");
            var twice = given.GroupBy(t => t.Key).FirstOrDefault(g => g.Count() > 1);
            if (twice != null)
                throw WrongArgumentsException.Because($"Two templates in the file have the key '{twice.Key}'.");

            var mine = await dbContext.ActionTemplates.Where(t => t.UserId == request.UserId).ToListAsync(cancellationToken);
            var replaced = mine.Where(t => given.Any(g => g.Key == t.Key)).ToList();
            if (mine.Count - replaced.Count + given.Count > MaxPerUser)
                throw WrongArgumentsException.Because($"You can keep at most {MaxPerUser} templates of your own.");

            foreach (var template in replaced)
                dbContext.ActionTemplates.Remove(template);
            foreach (var template in given)
            {
                template.UserId = request.UserId;
                dbContext.ActionTemplates.Add(template);
            }
            await dbContext.SaveChangesAsync(cancellationToken);
            return given.Select(t => t.Name).ToList();
        }
    }
}
