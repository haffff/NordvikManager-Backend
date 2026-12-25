using MediatR;
using Microsoft.EntityFrameworkCore;
using NordvikManager.Application.Commands.TreeEntry.EnsureFolderPath;
using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Guards;
using NordvikManager.Application.Mapping;
using NordvikManager.Application.Services;
using NordvikManager.Domain.Entities;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Entities.Security;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;

namespace NordvikManager.Application.Commands.Card.PropertyPacks
{
    // Not AddCardCommand for each: that loads the whole folder tree every time, and a pack can
    // have hundreds of cards. What a card gets (properties, link, rights) is the same.
    internal class AddPropertyPackCommandHandler : HandlerBase<AddPropertyPackCommand, AddPropertyPackResult>
    {
        private readonly IMediator mediator;

        public AddPropertyPackCommandHandler(IDbContext dbContext, IMapper mapper, IMediator mediator) : base(dbContext, mapper)
        {
            this.mediator = mediator;
        }

        public override async Task<AddPropertyPackResult> Handle(AddPropertyPackCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            var playerId = request.Player.Id ?? Guid.Empty;
            var game = await dbContext.Games.FirstOrDefaultAsync(g => g.Id == request.GameId, cancellationToken);
            Guard.NotFound(game, "Game", request.GameId);
            game.ThrowIfNoPermission(playerId, Permission.Edit);

            var template = await dbContext.Cards.AsNoTracking()
                .Include(c => c.Properties)
                .FirstOrDefaultAsync(c => c.GameId == request.GameId && c.IsTemplate && c.Key == request.Pack.Template, cancellationToken);
            if (template == null)
                throw WrongArgumentsException.Because($"This pack is for the template \"{request.Pack.Template}\", which this game doesn't have. Install the addon it belongs to first.");

            // "/" would make folders in folders.
            var folderName = request.FolderName.Replace("/", " ").Trim();
            if (folderName.Length == 0)
                folderName = "Property pack";
            folderName = folderName[..Math.Min(folderName.Length, EnsureFolderPathCommandHandler.MaxNameLength)].Trim();
            var (folderId, newFolders) = await mediator.Send(new EnsureFolderPathCommand
            {
                GameID = request.GameId, Player = request.Player, EntryType = TreeEntryTypes.Card, Path = folderName,
            }, cancellationToken);
            var folder = await dbContext.TreeEntries.FirstAsync(e => e.Id == folderId, cancellationToken);

            var owners = new[] { playerId, game!.SystemPlayerId, game.MasterId }.Where(id => id != Guid.Empty).Distinct().ToList();
            var cards = request.Pack.Entries.Select(entry => NewCard(game, template, entry)).ToList();
            var isNew = newFolders.Count > 0;
            var entries = cards.Select(card => new TreeEntryModel
            {
                Id = Guid.NewGuid(), Name = card.Name, EntryType = TreeEntryTypes.Card, TargetId = card.Id, Parent = folder, Game = game,
                // In the pack's order in a new folder; else they wait for the next load of the
                // tree, which puts them after what's there.
                NewItem = !isNew,
            }).ToList();
            if (isNew)
            {
                entries[0].Head = true;
                for (var i = 1; i < entries.Count; i++)
                    entries[i - 1].Next = entries[i];
            }

            dbContext.Cards.AddRange(cards);
            dbContext.TreeEntries.AddRange(entries);
            dbContext.Permissions.AddRange(cards.SelectMany(card => owners.Select(owner =>
                new PermissionModel { ModelID = card.Id, PlayerID = owner, Permission = Permission.All })));
            await dbContext.SaveChangesAsync(cancellationToken);

            var added = cards.Select(card => new CardDto { Id = card.Id, Name = card.Name, TemplateId = template.Id, FirstOpen = true, Permission = Permission.All }).ToList();
            return new AddPropertyPackResult(added, folderName, newFolders);
        }

        private static CardModel NewCard(GameModel game, CardModel template, PropertyPackEntry entry)
        {
            var card = new CardModel
            {
                Id = Guid.NewGuid(), Name = entry.Name, GameId = game.Id, Game = game, FirstOpen = true,
                MainResource = template.MainResource, AdditionalResources = template.AdditionalResources,
            };
            // The template's values, then the pack's; the link to the template is this game's.
            var values = new Dictionary<string, string?>();
            foreach (var property in template.Properties.Where(p => p.Name != null && !PropertyPack.Reserved.Contains(p.Name)))
                values[property.Name!] = property.Value;
            foreach (var (name, value) in entry.Properties)
                values[name] = value;
            values[TemplateLinks.IdProperty] = template.Id.ToString();
            values[TemplateLinks.KeyProperty] = template.Key;
            card.Properties = values.Select(v => new PropertyModel { Id = Guid.NewGuid(), ParentID = card.Id, Name = v.Key, Value = v.Value, EntityName = "CardModel", Card = card }).ToList();
            return card;
        }
    }

    internal class FindTemplateNameCommandHandler : HandlerBase<FindTemplateNameCommand, string?>
    {
        public FindTemplateNameCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override Task<string?> Handle(FindTemplateNameCommand request, CancellationToken cancellationToken) =>
            dbContext.Cards.Where(c => c.GameId == request.GameId && c.IsTemplate && c.Key == request.Key).Select(c => (string?)c.Name).FirstOrDefaultAsync(cancellationToken);
    }
}
