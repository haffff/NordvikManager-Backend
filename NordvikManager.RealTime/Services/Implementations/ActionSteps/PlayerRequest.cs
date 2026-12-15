using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>
    /// Asks one player something on their screen and waits for the answer (RequestUserInput,
    /// RequestTargets, RequestPoint): sends the command with an input token, which the client
    /// answers with input_value. When the wait ends without an answer (time is up, or the
    /// action was stopped) the player gets request_closed, so the question leaves their screen.
    /// </summary>
    /// <summary>
    /// A question waiting for a player's answer (in InputHandler): remembers who was asked, so
    /// GameLobby takes input_value for it only from them or from whoever edits the game.
    /// </summary>
    public sealed class PlayerAnswer : TaskCompletionSource<WebSocketCommand>
    {
        public PlayerAnswer(Guid? askedPlayerId) : base(TaskCreationOptions.RunContinuationsAsynchronously)
            => AskedPlayerId = askedPlayerId;

        public Guid? AskedPlayerId { get; }
    }

    public static class PlayerRequest
    {
        /// <summary>Why a question was taken back (request_closed's reason).</summary>
        public const string ReasonTimeout = "timeout";
        public const string ReasonStopped = "stopped";
        public const string ReasonAnswered = "answered";

        /// <summary>
        /// The answer; null when the player didn't answer in time or isn't connected. When the
        /// action running this step is stopped, throws <see cref="OperationCanceledException"/>
        /// so the action ends as stopped.
        /// </summary>
        public static Task<JToken?> AskAsync(GameLobby gameLobby, Dictionary<string, object> variables, string? player,
            string command, JObject data, TimeSpan? timeout)
        {
            var who = WhoAnswers(gameLobby, variables, player);
            return who == null ? Task.FromResult<JToken?>(null) : AskAsync(gameLobby, who, command, data, timeout ?? TimeSpan.FromMinutes(2));
        }

        /// <inheritdoc cref="AskAsync(GameLobby, Dictionary{string, object}, string?, string, JObject, TimeSpan?)"/>
        public static async Task<JToken?> AskAsync(GameLobby gameLobby, PlayerDTO who, string command, JToken data, TimeSpan timeout)
        {
            var token = Guid.NewGuid();
            var answer = new PlayerAnswer(who.Id);
            var waiting = gameLobby.ActionProcessingService.InputHandler;
            waiting[token] = answer;

            gameLobby.SendToPlayer(new WebSocketCommand { Command = command, InputToken = token, Data = data }, who);

            // Ends the wait unanswered; the first of time running out and the action being
            // stopped (the run's stop signal, when this runs inside one) gives the reason.
            string? endedBy = null;
            void End(string reason)
            {
                if (Interlocked.CompareExchange(ref endedBy, reason, null) == null && waiting.TryRemove(token, out var pending))
                    pending.TrySetCanceled();
            }
            var stop = ActionProcessingService.CurrentRunStop;
            using var expiry = new CancellationTokenSource(timeout);
            using var onExpiry = expiry.Token.Register(() => End(ReasonTimeout));
            using var onStop = stop.Register(() => End(ReasonStopped));

            try
            {
                var reply = await answer.Task;
                // Answered for the player (the GM's debug console, a game editor): their copy of
                // the question goes, so a later answer of theirs isn't lost without a word.
                if (reply.PlayerId != who.Id)
                    Close(gameLobby, who, token, ReasonAnswered);
                return reply.Data;
            }
            catch (TaskCanceledException)
            {
                Close(gameLobby, who, token, endedBy ?? ReasonTimeout);
                if (endedBy == ReasonStopped)
                    throw new OperationCanceledException(stop);
                return null;
            }
        }

        private static void Close(GameLobby gameLobby, PlayerDTO who, Guid token, string reason) =>
            gameLobby.SendToPlayer(new WebSocketCommand
            {
                Command = WebSocketCommandNames.CmdRequestClosed,
                InputToken = token,
                Data = JObject.FromObject(new { reason }),
            }, who);

        // The given player (id or name), else the one who ran the action; only when connected.
        private static PlayerDTO? WhoAnswers(GameLobby gameLobby, Dictionary<string, object> variables, string? player)
        {
            if (string.IsNullOrWhiteSpace(player))
            {
                var triggering = variables.TryGetValue("Player", out var p) ? p as PlayerDTO : null;
                return triggering == null ? null : gameLobby.ConnectedPlayers.Keys.FirstOrDefault(x => x.Id == triggering.Id);
            }
            var wanted = player.Trim();
            return gameLobby.ConnectedPlayers.Keys.FirstOrDefault(x =>
                x.Id?.ToString() == wanted || string.Equals(x.Name?.Trim(), wanted, StringComparison.OrdinalIgnoreCase));
        }
    }
}
