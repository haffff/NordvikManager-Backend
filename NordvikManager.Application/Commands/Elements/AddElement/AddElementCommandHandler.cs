
using NordvikManager.Application.Mapping;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Generic.Handlers;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Domain.Entities.BattleMap;

namespace NordvikManager.Application.Commands.Elements
{
    internal class AddElementCommandHandler : GenericAddHandler<AddElementCommand, ElementModel, ElementDTO>
    {
        public AddElementCommandHandler(IMapper mapper, IDbContext battleMapContext) : base(battleMapContext, mapper)
        {
        }

        public override bool CheckPermissions(GameModel game, AddElementCommand request)
        {
            var map = dbContext.Maps.Find(request.Dto.MapID);
            // Placing a token only needs Control on the map, so a GM can let players drop
            // their tokens without also letting them draw on or change the map (Edit).
            // Permissions are separate flags (Edit doesn't imply Control), so a token is
            // allowed with either.
            var playerId = request.Player.Id ?? default;
            var isToken = request.Dto.Properties?.Any(p => p.Name == "isToken" && p.Value == "true") == true;
            if (isToken && map.HasPermission(playerId, Permission.Control))
                return true;
            map.ThrowIfNoPermission(playerId, Permission.Edit);
            return true;
        }

        public override void SetPermissions(GameModel game, ElementModel model, AddElementCommand request)
        {
            base.SetPermissions(game, model, request);
            // GM only: the "everyone" row says None; the GMs keep theirs (co-GMs through the owner's).
            if (request.GmOnly && game.IsRunBy(request.Player.Id ?? Guid.Empty))
                model.SetGlobalPermission(Permission.None);
        }

        public override ElementModel CreateModel(GameModel game, AddElementCommand request)
        {
            var model = base.CreateModel(game, request);

            // Don't drop details whose value is an explicit JSON null (e.g. a freehand
            // Path's `fill: null`) — fabric.js treats a missing key differently from a
            // present key with a null value (missing falls back to fabric's default
            // fill, black), so filtering these out silently turned "no fill" into a
            // solid black fill after the next reload.
            model.Map = dbContext.Maps.Find(request.Dto.MapID);
            model.Selectable = true;
            model.Id = default;

            if (model.Map == null)
            {
                return null;
            }

            return model;
        }
    }
}

