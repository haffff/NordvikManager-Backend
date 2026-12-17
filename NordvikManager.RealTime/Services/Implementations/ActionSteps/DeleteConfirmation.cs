using MediatR;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Player.DeleteConfirm;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>
    /// Before an action's first delete (a map, view, element, card, material, folder, template or
    /// layout), someone confirms it: the player who started the action, or, for a hook or the
    /// server's own run, a GM. "Yes, don't ask again" is remembered for that player, in this game,
    /// for the started action's prefix (an addon's, or "" for the game's own actions:
    /// PlayerModel.SkipDeleteConfirmFor). One yes covers the rest of the run, the actions it calls
    /// included. No, no answer in time, or nobody to ask: the action stops before deleting.
    /// Steps can't confirm for anyone: the run's state is an object in the variables, which steps
    /// (writing text and JSON) can't make, and the remembered prefixes live on the player, where no
    /// step writes.
    /// </summary>
    public static class DeleteConfirmation
    {
        public const string Key = "__deleteConfirm";
        public const string Yes = "Yes";
        public const string No = "No";
        public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

        /// <summary>One run's confirmation, shared with the actions it calls. Nothing of it shows in
        /// a script's vars or the editor's trace (VariableSnapshot): it serializes as {}.</summary>
        [Newtonsoft.Json.JsonObject(Newtonsoft.Json.MemberSerialization.OptIn)]
        public sealed class Run
        {
            public Run(PlayerDTO? startedBy, string? prefix, string? actionName)
            {
                StartedBy = startedBy;
                Prefix = prefix ?? string.Empty;
                ActionName = actionName ?? string.Empty;
            }

            /// <summary>Who started the action themselves; null: a hook or the server (a GM is asked).</summary>
            public PlayerDTO? StartedBy { get; }
            public string Prefix { get; }
            public string ActionName { get; }
            public bool Confirmed { get; set; }
        }

        /// <summary>The caller's run when there is one (an action called by another), else a new one.</summary>
        public static Run For(Dictionary<string, object>? callerVariables, PlayerDTO? startedBy, string? prefix, string? actionName) =>
            callerVariables != null && callerVariables.TryGetValue(Key, out var caller) && caller is Run run
                ? run
                : new Run(startedBy, prefix, actionName);

        /// <summary>"Yes, don't ask again for ..." for this prefix.</summary>
        public static string RememberAnswer(string prefix) =>
            string.IsNullOrEmpty(prefix) ? "Yes, don't ask again for this game's own actions" : $"Yes, don't ask again for {prefix}";

        /// <summary>
        /// Returns once the delete may go ahead; throws <see cref="ActionExitException"/> when it was
        /// turned down (or not answered), <see cref="ActionProcessException"/> when nobody can be asked.
        /// </summary>
        /// <param name="what">What it deletes, e.g. "a card".</param>
        public static async Task EnsureAsync(IMediator mediator, GameLobby lobby, Dictionary<string, object> variables, string step, string what)
        {
            // The engine puts one in every run; gone means a step wrote over its key. Never guess
            // whose run it is (a guessed prefix could match a "don't ask again").
            if (!variables.TryGetValue(Key, out var value) || value is not Run run)
                throw new ActionProcessException($"{step}: can't ask anyone to confirm deleting {what}: the variable '{Key}' was overwritten.");
            if (run.Confirmed)
                return;

            var who = await WhoToAskAsync(mediator, lobby, run);
            if (who == null)
                throw new ActionProcessException($"{step}: nobody to confirm deleting {what}: the GM isn't connected.");

            var skipped = await mediator.Send(new GetSkippedDeleteConfirmsCommand { GameId = lobby.GameId, PlayerId = who.Id ?? Guid.Empty });
            if (skipped.Contains(run.Prefix, StringComparer.Ordinal))
            {
                run.Confirmed = true;
                return;
            }

            var remember = RememberAnswer(run.Prefix);
            var whose = string.IsNullOrEmpty(run.Prefix) ? "one of this game's own actions" : $"from {run.Prefix}";
            var data = JToken.FromObject(new
            {
                message = $"The action '{run.ActionName}' ({whose}) is about to delete {what}. Go ahead?",
                showDialog = true,
                defaultValue = string.Empty,
                options = new[] { Yes, No, remember },
            });
            var answer = (await PlayerRequest.AskAsync(lobby, variables, who.Id?.ToString(), "request_input", (JObject)data, Timeout))?.ToString();

            if (answer == remember)
                await mediator.Send(new SetSkipDeleteConfirmCommand { GameId = lobby.GameId, PlayerId = who.Id ?? Guid.Empty, Prefix = run.Prefix, Skip = true });
            if (answer == Yes || answer == remember)
            {
                run.Confirmed = true;
                return;
            }
            throw new ActionExitException($"{step}: {who.Name} didn't confirm deleting {what}, so the action stopped.");
        }

        // The player who started it (unless an AI drives them: it can't answer a dialog), else a
        // connected GM, the owner first.
        private static async Task<PlayerDTO?> WhoToAskAsync(IMediator mediator, GameLobby lobby, Run run)
        {
            if (run.StartedBy is { IsAgent: false, System: not true } starter)
                return starter;

            var connected = lobby.ConnectedPlayers.Keys.Where(p => !p.IsAgent && p.System != true).ToList();
            foreach (var player in connected.OrderByDescending(p => p.IsOwner == true))
                if (await UiDelivery.IsGmAsync(mediator, lobby, player))
                    return player;
            return null;
        }
    }
}
