using System.Text;
using Microsoft.EntityFrameworkCore;
using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Guards;
using NordvikManager.Application.Mapping;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;

namespace NordvikManager.Application.Commands.Card.PropertyPacks
{
    internal class MakePropertyPackCommandHandler : HandlerBase<MakePropertyPackCommand, MakePropertyPackResult>
    {
        public MakePropertyPackCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<MakePropertyPackResult> Handle(MakePropertyPackCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);

            var game = await dbContext.Games.FirstOrDefaultAsync(g => g.Id == request.GameId, cancellationToken);
            Guard.NotFound(game, "Game", request.GameId);
            game.ThrowIfNoPermission(request.Player.Id ?? Guid.Empty, Permission.Edit);

            var ids = request.CardIds.Distinct().ToList();
            if (ids.Count == 0)
                throw WrongArgumentsException.Because("There are no cards to put into a pack.");
            if (ids.Count > PropertyPack.MaxEntries)
                throw WrongArgumentsException.Because($"A pack can have at most {PropertyPack.MaxEntries} cards, and these are {ids.Count}.");
            var found = await dbContext.Cards.AsNoTracking()
                .Include(c => c.Properties)
                .Where(c => c.GameId == request.GameId && !c.IsTemplate && !c.IsCustomUi && ids.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, cancellationToken);
            if (found.Count != ids.Count)
                throw WrongArgumentsException.Because("Some of these cards aren't in this game any more. Try again.");
            var cards = ids.Select(id => found[id]).ToList();

            var templates = await dbContext.Cards.AsNoTracking().Include(c => c.Properties).Where(c => c.GameId == request.GameId && c.IsTemplate).ToListAsync(cancellationToken);
            var used = cards.Select(card =>
            {
                string? Value(string name) => card.Properties.FirstOrDefault(p => p.Name == name)?.Value;
                var template = templates.FirstOrDefault(t => t.Id.ToString() == Value(TemplateLinks.IdProperty))
                    ?? templates.FirstOrDefault(t => t.Key != null && t.Key == Value(TemplateLinks.KeyProperty));
                return template ?? throw WrongArgumentsException.Because($"\"{card.Name}\" wasn't made from a template of this game, so it can't be in a pack.");
            }).Distinct().ToList();
            if (used.Count > 1)
                throw WrongArgumentsException.Because($"A pack is for one template, and these cards use {used.Count}: {string.Join(", ", used.Select(t => t.Name))}. Put them in separate folders.");
            var template = used[0];
            if (string.IsNullOrWhiteSpace(template.Key))
                throw WrongArgumentsException.Because($"The template \"{template.Name}\" has no key, so other games couldn't find it. Give it one in its settings.");

            var defaults = template.Properties.Where(p => p.Name != null).GroupBy(p => p.Name!).ToDictionary(g => g.Key, g => g.Last().Value ?? "");
            // A card's copy of a protected value isn't marked as protected itself.
            var secret = template.Properties.Where(p => p.IsProtected && p.Name != null).Select(p => p.Name!).ToHashSet();
            var here = await IdsHereAsync(request.GameId, cards.SelectMany(c => c.Properties).Select(p => p.Value), cancellationToken);
            var leftOut = new SortedSet<string>(StringComparer.Ordinal);
            var entries = new List<PropertyPackEntry>();
            foreach (var card in cards)
            {
                var properties = new Dictionary<string, string>();
                foreach (var property in card.Properties.Where(p => !string.IsNullOrWhiteSpace(p.Name)).OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    var name = property.Name!;
                    var value = property.Value ?? "";
                    if (PropertyPack.Reserved.Contains(name.Trim()) || (!property.IsProtected && defaults.TryGetValue(name, out var usual) && usual == value))
                        continue;
                    if (property.IsProtected || secret.Contains(name) || name.Length > PropertyPack.MaxName || (Guid.TryParse(value, out var id) && here.Contains(id)))
                        leftOut.Add(name);
                    else
                        properties[name] = value;
                }
                if (properties.Count > PropertyPack.MaxProperties)
                    throw WrongArgumentsException.Because($"\"{card.Name}\" has {properties.Count} changed properties, and a pack can have at most {PropertyPack.MaxProperties} on a card.");
                var cardName = card.Name.Length > PropertyPack.MaxName ? card.Name[..PropertyPack.MaxName] : card.Name;
                entries.Add(new PropertyPackEntry(cardName, properties));
            }

            var pack = new PropertyPack(template.Key, entries);
            var size = Encoding.UTF8.GetByteCount(pack.Write());
            if (size > PropertyPack.MaxBytes)
                throw WrongArgumentsException.Because($"These cards make a pack of {size / 1024.0 / 1024:0.0} MB, and it can be at most {PropertyPack.MaxBytes / 1024 / 1024} MB. Choose fewer cards.");
            return new MakePropertyPackResult(pack, template.Name, leftOut.ToList());
        }

        // Which of these values are ids of the game's files, cards or players: they mean nothing elsewhere.
        private async Task<HashSet<Guid>> IdsHereAsync(Guid gameId, IEnumerable<string?> values, CancellationToken cancellationToken)
        {
            var here = new HashSet<Guid>();
            foreach (var ids in values.Select(v => Guid.TryParse(v, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).Distinct().Chunk(500))
            {
                here.UnionWith(await dbContext.Resources.Where(r => r.GameId == gameId && ids.Contains(r.Id)).Select(r => r.Id).ToListAsync(cancellationToken));
                here.UnionWith(await dbContext.Cards.Where(c => c.GameId == gameId && ids.Contains(c.Id)).Select(c => c.Id).ToListAsync(cancellationToken));
                here.UnionWith(await dbContext.Games.Where(g => g.Id == gameId).SelectMany(g => g.Players).Where(p => ids.Contains(p.Id)).Select(p => p.Id).ToListAsync(cancellationToken));
            }
            return here;
        }
    }
}
