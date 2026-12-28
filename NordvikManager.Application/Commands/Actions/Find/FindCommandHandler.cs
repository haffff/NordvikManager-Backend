using NordvikManager.Application.Commands.Properties;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Mapping;
using NordvikManager.Application.Services;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;

namespace NordvikManager.Application.Commands.Actions.Find
{
    internal class FindCommandHandler : HandlerBase<FindCommand, List<JObject>>
    {
        public FindCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<List<JObject>> Handle(FindCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            var found = Query(request);
            // Here rather than in the queries: SQLite ignores case only for ASCII letters.
            return string.IsNullOrWhiteSpace(request.NameContains)
                ? found
                : found.Where(x => ((string?)x["name"])?.Contains(request.NameContains, StringComparison.OrdinalIgnoreCase) == true).ToList();
        }

        private List<JObject> Query(FindCommand request)
        {
            var gameId = request.GameId;
            var withProperty = string.IsNullOrWhiteSpace(request.Property) ? null : OwnersOf(request.Property);

            switch (request.What.Trim().ToLowerInvariant())
            {
                case "tokens":
                    return Elements(request, withProperty, tokensOnly: true);
                case "elements":
                    return Elements(request, withProperty, tokensOnly: false);
                case "cards":
                    var cards = dbContext.Cards.Where(c => c.GameId == gameId && !c.IsCustomUi);
                    if (!request.IncludeTemplates && request.Id == null)
                        cards = cards.Where(c => !c.IsTemplate);
                    cards = Filter(cards, request, withProperty, c => c.Id, c => c.Name);
                    return cards.Select(c => new { c.Id, c.Name, c.Key, c.IsTemplate, c.IsHidden }).AsEnumerable()
                        .Select(c => Shape(("id", c.Id), ("name", c.Name), ("key", c.Key), ("isTemplate", c.IsTemplate), ("isHidden", c.IsHidden)))
                        .ToList();
                case "maps":
                    return Filter(dbContext.Maps.Where(m => m.Game.Id == gameId), request, withProperty, m => m.Id, m => m.Name)
                        .Select(m => new { m.Id, m.Name, m.GridSize, m.Width, m.Height }).AsEnumerable()
                        .Select(m => Shape(("id", m.Id), ("name", m.Name), ("gridSize", m.GridSize), ("width", m.Width), ("height", m.Height)))
                        .ToList();
                case "battlemaps":
                    return Filter(dbContext.BattleMaps.Where(b => b.Game.Id == gameId), request, null, b => b.Id, b => b.Name)
                        .Select(b => new { b.Id, b.Name, b.MapId }).AsEnumerable()
                        .Select(b => Shape(("id", b.Id), ("name", b.Name), ("mapId", b.MapId)))
                        .ToList();
                case "players":
                    var masterId = dbContext.Games.Where(g => g.Id == gameId).Select(g => g.MasterId).FirstOrDefault();
                    return Filter(dbContext.Players.Where(p => p.Game.Id == gameId && !p.System), request, null, p => p.Id, p => p.Name)
                        .Select(p => new { p.Id, p.Name, p.Color }).AsEnumerable()
                        .Select(p => Shape(("id", p.Id), ("name", p.Name), ("color", p.Color), ("isOwner", p.Id == masterId)))
                        .ToList();
                case "actions":
                    return Filter(dbContext.Actions.Where(a => a.Game.Id == gameId), request, null, a => a.Id, a => a.Name)
                        .Select(a => new { a.Id, a.Name, a.Prefix, a.Hook }).AsEnumerable()
                        .Select(a => Shape(("id", a.Id), ("name", a.Name), ("prefix", a.Prefix), ("hook", (int)a.Hook)))
                        .ToList();
                case "layouts":
                    return Filter(dbContext.Layouts.Where(l => l.GameModelId == gameId), request, null, l => l.Id, l => l.Name)
                        .Select(l => new { l.Id, l.Name }).AsEnumerable()
                        .Select(l => Shape(("id", l.Id), ("name", l.Name)))
                        .ToList();
                case "playlists":
                    var playlists = dbContext.Playlists.Where(p => p.GameId == gameId);
                    if (request.PlaylistKind is PlaylistKind playlistKind)
                        playlists = playlists.Where(p => p.Kind == playlistKind);
                    return Filter(playlists, request, null, p => p.Id, p => p.Name)
                        .Select(p => new { p.Id, p.Name, p.Kind, p.Mode, p.Shuffle, p.Repeat, p.Volume, TrackCount = p.Resources.Count }).AsEnumerable()
                        .Select(p => Shape(("id", p.Id), ("name", p.Name), ("kind", p.Kind.ToString().ToLowerInvariant()),
                            ("mode", p.Mode.ToString().ToLowerInvariant()), ("shuffle", p.Shuffle), ("repeat", p.Repeat),
                            ("volume", p.Volume), ("trackCount", p.TrackCount)))
                        .ToList();
                case "materials":
                    var materials = dbContext.Resources.Where(r => r.GameId == gameId);
                    if (!string.IsNullOrWhiteSpace(request.Key))
                        materials = materials.Where(r => r.Key == request.Key);
                    // Only these columns: a material's row also holds its file.
                    return Filter(materials, request, null, r => r.Id, r => r.Name)
                        .Select(r => new { r.Id, r.Name, r.Key, r.MimeType }).AsEnumerable()
                        .Select(r => (Material: r, MimeType: r.MimeType.GetDescriptionValue()))
                        .Select(r => (r.Material, r.MimeType, Type: MaterialKinds.KindOf(r.MimeType, r.Material.Key ?? r.Material.Name)))
                        .Where(r => string.IsNullOrWhiteSpace(request.MaterialType) || r.Type == request.MaterialType)
                        .Select(r => Shape(("id", r.Material.Id), ("name", r.Material.Name), ("key", r.Material.Key), ("type", r.Type), ("mimeType", r.MimeType)))
                        .ToList();
                default:
                    throw new ArgumentException($"Find: unknown kind '{request.What}'. Use one of: {string.Join(", ", FindShapes.Fields.Keys)}.");
            }
        }

