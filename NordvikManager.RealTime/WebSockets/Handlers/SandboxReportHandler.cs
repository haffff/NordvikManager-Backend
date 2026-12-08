using NordvikManager.Application.Commands.Card.GetCard;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;
using NordvikManager.Services;
using NordvikManager.WebSockets.Core;
using MediatR;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace NordvikManager.WebSockets.Handlers
{
    /// <summary>
    /// A player's client reports that a card's sandbox (its CSP) blocked it from reaching an
    /// outside host (<see cref="WebSocketCommandNames.SandboxBlocked"/>): it goes to the game's
    /// event log, so the GM can see what happened later, also on players' screens, where no
    /// notice is shown. The report comes from the client, so only an origin, a CSP directive
    /// and a card the player can read are taken (never text of the card's own), once per
    /// player, card, origin and directive while the game runs. Nobody else hears of it.
    /// </summary>
    public class SandboxReportHandler : IWebSocketHandler
    {
        // scheme://host[:port], as the client's guard reports it (an origin: no path or query).
        private static readonly Regex OriginRe = new(@"^(https?|wss?)://[a-z0-9.-]{1,253}(:\d{1,5})?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static readonly IReadOnlySet<string> Directives = new HashSet<string>
        {
            "connect-src", "img-src", "style-src", "style-src-elem", "style-src-attr", "font-src", "media-src",
            "frame-src", "child-src", "worker-src", "script-src", "script-src-elem", "default-src", "form-action",
        };

        private readonly IMediator mediator;
        // Resolved when a report comes in, not at construction: every command builds the handler
        // list, and a host or harness without lobbies still builds this one.
        private readonly IServiceProvider services;

        public SandboxReportHandler(IMediator mediator, IServiceProvider services)
        {
            this.mediator = mediator;
            this.services = services;
        }

        public async Task<CommandResponse?> Handle(WebSocketCommand parsedMsg, PlayerDTO player)
        {
            if (parsedMsg.Command != WebSocketCommandNames.SandboxBlocked)
                return null;

            // An answer to the sender only: never broadcast, never a hook.
            parsedMsg.OnlyToSender = true;

            var data = parsedMsg.Data as Newtonsoft.Json.Linq.JObject;
            var origin = data?["origin"]?.ToString() ?? "";
            var directive = data?["directive"]?.ToString() ?? "";
            if (!OriginRe.IsMatch(origin) || !Directives.Contains(directive)
                || !Guid.TryParse(data?["cardId"]?.ToString(), out var cardId)
                || parsedMsg.GameId is not Guid gameId)
                return CommandResponse.WrongArguments;

            var lobby = (services.GetService(typeof(ILobbyService)) as ILobbyService)?.GetLobby(gameId);
            if (lobby == null)
                return CommandResponse.NoChange;

            CardDto? card;
            try
            {
                card = await mediator.Send(new GetCardCommand { Id = cardId, GameID = gameId, Player = player });
            }
            catch (Exception)
            {
                card = null; // not this player's to read
            }
            if (card == null)
                return CommandResponse.WrongArguments;

            origin = origin.ToLowerInvariant();
            if (!lobby.FirstNotice($"{WebSocketCommandNames.SandboxBlocked}|{player.Id}|{cardId}|{origin}|{directive}"))
                return CommandResponse.NoChange;

            var who = string.IsNullOrWhiteSpace(card.AddonKey) ? $"Card \"{card.Name}\"" : $"Card \"{card.Name}\" (addon {card.AddonKey})";
            var what = directive switch
            {
                "img-src" => "an image",
                "font-src" => "a font",
                "style-src" or "style-src-elem" or "style-src-attr" => "a stylesheet",
                "script-src" or "script-src-elem" => "a script",
                "connect-src" => "a request",
                "media-src" => "audio or video",
                _ => "something",
            };
            lobby.EventLog.Log("Warning", "Addon",
                $"{who} was blocked from loading {what} from {origin}: not one of the game's allowed hosts (Application Settings › Server › Card sandbox).",
                player.Name,
                new { cardId, card = card.Name, addon = card.AddonKey, origin, directive });
            return CommandResponse.Ok;
        }
    }
}
