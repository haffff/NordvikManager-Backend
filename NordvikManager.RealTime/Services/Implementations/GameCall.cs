using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MediatR;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Implementations
{
    /// <summary>
    /// Who changes a running game, for the game services (IMapService, IElementService, ...) that
    /// the action steps and the AI tools share: an action step acts as the System player
    /// (<see cref="AsSystem"/>), an AI tool as its player (AgentToolContext.Game). Every change goes
    /// through the lobby as that player's own client would send it, so permissions, hooks and the
    /// broadcast are the same whoever asks.
    /// </summary>
    public sealed class GameCall
    {
        /// <param name="player">Who acts; null: the game's System player.</param>
        public GameCall(IMediator mediator, GameLobby lobby, PlayerDTO? player, bool fromAgent = false)
        {
            Mediator = mediator;
            Lobby = lobby;
            this.player = player;
            FromAgent = fromAgent;
        }

        /// <summary>As the game's System player (read when first needed, so a service checks its input before anything else).</summary>
        public static GameCall AsSystem(IMediator mediator, GameLobby lobby) => new(mediator, lobby, null);

        private readonly PlayerDTO? player;

        public IMediator Mediator { get; }
        public GameLobby Lobby { get; }
        public PlayerDTO Player => player ?? Lobby.SystemPlayer;
        /// <summary>Sent by an AI tool: chat it sends is marked as an AI's (WebSocketCommand.FromAgent).</summary>
        public bool FromAgent { get; }
        public Guid GameId => Lobby.GameId;

        /// <summary>
        /// Runs a lobby command as the player and returns it processed; a refusal (no permission,
        /// wrong arguments) throws <see cref="GameRefusedException"/> with the reason.
        /// "Nothing to change" is no refusal.
        /// </summary>
        public async Task<WebSocketCommand> RunAsync(string command, JToken? data, Action<WebSocketCommand>? configure = null)
        {
            var message = new WebSocketCommand { Command = command, Data = data, GameId = Lobby.GameId, FromAgent = FromAgent };
            configure?.Invoke(message);
            var processed = await Lobby.HandleCommand(Player, message);

            if (processed.Command?.StartsWith(WebSocketCommandNames.ErrorGeneric, StringComparison.Ordinal) == true)
            {
                var reason = processed.Data?.Type == JTokenType.String ? processed.Data.ToString() : processed.Result?.ToString();
                throw new GameRefusedException(string.IsNullOrWhiteSpace(reason) ? "The game refused this." : reason);
            }
            var result = processed.Result?.ToString();
            if (result != null && result != WebSocketCommandNames.ResultOk && result != WebSocketCommandNames.ResultPass && result != nameof(CommandResponse.NoChange))
                throw new GameRefusedException($"The game refused this: {result}.");
            return processed;
        }

        /// <summary>Tells the players about a change made without a lobby command (as the command's broadcast would), and fires its hooks.</summary>
        public Task TellAsync(string command, JToken data) =>
            Lobby.HandlePostCommand(Player, new WebSocketCommand
            {
                Command = command,
                Data = data,
                Result = WebSocketCommandNames.ResultOk,
                GameId = Lobby.GameId,
                PlayerId = Player.Id,
            });

        /// <summary>
        /// Open panels of a folder tree learn of folders made for a new entry (EnsureFolderPathCommand):
        /// they reload the tree. tree_add reaches every player unfiltered, so it holds only the new
        /// folders (named by the GM) and the tree's name, never the new entry's own (that carries its name).
        /// </summary>
        public Task AnnounceFoldersAsync(IReadOnlyCollection<TreeEntryDto> created, string entryType)
        {
            var entries = JArray.FromObject(created, JsonSerializer.Create(new JsonSerializerSettings
            {
                ContractResolver = new CamelCasePropertyNamesContractResolver(),
            }));
            entries.Add(new JObject { ["entryType"] = entryType });
            return TellAsync(WebSocketCommandNames.TreeAdd, entries);
        }
    }

    /// <summary>
    /// A game service refused what was asked: wrong input, or the game said no. The message is a
    /// sentence for whoever asked; the action engine names the step before it ("Map: ..."), the AI
    /// tools pass it to the model as it is.
    /// </summary>
    public sealed class GameRefusedException : Exception
    {
        public GameRefusedException(string message) : base(message) { }
    }
}
