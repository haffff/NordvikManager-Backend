using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Chat.GetMessages;
using NordvikManager.Application.Commands.Player.GetGamePlayers;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    public sealed class ReadChatTool : IAgentTool
    {
        public string Name => "read_chat";
        public string Description =>
            "The latest chat messages you can see, oldest first: who wrote it, when, the text " +
            "(rolls come as a roll card in JSON), and whether it was a whisper or sent by an AI.";
        public JsonObject InputSchema => AgentArgs.Schema(("limit", "integer", "How many messages (1-100, default 20).", false));
        public bool ReadOnly => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var limit = AgentArgs.Int(args, "limit", 20, 1, 100);
            var messages = await context.Mediator.Send(new GetMessagesCommand
            {
                GameID = context.GameId,
                PlayerID = context.ActorId,
                Size = limit,
                Page = 0,
                Filter = string.Empty,
            });
            var names = (await context.Mediator.Send(new GetGamePlayersCommand { GameId = context.GameId }))
                .Where(p => p.Id != null)
                .ToDictionary(p => p.Id!.Value, p => p.Name);

            return AgentToolResult.Json(messages
                .OrderBy(m => m.Created)
                .Select(m => new
                {
                    from = names.TryGetValue(m.PlayerId, out var from) ? from : "System",
                    at = m.Created,
                    text = AgentJson.Clip(m.Data, 600),
                    whisperTo = m.RecipientId is Guid to && names.TryGetValue(to, out var toName) ? toName : null,
                    viaAi = m.ViaAgent ? true : (bool?)null,
                }));
        }
    }

    public sealed class SendChatTool : IAgentTool
    {
        public string Name => "send_chat";
        public string Description =>
            "Says something in the game chat as your player, marked as sent by an AI. Chat commands work: " +
            "\"/w <player> <text>\" whispers, \"/gm <text>\" writes only to the GM, and the game's own " +
            "commands (\"/help\" lists them). For dice use the roll tool.";
        public JsonObject InputSchema => AgentArgs.Schema(("text", "string", "The message, or a chat command.", true));
        public bool ReadOnly => false;

        public const int MaxLength = 4000;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var text = AgentArgs.RequiredString(args, "text").Trim();
            if (text.Length > MaxLength)
                throw new AgentToolException($"The message is too long: at most {MaxLength} characters.");
            if (text.StartsWith("/c ", StringComparison.OrdinalIgnoreCase) || text.Equals("/c", StringComparison.OrdinalIgnoreCase))
                throw new AgentToolException("\"/c\" runs a command in a player's browser; an AI can't use it.");

            var processed = await context.RunCommandAsync(WebSocketCommandNames.CmdChatPush, new JValue(text));
            // A command answered to the sender alone (help, "no player named ...") isn't chat: pass it on.
            if (processed.OnlyToSender)
                return AgentToolResult.Ok(processed.Data?.ToString() ?? "Done.");
            return AgentToolResult.Ok("Sent.");
        }
    }

    public sealed class RollTool : IAgentTool
    {
        private static double? Number(JToken? token) =>
            token != null && token.Type is JTokenType.Integer or JTokenType.Float ? token.Value<double>() : null;

        public string Name => "roll";
        public string Description =>
            "Rolls dice in the chat as your player and returns the result, e.g. \"1d20+5\" or \"4d6\". " +
            "private: true rolls so only you and the GM see it.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("dice", "string", "Dice expression, e.g. 1d20+5.", true),
            ("private", "boolean", "Only you and the GM see it.", false));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var dice = AgentArgs.RequiredString(args, "dice").Trim();
            if (dice.Contains(' ') || dice.Length > 100)
                throw new AgentToolException("\"dice\" is one expression without spaces, e.g. 2d6+3.");
            var command = (AgentArgs.Bool(args, "private") ? "/gr " : "/r ") + dice;

            var processed = await context.RunCommandAsync(WebSocketCommandNames.CmdChatPush, new JValue(command));
            var card = processed.Data?.ToString();
            // The chat shows a roll card (JSON); the model gets what was rolled and the total.
            // The dice are rolled by now: whatever the card looks like, this reports it, never fails.
            JToken? roll = null;
            try
            {
                roll = JObject.Parse(card ?? "{}")["roll"];
            }
            catch (Newtonsoft.Json.JsonException)
            {
                // not a roll card: an answer such as "Invalid Roll"
            }
            if (roll == null)
                return AgentToolResult.Ok(card ?? "Rolled.");
            return AgentToolResult.Json(new
            {
                dice,
                result = Number(roll["result"]),
                rolled = roll["rolled"]?.ToString(),
                successes = Number(roll["successCount"]),
                failures = Number(roll["failureCount"]),
                @private = AgentArgs.Bool(args, "private") ? true : (bool?)null,
            });
        }
    }
}