        // Ids of whatever has a property with this name.
        private IQueryable<Guid> OwnersOf(string property) =>
            dbContext.Properties.Where(p => p.Name == property).Select(p => p.ParentID);

        private static IQueryable<T> Filter<T>(IQueryable<T> query, FindCommand request, IQueryable<Guid>? withProperty,
            System.Linq.Expressions.Expression<Func<T, Guid>> id, System.Linq.Expressions.Expression<Func<T, string?>> name)
        {
            if (request.Id is Guid wanted)
                query = query.Where(Equals(id, wanted));
            if (!string.IsNullOrWhiteSpace(request.Name))
                query = query.Where(Equals(name, request.Name));
            if (withProperty != null)
            {
                var parameter = id.Parameters[0];
                var contains = System.Linq.Expressions.Expression.Call(typeof(Queryable), nameof(Queryable.Contains), new[] { typeof(Guid) },
                    withProperty.Expression, id.Body);
                query = query.Where(System.Linq.Expressions.Expression.Lambda<Func<T, bool>>(contains, parameter));
            }
            return query;
        }

        private static System.Linq.Expressions.Expression<Func<T, bool>> Equals<T, TValue>(System.Linq.Expressions.Expression<Func<T, TValue>> member, TValue value) =>
            System.Linq.Expressions.Expression.Lambda<Func<T, bool>>(
                System.Linq.Expressions.Expression.Equal(member.Body, System.Linq.Expressions.Expression.Constant(value, typeof(TValue))),
                member.Parameters);

        // ── Tokens and elements ─────────────────────────────────────────────────

