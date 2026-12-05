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
using NordvikManager.Application.Commands.Assistant;
using NordvikManager.Application.Commands.Player.GetGamePlayers;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Entities;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Services.Assistant;
using NordvikManager.WebRTC;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents
{
    /// <summary>The in-game assistant: /ai in chat, on the server's AI provider.</summary>
    public interface IAssistantService
    {
        /// <summary>
        /// Starts answering <paramref name="question"/> for <paramref name="asker"/> in the background.
        /// Null when it started; otherwise why it can't (for the asker).
        /// </summary>
        Task<string?> StartAsync(Guid gameId, PlayerDTO asker, string question, bool answerPublicly);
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

        private readonly IServiceScopeFactory scopeFactory;
        private readonly ILobbyRegistry lobbies;
        private readonly IAgentToolCatalog catalog;
        private readonly IChatModelClient model;
        private readonly ILogger<AssistantService> logger;
        private readonly TimeProvider time;
        private readonly ConcurrentDictionary<(Guid Game, Guid Player), (DateOnly Day, int Count)> usage = new();
        private readonly ConcurrentDictionary<(Guid Game, Guid Player), byte> running = new();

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

        public async Task<string?> StartAsync(Guid gameId, PlayerDTO asker, string question, bool answerPublicly)
        {
            question = question.Trim();
            if (question.Length == 0)
                return "Usage: /ai <question>, e.g. /ai who's next in the turn order? (/ai! answers for everyone)";
            if (question.Length > MaxQuestionLength)
                return $"Ask in at most {MaxQuestionLength} characters.";
            if (asker.Id is not Guid askerId || asker.IsAgent || asker.System == true)
                return "Only players can ask the AI assistant.";
            if (!lobbies.Games.TryGetValue(gameId, out var lobby))
                return "The game isn't running.";

            AssistantRunConfig? config;
            List<PlayerDTO> players;
            using (var scope = scopeFactory.CreateScope())
            {
                var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                config = await mediator.Send(new GetAssistantRunConfigCommand { GameId = gameId });
                players = await mediator.Send(new GetGamePlayersCommand { GameId = gameId }) ?? new List<PlayerDTO>();
            }
            if (config == null)
                return "The AI assistant isn't set up on this server: its owner sets an AI provider in Application Settings → AI assistant.";
            if (!config.Enabled)
                return "The AI assistant is off in this game; a GM can switch it on (Settings → AI assistant).";

            var isGm = await lobby.RunsGameAsync(asker);
            if (config.Access == AssistantAccess.Gms && !isGm)
                return "Only the GMs may ask the AI assistant in this game.";

            var key = (gameId, askerId);
            if (!running.TryAdd(key, 0))
                return "The AI assistant is still answering your last question.";

            if (!isGm && config.DailyLimitPerPlayer > 0 && !TryCount(key, config.DailyLimitPerPlayer))
            {
                running.TryRemove(key, out _);
                return $"You've asked the AI assistant {config.DailyLimitPerPlayer} times today, this game's daily limit.";
            }

            var actor = config.ActAsPlayerId is Guid actAs ? players.FirstOrDefault(p => p.Id == actAs) ?? asker : asker;
            var gms = players.Where(IsGm).Select(p => p.Id!.Value).ToList();
            lobby.EventLog.Log("Info", "AI", $"{asker.Name} asked the AI assistant", asker.Name, new { question = AgentJson.Clip(question, 500), actsAs = actor.Name });

            LastRun = Task.Run(async () =>
            {
                try
                {
                    var answer = await AnswerAsync(config, gameId, asker, actor, question);
                    await DeliverAsync(gameId, asker, actor, gms, answer, answerPublicly);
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
                    running.TryRemove(key, out _);
                }
            });
            return null;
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
            var tools = new JsonArray(catalog.Tools.Select(t => (JsonNode)new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = t.Name,
                    ["description"] = t.Description,
                    ["parameters"] = t.InputSchema.DeepClone(),
                },
            }).ToArray());
            var call = new AgentCall { GameId = gameId, Actor = actor, Origin = AgentOrigin.Assistant, InitiatedBy = asker.Name };

            for (var round = 0; ; round++)
            {
                // Out of tool rounds: one last turn without tools, for an answer from what it has.
                var lastTurn = round >= config.MaxToolRounds;
                var reply = await model.CompleteAsync(config.Endpoint, messages, lastTurn ? null : tools);
                if (reply.ToolCalls.Count == 0 || lastTurn)
                    return string.IsNullOrWhiteSpace(reply.Content) ? "(The AI gave no answer.)" : reply.Content.Trim();

                messages.Add(reply.Message);
                foreach (var toolCall in reply.ToolCalls)
                {
                    AgentToolResult result;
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
            "never claim to have done something a tool refused or that you didn't do. Answer briefly, in plain text for a chat message " +
            "(no markdown headings or tables), in the language of the question.";

        private async Task DeliverAsync(Guid gameId, PlayerDTO asker, PlayerDTO actor, List<Guid> gms, string answer, bool answerPublicly)
        {
            if (!lobbies.Games.TryGetValue(gameId, out var lobby))
                return;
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
            if (processed.Command != WebSocketCommandNames.CmdChatPush)
                Tell(gameId, asker, $"The AI assistant's answer couldn't be posted: {processed.Data}");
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
