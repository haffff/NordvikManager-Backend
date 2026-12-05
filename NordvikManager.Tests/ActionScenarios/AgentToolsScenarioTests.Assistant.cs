using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Data.Contexts;
using NordvikManager.Domain.Entities;
using NordvikManager.Domain.Entities.Chat;
using NordvikManager.Domain.Entities.Security;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Infrastructure.Services.Assistant;
using NordvikManager.Infrastructure.Services.Settings;
using NordvikManager.Services.Agents;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // The in-game assistant (/ai): the server's AI provider (a scripted model here) answers with
    // the same tools MCP clients get, as the asking player or the game's AI player, through the
    // real lobby and chat.
    public partial class AgentToolsScenarioTests
    {
        private readonly MemorySettingsStore settingsStore = new();
        private readonly ScriptedModel model = new();

        private void ProviderSet(int rounds = 6) => settingsStore.Update(s =>
        {
            s.Assistant.BaseUrl = "https://ai.example/v1";
            s.Assistant.Model = "test-model";
            s.Assistant.ApiKey = "sk-test";
            s.Assistant.MaxToolRounds = rounds;
        });

        private void GameSettings(bool enabled = true, AssistantAccess access = AssistantAccess.Everyone, int limit = 0, Guid? actAs = null)
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            db.Set<AssistantSettingsModel>().Add(new AssistantSettingsModel { GameId = gameId, Enabled = enabled, Access = access, DailyLimitPerPlayer = limit, ActAsPlayerId = actAs });
            db.SaveChanges();
        }

        private async Task<WebSocketCommand> Ask(PlayerDTO who, string text)
        {
            var processed = await lobby.HandleCommand(who, new WebSocketCommand { Command = WebSocketCommandNames.CmdChatPush, GameId = gameId, Data = text });
            if (services.GetRequiredService<IAssistantService>() is AssistantService { LastRun: { } run })
                await run;
            return processed;
        }

        private List<Guid> ReadersOf(Guid modelId)
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            return db.Set<PermissionModel>().Where(p => p.ModelID == modelId).Select(p => p.PlayerID).ToList();
        }

        private List<WebSocketCommand> Sent(PlayerDTO to)
        {
            lock (sent)
                return sent.Where(x => x.To == to).Select(x => x.Command).ToList();
        }

        [Fact]
        public async Task Ai_WithoutAProvider_TellsTheAsker_AndKeepsNothing()
        {
            GameSettings();

            var processed = await Ask(player, "/ai who's here?");

            Assert.True(processed.OnlyToSender);
            Assert.Contains("isn't set up on this server", processed.Data.ToString());
            Assert.Empty(StoredMessages());
            Assert.Empty(model.Requests);
        }

        [Fact]
        public async Task Ai_AnswersPrivately_AfterUsingTools_AsTheAsker()
        {
            ProviderSet();
            GameSettings();
            model.Script(
                ScriptedModel.Calls(("call_1", "get_game_overview", "{}")),
                ScriptedModel.Says("Ana and GM are here."));

            await Ask(player, "/ai who's here?");

            // The model got the tools, then the tool's result for its call.
            Assert.Equal(2, model.Requests.Count);
            Assert.NotNull(model.Requests[0].Tools);
            var toolMessage = model.Requests[1].Messages.Last();
            Assert.Equal("tool", toolMessage["role"]!.ToString());
            Assert.Contains("Table", toolMessage["content"]!.ToString());

            var messages = StoredMessages().OrderBy(m => m.Created).ToList();
            Assert.Equal(2, messages.Count);
            var (question, answer) = (messages[0], messages[1]);
            Assert.Equal("/ai who's here?", question.Content);
            Assert.False(question.ViaAgent);
            Assert.Equal("Ana and GM are here.", answer.Content);
            Assert.True(answer.ViaAgent);
            Assert.Equal(player.Id, answer.PlayerId);
            // Seen by the asker and the GM, not by everyone.
            Assert.Equal(new[] { gm.Id!.Value, player.Id!.Value }.OrderBy(x => x), ReadersOf(answer.Id).OrderBy(x => x));
            Assert.Equal(new[] { gm.Id!.Value, player.Id!.Value }.OrderBy(x => x), ReadersOf(question.Id).OrderBy(x => x));
            Assert.Contains(lobby.EventLog.GetEntries(), e => e.Category == "AI" && e.Message.Contains("asked the AI assistant"));
        }

        [Fact]
        public async Task AiBang_AnswersForEveryone()
        {
            ProviderSet();
            GameSettings();
            model.Script(ScriptedModel.Says("Roll for initiative!"));

            await Ask(player, "/ai! say something");

            var answer = Assert.Single(StoredMessages(), m => m.ViaAgent);
            Assert.DoesNotContain(gm.Id!.Value, ReadersOf(answer.Id));
            Assert.Contains(Sent(gm), c => c.Command == WebSocketCommandNames.CmdChatPush && c.Data.ToString() == "Roll for initiative!");
        }

        [Fact]
        public async Task Ai_ActsAsTheGamesAiPlayer_WhenTheGmChoseOne()
        {
            ProviderSet();
            var narrator = await AddAgent(gm, "Narrator");
            GameSettings(actAs: narrator.Id);
            model.Script(ScriptedModel.Says("I am the narrator."));

            await Ask(player, "/ai who are you?");

            var answer = Assert.Single(StoredMessages(), m => m.ViaAgent);
            Assert.Equal(narrator.Id, answer.PlayerId);
        }

        [Fact]
        public async Task Ai_IsForGmsOnly_WhenTheGmSaysSo()
        {
            ProviderSet();
            GameSettings(access: AssistantAccess.Gms);
            model.Script(ScriptedModel.Says("Hello GM."));

            var refused = await Ask(player, "/ai hello");
            Assert.Contains("Only the GMs", refused.Data.ToString());

            await Ask(gm, "/ai hello");
            Assert.Single(StoredMessages(), m => m.ViaAgent);
        }

        [Fact]
        public async Task Ai_StopsAtTheDailyLimit_ForPlayersNotGms()
        {
            ProviderSet();
            GameSettings(limit: 1);
            model.Script(ScriptedModel.Says("One."), ScriptedModel.Says("GM one."), ScriptedModel.Says("GM two."));

            await Ask(player, "/ai first");
            var second = await Ask(player, "/ai second");
            Assert.Contains("daily limit", second.Data.ToString());

            await Ask(gm, "/ai a");
            await Ask(gm, "/ai b");
            Assert.Equal(3, StoredMessages().Count(m => m.ViaAgent));
        }

        [Fact]
        public async Task Ai_IsOff_UntilTheGmSwitchesItOn()
        {
            ProviderSet();

            var refused = await Ask(gm, "/ai hello");

            Assert.Contains("off in this game", refused.Data.ToString());
        }

        [Fact]
        public async Task Ai_ProviderErrors_GoToTheAskerAlone()
        {
            ProviderSet();
            GameSettings();
            model.Script(_ => throw new ChatModelException("The AI provider refused (401): bad key"));

            await Ask(player, "/ai hello");

            Assert.DoesNotContain(StoredMessages(), m => m.ViaAgent);
            Assert.Contains(Sent(player), c => c.Data?.ToString().Contains("bad key") == true);
            Assert.DoesNotContain(Sent(gm), c => c.Data?.ToString().Contains("bad key") == true);
        }

        [Fact]
        public async Task Ai_AnswerIsShownAsWritten_NeverRunAsACommand()
        {
            ProviderSet();
            GameSettings();
            model.Script(ScriptedModel.Says("/r 100d100"));

            await Ask(player, "/ai trick");

            var answer = Assert.Single(StoredMessages(), m => m.ViaAgent);
            Assert.Equal("/r 100d100", answer.Content);
            Assert.False(answer.IsTemplate);
        }

        [Fact]
        public async Task Ai_RunsOutOfToolRounds_ThenAnswersWithoutTools()
        {
            ProviderSet(rounds: 2);
            GameSettings();
            model.Script(
                ScriptedModel.Calls(("a", "get_game_overview", "{}")),
                ScriptedModel.Calls(("b", "get_game_overview", "{}")),
                ScriptedModel.Says("Done looking."));

            await Ask(player, "/ai keep looking");

            Assert.Equal(3, model.Requests.Count);
            Assert.Null(model.Requests[2].Tools);
            Assert.Single(StoredMessages(), m => m.ViaAgent && m.Content == "Done looking.");
        }

        [Fact]
        public async Task Ai_CountsToolCalls_NotTurns()
        {
            ProviderSet(rounds: 2);
            GameSettings();
            model.Script(
                ScriptedModel.Calls(("a", "get_game_overview", "{}"), ("b", "read_chat", "{}"), ("c", "roll", "{\"dice\":\"1d20\"}")),
                ScriptedModel.Says("Two looks were enough."));

            await Ask(player, "/ai do many things at once");

            // Two calls ran; the third was answered "not run", and the next turn had no tools.
            Assert.Equal(2, model.Requests.Count);
            Assert.Null(model.Requests[1].Tools);
            var results = model.Requests[1].Messages.Where(m => m["role"]!.ToString() == "tool").ToList();
            Assert.Equal(new[] { "a", "b", "c" }, results.Select(m => m["tool_call_id"]!.ToString()));
            Assert.StartsWith("Error: Not run", results[2]["content"]!.ToString());
            Assert.DoesNotContain(StoredMessages(), m => m.IsTemplate); // no roll was made
        }

        [Fact]
        public async Task Ai_RefusesWhenItsAiPlayerIsGone_InsteadOfActingAsTheAsker()
        {
            ProviderSet();
            GameSettings(actAs: Guid.NewGuid());

            var refused = await Ask(gm, "/ai do something");

            Assert.True(refused.OnlyToSender);
            Assert.Contains("is gone", refused.Data.ToString());
            Assert.Empty(model.Requests);
        }

        [Fact]
        public async Task Ai_RemovingItsAiPlayer_ClearsTheChoice()
        {
            var narrator = await AddAgent(gm, "Narrator");
            GameSettings(actAs: narrator.Id);

            using (var scope = services.CreateScope())
                await scope.ServiceProvider.GetRequiredService<MediatR.IMediator>()
                    .Send(new NordvikManager.Application.Commands.Player.KickPlayer.KickPlayerCommand { PlayerId = narrator.Id!.Value });

            using var check = services.CreateScope();
            var db = (DndOneContext)check.ServiceProvider.GetRequiredService<IDbContext>();
            Assert.Null(db.Set<AssistantSettingsModel>().Single(s => s.GameId == gameId).ActAsPlayerId);
        }

        [Fact]
        public async Task AiBang_InCapitals_AnswersForEveryoneToo()
        {
            ProviderSet();
            GameSettings();
            model.Script(ScriptedModel.Says("Loud and clear."));

            await Ask(player, "/AI! can everyone hear this?");

            var answer = Assert.Single(StoredMessages(), m => m.ViaAgent);
            Assert.DoesNotContain(gm.Id!.Value, ReadersOf(answer.Id));
        }

        [Fact]
        public async Task Ai_QuestionsWithoutAnAnswer_DontUseUpTheDailyLimit()
        {
            ProviderSet();
            GameSettings(limit: 1);
            model.Script(_ => throw new ChatModelException("The AI provider can't be reached (down)."), ScriptedModel.Says("Back up."));

            await Ask(player, "/ai first");
            var second = await Ask(player, "/ai second");

            Assert.False(second.OnlyToSender);
            Assert.Single(StoredMessages(), m => m.ViaAgent && m.Content == "Back up.");
        }

        [Fact]
        public async Task Ai_TheQuestionReachesPlayers_BeforeAnyAnswer()
        {
            ProviderSet();
            GameSettings();
            model.Script(_ => throw new ChatModelException("The AI provider's address isn't a web address."));

            await Ask(player, "/ai quick one");

            var toAsker = Sent(player).Select(c => c.Data?.ToString()).ToList();
            var question = toAsker.FindIndex(d => d == "/ai quick one");
            var error = toAsker.FindIndex(d => d?.Contains("couldn't answer") == true);
            Assert.True(question >= 0 && error > question, string.Join(" | ", toAsker));
        }

        private sealed class MemorySettingsStore : IServerSettingsStore
        {
            private ServerSettings settings = new();
            public ServerSettings Load() => System.Text.Json.JsonSerializer.Deserialize<ServerSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;
            public string? LoadError => null;
            public ServerSettings Update(Action<ServerSettings> change)
            {
                change(settings);
                return Load();
            }
            public event Action<ServerSettings>? Changed { add { } remove { } }
        }

        private sealed class ScriptedModel : IChatModelClient
        {
            private readonly Queue<Func<List<JsonObject>, ChatModelReply>> replies = new();
            public List<(List<JsonObject> Messages, JsonArray? Tools)> Requests { get; } = new();

            public void Script(params Func<List<JsonObject>, ChatModelReply>[] steps)
            {
                foreach (var step in steps)
                    replies.Enqueue(step);
            }

            public static Func<List<JsonObject>, ChatModelReply> Says(string text) =>
                _ => new ChatModelReply { Content = text, Message = new JsonObject { ["role"] = "assistant", ["content"] = text } };

            public static Func<List<JsonObject>, ChatModelReply> Calls(params (string Id, string Name, string Args)[] calls) =>
                _ => new ChatModelReply
                {
                    ToolCalls = calls.Select(c => new ChatToolCall(c.Id, c.Name, c.Args)).ToList(),
                    Message = new JsonObject { ["role"] = "assistant", ["content"] = null },
                };

            public Task<ChatModelReply> CompleteAsync(ChatModelEndpoint endpoint, IReadOnlyList<JsonObject> messages, JsonArray? tools, CancellationToken cancellationToken = default)
            {
                var copy = messages.Select(m => (JsonObject)m.DeepClone()).ToList();
                Requests.Add((copy, tools));
                Assert.Equal("sk-test", endpoint.ApiKey);
                return Task.FromResult(replies.Dequeue()(copy));
            }
        }
    }
}