        private List<JObject> Elements(FindCommand request, IQueryable<Guid>? withProperty, bool tokensOnly)
        {
            var query = dbContext.Elements.Include(e => e.Details).Include(e => e.Map)
                .Where(e => e.Map!.Game.Id == request.GameId);
            if (request.MapId is Guid mapId)
                query = query.Where(e => e.MapId == mapId);
            if (request.Id is Guid id)
                query = query.Where(e => e.Id == id);
            if (withProperty != null)
                query = query.Where(e => withProperty.Contains(e.Id));

            var found = query.AsEnumerable().Select(e => Describe(e)).Where(x => x != null).Select(x => x!.Value).ToList();

            if (tokensOnly)
                found = found.Where(x => x.IsToken).ToList();
            if (request.WithCard)
                found = found.Where(x => x.CardId != null).ToList();
            if (!string.IsNullOrWhiteSpace(request.Name))
                found = found.Where(x => x.Name == request.Name).ToList();

            if ((request.Radius != null || request.Shape != null) && (request.NearElementId != null || (request.NearX != null && request.NearY != null)))
            {
                double cx, cy;
                if (request.NearElementId is Guid near)
                {
                    var centre = CentreOf(request, near);
                    if (centre == null)
                        return new List<JObject>();
                    (cx, cy) = centre.Value;
                    found = found.Where(f => f.Id != near).ToList();
                }
                else
                    (cx, cy) = (request.NearX!.Value, request.NearY!.Value);

                double? tx = request.TowardX, ty = request.TowardY;
                if (request.TowardElementId is Guid toward)
                {
                    var target = CentreOf(request, toward);
                    if (target == null)
                        return new List<JObject>();
                    (tx, ty) = target.Value;
                }

                var shape = (request.Shape ?? "circle").Trim().ToLowerInvariant();
                found = found.Where(f => AreaShape.TouchesToken(
                    new Area(shape, cx, cy, (request.Radius ?? 0) * f.GridSize,
                        (request.Width ?? (shape == "line" ? 1 : 0)) * f.GridSize, (request.Height ?? 0) * f.GridSize,
                        request.Angle ?? 53, tx, ty),
                    f.X, f.Y, f.W, f.H)).ToList();
            }

            var seen = SeenByPlayers(request.GameId, found);
            return found.Select(x => tokensOnly
                    ? Shape(("id", x.Id), ("name", x.Name), ("x", x.X), ("y", x.Y), ("w", x.W), ("h", x.H), ("cardId", x.CardId), ("mapId", x.MapId), ("hidden", !seen.Contains(x.Id)))
                    : Shape(("id", x.Id), ("name", x.Name), ("type", x.Type), ("isToken", x.IsToken), ("x", x.X), ("y", x.Y), ("w", x.W), ("h", x.H),
                        ("cardId", x.CardId), ("mapId", x.MapId), ("hidden", !seen.Contains(x.Id)), ("object", x.Object)))
                .ToList();
        }

        // Which of these at least one player who isn't a GM may see: by its permissions, and not on a
        // layer the GM hid or keeps for GMs (as the map shows it, layerVisibility.js).
        private HashSet<Guid> SeenByPlayers(Guid gameId, List<Described> found)
        {
            if (found.Count == 0)
                return new HashSet<Guid>();

            var masterId = dbContext.Games.Where(g => g.Id == gameId).Select(g => g.MasterId).FirstOrDefault();
            var onGame = dbContext.Permissions.Where(p => p.ModelID == gameId).ToList();
            bool IsGm(Guid id) => id == masterId
                || (onGame.FirstOrDefault(p => p.PlayerID == id) ?? onGame.FirstOrDefault(p => p.All))?.Permission.HasFlag(Permission.Edit) == true;
            var players = dbContext.Players.Where(p => p.Game.Id == gameId && !p.System).Select(p => p.Id).ToList()
                .Where(id => !IsGm(id)).ToHashSet();

            var ids = found.Select(f => f.Id).ToList();
            var seen = dbContext.Permissions.Where(p => ids.Contains(p.ModelID) && (p.Permission & Permission.Read) == Permission.Read)
                .Select(p => new { p.ModelID, p.PlayerID, p.All }).AsEnumerable()
                .Where(p => p.All || players.Contains(p.PlayerID))
                .Select(p => p.ModelID).ToHashSet();

            var hiddenLayers = HiddenLayers(gameId);
            seen.ExceptWith(found.Where(f => hiddenLayers.Contains(f.Layer)).Select(f => f.Id));
            return seen;
        }

