using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Agent;
using NordvikManager.Application.Commands.Assistant;
using NordvikManager.Application.Commands.Player.GetGamePlayers;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Entities;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Services.Assistant;
using NordvikManager.Services.Implementations;
using NordvikManager.WebRTC;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents
{
    /// <summary>The in-game assistant: /ai in chat, on the server's AI provider.</summary>
    public interface IAssistantService
    {
        /// <summary>
        /// Checks that <paramref name="asker"/> may ask now and takes the question: its
        /// <see cref="AssistantQuestion.Refusal"/> says why not, otherwise the caller
        /// <see cref="AssistantQuestion.Start"/>s it once the question is in the chat, or
        /// <see cref="AssistantQuestion.Cancel"/>s it when the question couldn't be posted.
        /// </summary>
        Task<AssistantQuestion> PrepareAsync(Guid gameId, PlayerDTO asker, string question, bool answerPublicly);
    }

    /// <summary>An /ai question: refused, or waiting to be started (or cancelled), once.</summary>
    public sealed class AssistantQuestion
    {
        private readonly Action? start;
        private readonly Action? cancel;
        private int done;

        private AssistantQuestion(string? refusal, Action? start, Action? cancel)
        {
            Refusal = refusal;
            this.start = start;
            this.cancel = cancel;
        }

        public static AssistantQuestion Refused(string reason) => new(reason, null, null);
        internal static AssistantQuestion Taken(Action start, Action cancel) => new(null, start, cancel);

        /// <summary>Why the asker can't ask now; null when the question was taken.</summary>
        public string? Refusal { get; }

        /// <summary>Answers it in the background.</summary>
        public void Start()
        {
            if (Interlocked.Exchange(ref done, 1) == 0)
                start?.Invoke();
        }

        /// <summary>Gives the asker their turn (and their daily question) back.</summary>
        public void Cancel()
        {
            if (Interlocked.Exchange(ref done, 1) == 0)
                cancel?.Invoke();
        }
    }

    /// <summary>
    /// /ai &lt;question&gt;: the server asks its AI provider (OpenAI-compatible, the server owner's
    /// key), which may use the same tools as MCP clients (<see cref="IAgentToolCatalog"/>) as the
    /// asking player, or as the AI player the GM chose for the game. The answer is a chat message
    /// marked AI, seen by the asker and the GMs (/ai! : by everyone). The game's GMs switch it on,
    /// choose who may ask, and cap the questions per player a day (GMs aren't capped).
    /// </summary>
    public sealed class AssistantService : IAssistantService
    {
        public const int MaxQuestionLength = 2000;
        public const int MaxAnswerLength = 4000;
        private const int MaxToolResultLength = 8000;
        // A question still "running" after this (never started: its chat message got lost) no longer blocks the asker.
        private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(15);

        private readonly IServiceScopeFactory scopeFactory;
        private readonly ILobbyRegistry lobbies;
        private readonly IAgentToolCatalog catalog;
        private readonly IChatModelClient model;
        private readonly ILogger<AssistantService> logger;
        private readonly TimeProvider time;
        private readonly ConcurrentDictionary<(Guid Game, Guid Player), (DateOnly Day, int Count)> usage = new();
        private readonly ConcurrentDictionary<(Guid Game, Guid Player), DateTimeOffset> running = new();

        public AssistantService(IServiceScopeFactory scopeFactory, ILobbyRegistry lobbies, IAgentToolCatalog catalog,
            IChatModelClient model, ILogger<AssistantService> logger, TimeProvider? time = null)
        {
            this.scopeFactory = scopeFactory;
            this.lobbies = lobbies;
            this.catalog = catalog;
            this.model = model;
            this.logger = logger;
            this.time = time ?? TimeProvider.System;
        }

        /// <summary>The last answer's task, for tests to wait on.</summary>
        public Task? LastRun { get; private set; }

        public async Task<AssistantQuestion> PrepareAsync(Guid gameId, PlayerDTO asker, string question, bool answerPublicly)
        {
            var refusal = await RefusalAsync(gameId, asker, question.Trim());
            if (refusal.Reason != null)
                return AssistantQuestion.Refused(refusal.Reason);
            var (config, lobby, actor, gms, key, counted) = refusal.Taken!.Value;
            question = question.Trim();

            void Release()
            {
                running.TryRemove(key, out _);
                if (counted)
                    Uncount(key);
            }

            return AssistantQuestion.Taken(
                start: () =>
                {
                    lobby.EventLog.Log("Info", "AI", $"{asker.Name} asked the AI assistant", asker.Name, new { question = AgentJson.Clip(question, 500), actsAs = actor.Name });
                    LastRun = Task.Run(async () =>
                    {
                        var answered = false;
                        try
                        {
                            var answer = await AnswerAsync(config, gameId, asker, actor, question);
                            answered = await DeliverAsync(gameId, asker, actor, gms, answer, answerPublicly);
                        }
                        catch (ChatModelException e)
                        {
                            Tell(gameId, asker, $"The AI assistant couldn't answer: {e.Message}");
                            lobby.EventLog.Log("Warning", "AI", $"The AI assistant couldn't answer {asker.Name}: {e.Message}", asker.Name);
                        }
                        catch (Exception e)
                        {
                            logger.LogError(e, "The assistant failed in game {GameId}", gameId);
                            Tell(gameId, asker, "The AI assistant couldn't answer: something went wrong on the server (the GM can see it in the event log).");
                            lobby.EventLog.Log("Error", "AI", $"The AI assistant failed: {e.Message}", asker.Name);
                        }
                        finally
                        {
                            // A question that got no answer doesn't use up one of the day's.
                            running.TryRemove(key, out _);
                            if (counted && !answered)
                                Uncount(key);
                        }
                    });
                },
                cancel: Release);
        }

        private readonly record struct Checked(string? Reason,
            (AssistantRunConfig Config, GameLobby Lobby, PlayerDTO Actor, List<Guid> Gms, (Guid, Guid) Key, bool Counted)? Taken);

        private async Task<Checked> RefusalAsync(Guid gameId, PlayerDTO asker, string question)
        {
            static Checked No(string reason) => new(reason, null);

            if (question.Length == 0)
                return No("Usage: /ai <question>, e.g. /ai who's next in the turn order? (/ai! answers for everyone)");
            if (question.Length > MaxQuestionLength)
                return No($"Ask in at most {MaxQuestionLength} characters.");
            if (asker.Id is not Guid askerId || asker.IsAgent || asker.System == true)
                return No("Only players can ask the AI assistant.");
            if (!lobbies.Games.TryGetValue(gameId, out var lobby))
                return No("The game isn't running.");

            AssistantRunConfig? config;
            List<PlayerDTO> players;
            using (var scope = scopeFactory.CreateScope())
            {
                var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                config = await mediator.Send(new GetAssistantRunConfigCommand { GameId = gameId });
                players = await mediator.Send(new GetGamePlayersCommand { GameId = gameId }) ?? new List<PlayerDTO>();
            }
            if (config == null)
                return No("The AI assistant isn't set up on this server: its owner sets an AI provider in Application Settings → AI assistant.");
            // The game's AI switches come first: off, there is no assistant at all.
            AiSwitchesDTO switches;
            using (var scope = scopeFactory.CreateScope())
                switches = await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new GetAiSwitchesCommand { GameId = gameId });
            if (switches.RefusalFor(false) is { } llmsOff)
                return No(llmsOff);
            if (!config.Enabled)
                return No("The AI assistant is off in this game; a GM can switch it on (Settings → AI assistant).");

            var isGm = await lobby.RunsGameAsync(asker);
            if (config.Access == AssistantAccess.Gms && !isGm)
                return No("Only the GMs may ask the AI assistant in this game.");

            // The AI player the GM chose, never the asker in its place: it may have fewer rights.
            var actor = asker;
            if (config.ActAsPlayerId is Guid actAs)
            {
                actor = players.FirstOrDefault(p => p.Id == actAs && p.IsAgent)!;
                if (actor == null)
                    return No("The AI player the assistant speaks as is gone; a GM can choose another (Settings → AI assistant).");
                if (switches.RefusalFor(true) is { } aiPlayersOff)
                    return No(aiPlayersOff);
            }

            var key = (gameId, askerId);
            if (!TryClaim(key))
                return No("The AI assistant is still answering your last question.");

            var counted = !isGm && config.DailyLimitPerPlayer > 0;
            if (counted && !TryCount(key, config.DailyLimitPerPlayer))
            {
                running.TryRemove(key, out _);
                return No($"You've asked the AI assistant {config.DailyLimitPerPlayer} times today, this game's daily limit.");
            }

            var gms = players.Where(IsGm).Select(p => p.Id!.Value).ToList();
            return new Checked(null, (config, lobby, actor, gms, key, counted));
        }

        private bool TryClaim((Guid, Guid) key)
        {
            var now = time.GetUtcNow();
            while (true)
            {
                if (running.TryAdd(key, now))
                    return true;
                if (!running.TryGetValue(key, out var since))
                    continue;
                if (now - since < StaleAfter)
                    return false;
                if (running.TryUpdate(key, now, since))
                    return true;
            }
        }

        private void Uncount((Guid, Guid) key)
        {
            var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
            while (usage.TryGetValue(key, out var current) && current.Day == today && current.Count > 0)
                if (usage.TryUpdate(key, (today, current.Count - 1), current))
                    return;
        }

        private bool TryCount((Guid, Guid) key, int limit)
        {
            var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
            while (true)
            {
                var current = usage.GetOrAdd(key, (today, 0));
                var next = current.Day == today ? (today, current.Count + 1) : (today, 1);
                if (next.Item2 > limit)
                    return false;
                if (usage.TryUpdate(key, next, current))
                    return true;
            }
        }

        private static bool IsGm(PlayerDTO p) =>
            p.Id != null && p.System != true && !p.IsAgent
            && (p.IsOwner == true || ((p.Permission ?? Permission.None) & Permission.Edit) == Permission.Edit);

        private async Task<string> AnswerAsync(AssistantRunConfig config, Guid gameId, PlayerDTO asker, PlayerDTO actor, string question)
        {
            var messages = new List<JsonObject>
            {
                new() { ["role"] = "system", ["content"] = SystemPrompt(config.GameName, asker, actor) },
                new() { ["role"] = "user", ["content"] = question },
            };
            var call = new AgentCall { GameId = gameId, Actor = actor, Origin = AgentOrigin.Assistant, InitiatedBy = asker.Name };
            // Only the tools the actor may use now: every round sends them all to the provider.
            var tools = new JsonArray((await catalog.ToolsForAsync(call)).Select(t => (JsonNode)new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = t.Name,
                    ["description"] = t.Description,
                    ["parameters"] = t.InputSchema.DeepClone(),
                },
            }).ToArray());

            // MaxToolRounds is the tool calls one question may make, however the model groups them.
            var callsLeft = config.MaxToolRounds;
            while (true)
            {
                // Out of tool calls: one last turn without tools, for an answer from what it has.
                var lastTurn = callsLeft <= 0;
                var reply = await model.CompleteAsync(config.Endpoint, messages, lastTurn ? null : tools);
                if (reply.ToolCalls.Count == 0 || lastTurn)
                    return string.IsNullOrWhiteSpace(reply.Content) ? "(The AI gave no answer.)" : reply.Content.Trim();

                messages.Add(reply.Message);
                foreach (var toolCall in reply.ToolCalls)
                {
                    AgentToolResult result;
                    if (callsLeft-- <= 0)
                        result = AgentToolResult.Error($"Not run: this question's {config.MaxToolRounds} tool calls are used up. Answer from what you have.");
                    else
                        try
                        {
                            using var args = JsonDocument.Parse(toolCall.Arguments);
                            result = await catalog.RunAsync(toolCall.Name, call, args.RootElement.Clone());
                        }
                        catch (JsonException)
                        {
                            result = AgentToolResult.Error("The arguments weren't valid JSON.");
                        }
                    messages.Add(new JsonObject
                    {
                        ["role"] = "tool",
                        ["tool_call_id"] = toolCall.Id,
                        ["content"] = AgentJson.Clip((result.IsError ? "Error: " : "") + result.Text, MaxToolResultLength),
                    });
                }
            }
        }

        private static string SystemPrompt(string gameName, PlayerDTO asker, PlayerDTO actor) =>
            $"You are the AI assistant in \"{gameName}\", a tabletop RPG game on Nordvik Manager. {asker.Name} asked you something in the game's chat. " +
            (actor.Id == asker.Id
                ? $"You act as {asker.Name}'s player and can do exactly what they may, through the tools. "
                : $"You act as {actor.Name}, the game's AI player, and can do exactly what it may, through the tools. ") +
            "Use the tools to look things up (start with get_game_overview when you need context) and to act when asked to; " +
            "never claim to have done something a tool refused or that you didn't do. Before deleting or clearing anything, ask first " +
            "unless the question clearly asked for it. Answer briefly, in plain text for a chat message " +
            "(no markdown headings or tables), in the language of the question.";

        // True when the answer is in the chat.
        private async Task<bool> DeliverAsync(Guid gameId, PlayerDTO asker, PlayerDTO actor, List<Guid> gms, string answer, bool answerPublicly)
        {
            if (!lobbies.Games.TryGetValue(gameId, out var lobby))
                return false;
            var command = new WebSocketCommand
            {
                Command = WebSocketCommandNames.CmdChatPush,
                GameId = gameId,
                Data = AgentJson.Clip(answer, MaxAnswerLength),
                FromAgent = true,
                Verbatim = true,
            };
            if (!answerPublicly)
            {
                command.RecipientId = asker.Id;
                command.VisibleTo = new[] { asker.Id!.Value, actor.Id!.Value }.Concat(gms).Distinct().ToList();
            }

            var processed = await lobby.HandleCommand(actor, command);
            if (processed.Command == WebSocketCommandNames.CmdChatPush && !processed.OnlyToSender)
                return true;
            Tell(gameId, asker, $"The AI assistant's answer couldn't be posted: {processed.Data}");
            return false;
        }

        /// <summary>A note to the asker alone, not kept in the chat.</summary>
        private void Tell(Guid gameId, PlayerDTO asker, string text)
        {
            if (!lobbies.Games.TryGetValue(gameId, out var lobby))
                return;
            lobby.SendToPlayer(new WebSocketCommand
            {
                Command = WebSocketCommandNames.CmdChatPush,
                GameId = gameId,
                Data = text,
                OnlyToSender = true,
                Result = WebSocketCommandNames.ResultOk,
            }, asker);
        }
    }
}
