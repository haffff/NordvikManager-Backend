using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Actions.BuildToken;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Implementations
{
    /// <summary>Elements on maps (<see cref="IElementService"/>): what the element steps and the AI's element tools do.</summary>
    public sealed class ElementService : IElementService
    {
        public const double MaxScale = 50;

        public async Task<string?> AddAsync(GameCall call, Guid mapId, int layer, JObject fabricObject, bool gmOnly = false)
        {
            var data = new JObject
            {
                ["object"] = fabricObject.ToString(Formatting.None),
                ["mapId"] = mapId,
                ["layer"] = layer,
            };
            if (gmOnly)
                data["gmOnly"] = true;
            var processed = await call.RunAsync(WebSocketCommandNames.ElementAdd, data);
            return processed.Data?["id"]?.ToString();
        }

        public async Task<(string? Id, int Size)> SpawnTokenAsync(GameCall call, Guid mapId, TokenSource source)
        {
            BuiltToken built;
            try
            {
                built = await call.Mediator.Send(new BuildTokenCommand
                {
                    GameId = call.GameId,
                    Player = call.Player,
                    MapId = mapId,
                    CardId = source.CardId,
                    Token = string.IsNullOrWhiteSpace(source.Token) ? null : source.Token,
                    Image = string.IsNullOrWhiteSpace(source.Image) ? null : source.Image,
                    X = source.X,
                    Y = source.Y,
                });
            }
            catch (ArgumentException e)
            {
                throw new GameRefusedException(e.Message);
            }

            // The token marks make it a token for the client (as one dropped from a card).
            var processed = await call.RunAsync(WebSocketCommandNames.ElementAdd, new JObject
            {
                ["object"] = built.Object.ToString(Formatting.None),
                ["mapId"] = mapId,
                ["layer"] = (int)built.Object["layer"]!,
                ["properties"] = new JArray(
                    new JObject { ["name"] = "tokenSize", ["value"] = built.Size.ToString() },
                    new JObject { ["name"] = "isToken", ["value"] = "true" }),
            });
            return (processed.Data?["id"]?.ToString(), built.Size);
        }

        public Task UpdateAsync(GameCall call, Guid elementId, ElementChanges changes)
        {
            if (changes.IsEmpty)
                throw new GameRefusedException("Nothing to change.");
            if (changes.Scale is { } scale && (scale <= 0 || scale > MaxScale))
                throw new GameRefusedException($"The scale must be above 0 and at most {MaxScale}.");

            // Only the keys given: the server merges them into the element.
            var shape = new JObject();
            if (changes.Left != null) shape["left"] = changes.Left;
            if (changes.Top != null) shape["top"] = changes.Top;
            if (changes.Angle != null) shape["angle"] = changes.Angle;
            if (changes.Scale != null)
            {
                shape["scaleX"] = changes.Scale;
                shape["scaleY"] = changes.Scale;
            }
            if (changes.Fill != null) shape["fill"] = changes.Fill;
            if (changes.Text != null) shape["text"] = changes.Text;
            if (changes.Visible != null) shape["visible"] = changes.Visible;

            var data = new JObject { ["id"] = elementId, ["object"] = shape.ToString(Formatting.None) };
            if (changes.IsPublic != null) data["isPublic"] = changes.IsPublic;
            if (changes.Layer != null) data["layer"] = changes.Layer;
            return call.RunAsync(WebSocketCommandNames.ElementUpdate, data);
        }

        // The minified shape a client's drag sends (DTOConverter.ConvertToDTOMinified).
        public Task MoveAsync(GameCall call, Guid elementId, double left, double top) =>
            call.RunAsync(WebSocketCommandNames.ElementUpdate,
                new JObject { ["id"] = elementId, ["object"] = JsonConvert.SerializeObject(new { left, top }) },
                message => message.Action = "drag");

        public Task DeleteAsync(GameCall call, Guid elementId) =>
            call.RunAsync(WebSocketCommandNames.ElementRemove, new JObject { ["id"] = elementId });
    }
}
