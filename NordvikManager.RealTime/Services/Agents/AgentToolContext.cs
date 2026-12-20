using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NordvikManager.Services.Implementations;
using NordvikManager.WebSockets.Core;
using MediatR;
using NordvikManager.WebSockets;
using Newtonsoft.Json.Linq;

namespace NordvikManager.Services.Agents
{
    /// <summary>What a running tool may use: the call, a mediator of its own scope, and the game's lobby.</summary>
    public sealed class AgentToolContext
    {
        public AgentToolContext(AgentCall call, IMediator mediator, GameLobby? lobby, bool gameChangesAllowed = true)
        {
            Call = call;
            Mediator = mediator;
            Lobby = lobby;
            GameChangesAllowed = gameChangesAllowed;
        }

        /// <summary>The game's "AIs may change this game" switch. Tools marked ChangesGame are refused before
        /// they run while it's off; a play tool that can also reach the game's settings (set_property on
        /// the game) checks it itself.</summary>
        public bool GameChangesAllowed { get; }

        public AgentCall Call { get; }
        public IMediator Mediator { get; }
        /// <summary>Null while nobody runs the game: changes need it, reads don't.</summary>
        public GameLobby? Lobby { get; }

        public Guid GameId => Call.GameId;
        public Guid ActorId => Call.Actor.Id ?? Guid.Empty;

        /// <summary>What a handler answers when there was nothing to change.</summary>
        public const string ResultNoChange = "NoChange";

        /// <summary>
        /// Runs a lobby command as the actor, exactly as if their client sent it, and turns the
        /// outcome into a result: a refusal (no permission, wrong arguments) is an error with its reason.
        /// </summary>
        public Task<WebSocketCommand> RunCommandAsync(string command, JToken? data, Action<WebSocketCommand>? configure = null) =>
            Game.RunAsync(command, data, configure);

        private GameCall? game;

        /// <summary>
        /// The tool's player in the running game, for the game services the action steps share
        /// (IMapService, IElementService, ...). Their refusals (<see cref="GameRefusedException"/>)
        /// reach the model as error results, as <see cref="AgentToolException"/> does.
        /// </summary>
        public GameCall Game => game ??= Lobby == null
            ? throw new AgentToolException("The game isn't running: the GM has to start a session first.")
            : new GameCall(Mediator, Lobby, Call.Actor, fromAgent: true);
    }
}