        private HashSet<int> HiddenLayers(Guid gameId)
        {
            static bool Flag(PropertyListItemDTO item, string name) => bool.TryParse(item.Fields.GetValueOrDefault(name), out var on) && on;

            var layers = dbContext.Properties
                .Where(p => p.ParentID == gameId && p.Name == AddCustomLayerCommandHandler.ListPropertyName)
                .Select(p => p.Value).FirstOrDefault();
            List<PropertyListItemDTO> items;
            try { items = PropertyListJson.Deserialize(layers); }
            catch (Newtonsoft.Json.JsonException) { return new HashSet<int>(); }
            return items
                .Where(item => Flag(item, "hidden") || Flag(item, "gmOnly"))
                .Select(item => int.TryParse(item.Fields.GetValueOrDefault("layerId"), out var number) ? number : (int?)null)
                .OfType<int>().ToHashSet();
        }

        // The centre of one of this game's elements, on the map; null when there is none.
        private (double X, double Y)? CentreOf(FindCommand request, Guid id)
        {
            var element = dbContext.Elements.Include(e => e.Details).Include(e => e.Map)
                .Where(e => e.Id == id && e.Map!.Game.Id == request.GameId).AsEnumerable()
                .Select(e => Describe(e)).FirstOrDefault();
            return element == null ? null : (element.Value.X, element.Value.Y);
        }

        private readonly record struct Described(Guid Id, Guid MapId, int GridSize, string? Name, string? Type, bool IsToken,
            double X, double Y, double W, double H, string? CardId, int Layer, JObject Object);

        // The element's canvas object, its size on the map and its centre.
        private Described? Describe(ElementModel element)
        {
            var json = mapper.Map<ElementDTO>(element)?.Object;
            if (string.IsNullOrEmpty(json))
                return null;
            JObject o;
            try { o = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return null; }

            double Num(string key, double fallback) => o[key]?.Type is JTokenType.Integer or JTokenType.Float ? (double)o[key]! : fallback;
            // As fabric measures it: the outline is part of the box (a token has none).
            var stroke = o["stroke"]?.Type == JTokenType.String ? Num("strokeWidth", 0) : 0;
            var w = (Num("width", 0) + stroke) * Num("scaleX", 1);
            var h = (Num("height", 0) + stroke) * Num("scaleY", 1);
            var left = Num("left", 0);
            var top = Num("top", 0);
            var x = (string?)o["originX"] == "center" ? left : left + w / 2;
            var y = (string?)o["originY"] == "center" ? top : top + h / 2;
            var cardId = (string?)o["tokenData"]?["cardId"] ?? (string?)o["cardId"];

            return new Described(element.Id, element.MapId, element.Map?.GridSize is > 0 ? element.Map.GridSize : 50,
                (string?)o["name"], (string?)o["type"], o["isToken"]?.Type == JTokenType.Boolean && (bool)o["isToken"]!,
                x, y, w, h, string.IsNullOrEmpty(cardId) ? null : cardId, element.Layer, o);
        }

        private static JObject Shape(params (string Name, object? Value)[] fields)
        {
            var shape = new JObject();
            foreach (var (name, value) in fields)
                shape[name] = value switch
                {
                    null => JValue.CreateNull(),
                    Guid g => g.ToString(),
                    JToken t => t,
                    _ => JToken.FromObject(value),
                };
            return shape;
        }
    }
}
