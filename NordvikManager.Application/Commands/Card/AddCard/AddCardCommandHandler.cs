using NordvikManager.Application.Services;
using NordvikManager.Application.Mapping;
using NordvikManager.Application.Commands.Properties.AddProperties;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Generic.Handlers;
using NordvikManager.Application.Guards;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Card.AddCard
{
    internal class AddCardCommandHandler : GenericAddHandlerWithTreeEntry<AddCardCommand, CardModel, CardDto>
    {
        private readonly IMediator mediator;

        public AddCardCommandHandler(IDbContext context, IMapper mapper, IMediator mediator) : base(context, mapper, mediator)
        {
            this.mediator = mediator;
        }

        public override GameModel GetGame(AddCardCommand request)
        {
            // Just the game: the template (if any) is loaded on its own in CreateModel.
            return dbContext.Games.FirstOrDefault(x => x.Id == request.GameID);
        }

        public override bool CheckPermissions(GameModel game, AddCardCommand request)
        {
            var playerId = request.Player.Id ?? Guid.Empty;
            if (game.HasPermission(playerId, Permission.Edit))
                return true;

            // A player without Edit on the game may still make their own card from a
            // template the GM shared with them (Read on it), e.g. a note or a character.
            // Not a template or a custom view, and never a blank card.
            var templateId = request.Dto?.TemplateId;
            if (templateId != null && !request.IsTemplate && !request.IsCustomUi)
            {
                var template = dbContext.Cards.FirstOrDefault(x => x.Id == templateId && x.GameId == game.Id && x.IsTemplate);
                if (template != null && template.HasPermission(playerId, Permission.Read))
                    return true;
            }

            game.ThrowIfNoPermission(playerId, Permission.Edit);
            return true;
        }

        public override void AddToGame(GameModel game, CardModel model, AddCardCommand request)
        {
            model.Game = game;
            dbContext.Cards.Add(model);

            dbContext.SaveChanges();

            model.Properties.ForEach(x => x.ParentID = model.Id);
        }

        public override CardModel CreateModel(GameModel game, AddCardCommand request)
        {
            var model = base.CreateModel(game, request);

            model.Id = Guid.Empty;
            model.IsCustomUi = request.IsCustomUi;
            model.IsTemplate = request.IsTemplate;
            model.FirstOpen = true;
            // Keys are unique per game and ShowView finds views by key: only who may edit the
            // game names one, so a player's card can't take a key an addon will need.
            model.Key = game.HasPermission(request.Player.Id ?? Guid.Empty, Permission.Edit) ? KeyFor(game, request) : null;

            if (request.Dto.TemplateId != null)
            {
                var template = dbContext.Cards
                    .Include(x => x.Properties)
                    .FirstOrDefault(x => x.Id == request.Dto.TemplateId && x.GameId == game.Id);

                if (template != null)
                {
                    model.MainResource = template.MainResource;
                    model.AdditionalResources = template.AdditionalResources;

                    model.Properties = new List<PropertyModel>();
                    foreach (var prop in template.Properties.Where(p => p.Name != TemplateLinks.IdProperty && p.Name != TemplateLinks.KeyProperty))
                    {
                        model.Properties.Add(new PropertyModel()
                        {
                            Name = prop.Name,
                            Value = prop.Value,
                            EntityName = "CardModel",
                            Card = model,
                        });
                    }

                    // The link to the template: its id, and its key to find it again by
                    // when the id changes (an addon update, another game). A template made
                    // from a template is a template of its own: Handle links it to itself.
                    if (!request.IsTemplate)
                    {
                        model.Properties.Add(new PropertyModel { Name = TemplateLinks.IdProperty, Value = template.Id.ToString(), EntityName = "CardModel", Card = model });
                        if (!string.IsNullOrWhiteSpace(template.Key))
                            model.Properties.Add(new PropertyModel { Name = TemplateLinks.KeyProperty, Value = template.Key, EntityName = "CardModel", Card = model });
                    }
                }
            }

            // Templates and custom views are cards too, but each panel has its own folders.
            this.TreeEntryType = TreeEntryTypes.ForCard(request.IsTemplate, request.IsCustomUi);

            return model;
        }

        // Keys are unique in a game: a taken one is refused with a reason (rather than
        // failing on save), or with FreeKey the first free "<key>_2", "<key>_3", ... is used.
        private string? KeyFor(GameModel game, AddCardCommand request)
        {
            var key = string.IsNullOrWhiteSpace(request.Dto.Key) ? null : request.Dto.Key.Trim();
            if (key == null || !KeyTaken(key))
                return key;
            if (!request.FreeKey)
                throw WrongArgumentsException.Because($"The key \"{key}\" is already used by another card, template or view in this game.");
            for (var n = 2; ; n++)
                if (!KeyTaken($"{key}_{n}"))
                    return $"{key}_{n}";

            bool KeyTaken(string k) => dbContext.Cards.Any(c => c.GameId == game.Id && c.Key == k);
        }

        public override void SetPermissions(GameModel game, CardModel model, AddCardCommand request)
        {
            // Deliberately NOT calling base.SetPermissions() — it unconditionally grants
            // a global "everyone gets Read" row via SetGlobalPermission(). That row sits
            // in the DB independently of the per-owner row below (GetPermissionFromDB
            // falls back to it whenever a player has no row of their own), so ANY card —
            // even one with an explicit, different owner, and even one with no owner at
            // all — was readable by every player in the game. Verified against a live DB:
            // an ownerless card had exactly this All=1/Permission=1(Read) row and was
            // visible to a player it was never meant for. Cards are private by default —
            // only the creator, the GM/system, and an explicitly granted owner can read
            // them; sharing a card with everyone requires an explicit grant, not silence.
            model.SetPermissions(request.Player.Id ?? Guid.Empty, Permission.All);
            model.SetPermissions(game.SystemPlayerId, Permission.All);

            // A card a player makes for themselves (a note, a character) is still the
            // GM's to see and manage.
            if (game.MasterId != Guid.Empty && request.Player.Id != game.MasterId)
                model.SetPermissions(game.MasterId, Permission.All);

            // The GM, as owner, already has full rights from above (or is the creator).
            if (request.Dto.Owner.HasValue && request.Dto.Owner != request.Player.Id && request.Dto.Owner != game.MasterId)
            {
                // Permission is a bit-flag enum (Read=1, Edit=8, ...) — Edit does not
                // imply Read. GetAllCardsCommandHandler's visibility filter requires
                // Read, and a per-player permission row (once one exists for this
                // player+card) takes priority over the generic "everyone gets Read" row
                // — so granting Edit-only here made the owner unable to see their own
                // card.
                //
                // A non-GM owner only gets Edit+Read: delete stays a GM-granted
                // decision, not implied by being handed a card.
                model.SetPermissions(request.Dto.Owner.Value, Permission.Edit | Permission.Read);
            }
        }

        public override async Task<(CommandResponse, Guid)> Handle(AddCardCommand request, CancellationToken cancellationToken)
        {
            // CardModel.Name is NOT NULL at the DB level. Catching an empty name here
            // gives a clean, catchable error instead of an unhandled DbUpdateException —
            // this has been reached in practice by an addon action whose "%name%"
            // placeholder resolved to an empty string.
            Guard.Argument(!string.IsNullOrWhiteSpace(request.Dto?.Name), nameof(request.Dto.Name));

            var (result, id) = await base.Handle(request, cancellationToken);

            if (request.IsTemplate)
            {
                AddPropertiesCommand addPropertiesCommand = new AddPropertiesCommand()
                {
                    GameID = request.GameID,
                    Player = request.Player,
                    Properties = new PropertyDTO[]
                    {
                        new PropertyDTO()
                        {
                            Name = "template_id",
                            Value = id.ToString(),
                            ParentID = id,
                            EntityName = "CardModel"
                        },
                        new PropertyDTO()
                        {
                            Name = "drop_token_size",
                            Value = "1",
                            ParentID = id,
                            EntityName = "CardModel"
                        }
                    }
                };

                var resultProps = await mediator.Send(addPropertiesCommand);
                CommandResponse commandResponse = (CommandResponse)Math.Max((int)result, (int)resultProps);

                // Cards made from an earlier template with this key (one an addon update
                // replaced, or from another game) link to this one.
                var template = await dbContext.Cards.FindAsync(new object[] { id }, cancellationToken);
                if (template != null)
                    TemplateLinks.LinkOrphans(dbContext, template);

                return (commandResponse, id);
            }


            return (result, id);
        }
    }
}
