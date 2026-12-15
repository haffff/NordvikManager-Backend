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
    public static class PlayerRequest
    {
        /// <summary>Why a question was taken back (request_closed's reason).</summary>
        public const string ReasonTimeout = "timeout";
        public const string ReasonStopped = "stopped";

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
            var answer = new TaskCompletionSource<WebSocketCommand>(TaskCreationOptions.RunContinuationsAsynchronously);
            var waiting = gameLobby.ActionProcessingService.InputHandler;
            waiting[token] = answer;

            gameLobby.SendToPlayer(new WebSocketCommand { Command = command, InputToken = token, Data = data }, who);

            // The run's stop signal (the GM stopping the action), when this runs inside one.
            var stop = ActionProcessingService.CurrentRunStop;
            using var expiry = new CancellationTokenSource(timeout);
            using var either = CancellationTokenSource.CreateLinkedTokenSource(expiry.Token, stop);
            using var _ = either.Token.Register(() =>
            {
                if (waiting.TryRemove(token, out var pending))
                    pending.TrySetCanceled();
            });

            try
            {
                return (await answer.Task).Data;
            }
            catch (TaskCanceledException)
            {
                var reason = stop.IsCancellationRequested ? ReasonStopped : ReasonTimeout;
                gameLobby.SendToPlayer(new WebSocketCommand
                {
                    Command = WebSocketCommandNames.CmdRequestClosed,
                    InputToken = token,
                    Data = JObject.FromObject(new { reason }),
                }, who);
                stop.ThrowIfCancellationRequested();
                return null;
            }
        }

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
