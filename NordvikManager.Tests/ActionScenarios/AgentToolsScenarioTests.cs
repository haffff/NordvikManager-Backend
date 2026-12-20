using NordvikManager.Application;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Entities.Security;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Data.Contexts;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Entities.Chat;
using NordvikManager.Services;
using NordvikManager.Services.Agents;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebRTC;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using NordvikManager.WebSockets.Handlers;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // The AI tools (MCP and the assistant share them) act exactly as their player could:
    // real lobby, handlers and permissions over an in-memory SQLite game; only the players'
    // browsers are stood in for.
    [Collection("ActionScenarios")]
    public partial class AgentToolsScenarioTests : IDisposable
    {
        private readonly SqliteConnection keepAlive;
        private readonly ServiceProvider services;
        private readonly GameLobby lobby;
        private readonly LobbyRegistry registry = new();
        private readonly AgentToolCatalog catalog;
        private readonly List<(PlayerDTO To, WebSocketCommand Command)> sent = new();
        private readonly Guid gameId = Guid.NewGuid();
        private readonly PlayerDTO gm, player;
        // How a connected player answers an action's delete question (DeleteConfirmation): Yes, so
        // tests that delete through actions run on; null leaves it unanswered (as a closed tab).
        private string? deleteAnswer = NordvikManager.Services.Implementations.ActionSteps.DeleteConfirmation.Yes;
        private readonly List<(PlayerDTO To, string Message)> deleteQuestions = new();

        public AgentToolsScenarioTests()
        {
            var connectionString = $"Data Source=agenttools{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
            keepAlive = new SqliteConnection(connectionString);
            keepAlive.Open();
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["UseSqlite"] = "true",
                ["ConnectionStrings:DBData"] = connectionString,
                ["AddonsConfiguration:MainRepository"] = "http://localhost/unused",
            }).Build();

            var collection = new ServiceCollection();
            collection.AddLogging();
            collection.AddSingleton<IConfiguration>(config);
            InfrastructureLayerModule.Register(collection, config);
            ApplicationLayerModule.Register(collection, config);
            // The in-game assistant (AgentToolsScenarioTests.Assistant.cs): settings in memory, a scripted model.
            Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.Replace(collection,
                ServiceDescriptor.Singleton<NordvikManager.Infrastructure.Interfaces.IServerSettingsStore>(settingsStore));
            collection.AddSingleton<NordvikManager.Infrastructure.Services.Assistant.IChatModelClient>(model);
            collection.AddSingleton<ILobbyRegistry>(registry);
            collection.AddSingleton<IAgentToolCatalog>(sp => new AgentToolCatalog(sp.GetServices<IAgentTool>(),
                sp.GetRequiredService<IServiceScopeFactory>(), registry, NullLogger<AgentToolCatalog>.Instance));
            collection.AddSingleton<IAssistantService, AssistantService>();
            collection.AddScoped<NordvikManager.Application.Interfaces.IGameEventLogger, LobbyGameEventLogger>();
            collection.AddSingleton<IPlaybackService, NordvikManager.Services.Implementations.PlaybackService>();
            NordvikManager.RealTimeLayerModule.RegisterGameServices(collection);
            collection.AddScoped(typeof(IActionProcessingService), typeof(IActionProcessingService).Assembly
                .GetType("NordvikManager.Services.Implementations.ActionProcessingService")!);
            foreach (var type in typeof(GameLobby).Assembly.GetTypes().Where(t => !t.IsAbstract && t.IsClass))
            {
                if (typeof(IWebSocketHandler).IsAssignableFrom(type)) collection.AddScoped(typeof(IWebSocketHandler), type);
                if (typeof(IActionStepDefinition).IsAssignableFrom(type)) collection.AddSingleton(typeof(IActionStepDefinition), type);
                if (typeof(IAgentTool).IsAssignableFrom(type)) collection.AddSingleton(typeof(IAgentTool), type);
            }
            services = collection.BuildServiceProvider();
            ApplicationLayerModule.AfterBuild(services);

            gm = new PlayerDTO { Id = Guid.NewGuid(), Name = "GM", IsOwner = true };
            player = new PlayerDTO { Id = Guid.NewGuid(), Name = "Ana" };
            var systemId = Guid.NewGuid();

            using (var scope = services.CreateScope())
            {
                var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
                db.Database.EnsureCreated();
                db.Add(new GameModel
                {
                    Id = gameId, Name = "Table", MasterId = gm.Id!.Value, SystemPlayerId = systemId,
                    Players = new List<PlayerModel>
                    {
                        new() { Id = gm.Id.Value, Name = gm.Name },
                        new() { Id = player.Id!.Value, Name = player.Name },
                        new() { Id = systemId, Name = "System", System = true },
                    },
                });
                db.Set<PermissionModel>().AddRange(
                    new PermissionModel { Id = Guid.NewGuid(), ModelID = gameId, PlayerID = gm.Id.Value, Permission = Permission.All },
                    new PermissionModel { Id = Guid.NewGuid(), ModelID = gameId, PlayerID = systemId, Permission = Permission.All },
                    new PermissionModel { Id = Guid.NewGuid(), ModelID = gameId, PlayerID = player.Id.Value, Permission = Permission.Read });
                // AI is opt-in per game (Settings → Game → AI): on here; AgentToolsScenarioTests.Switches.cs turns it off.
                db.AddRange(
                    new PropertyModel { Id = Guid.NewGuid(), ParentID = gameId, Name = NordvikManager.Application.Commands.Agent.AiSwitches.LlmsProperty, Value = "true", EntityName = "GameModel" },
                    new PropertyModel { Id = Guid.NewGuid(), ParentID = gameId, Name = NordvikManager.Application.Commands.Agent.AiSwitches.AiPlayersProperty, Value = "true", EntityName = "GameModel" },
                    new PropertyModel { Id = Guid.NewGuid(), ParentID = gameId, Name = NordvikManager.Application.Commands.Agent.AiSwitches.GameChangesProperty, Value = "true", EntityName = "GameModel" });
                db.SaveChanges();
            }

            lobby = new GameLobby(services.GetRequiredService<IServiceScopeFactory>())
            {
                GameId = gameId,
                SystemPlayer = new PlayerDTO { Id = systemId, Name = "System", System = true },
            };
            lobby.ConnectedPlayers[gm] = new List<IPlayerConnection> { Connection(gm) };
            lobby.ConnectedPlayers[player] = new List<IPlayerConnection> { Connection(player) };
            registry.Games[gameId] = lobby;

            catalog = new AgentToolCatalog(services.GetServices<IAgentTool>(), services.GetRequiredService<IServiceScopeFactory>(),
                registry, NullLogger<AgentToolCatalog>.Instance);
        }

        public void Dispose()
        {
            services.Dispose();
            keepAlive.Dispose();
        }

        private IPlayerConnection Connection(PlayerDTO who)
        {
            var connection = new Mock<IPlayerConnection>();
            connection.Setup(c => c.SendMessageToPlayer(It.IsAny<object>()))
                .Callback<object>(m =>
                {
                    if (m is not WebSocketCommand c)
                        return;
                    lock (sent) sent.Add((who, c));
                    AnswerDeleteQuestion(who, c);
                })
                .ReturnsAsync(true);
            return connection.Object;
        }

        private void AnswerDeleteQuestion(PlayerDTO who, WebSocketCommand c)
        {
            if (c.Command != "request_input" || c.InputToken is not { } token
                || c.Data?["message"]?.ToString() is not { } message || !message.Contains("is about to delete"))
                return;
            lock (deleteQuestions) deleteQuestions.Add((who, message));
            if (deleteAnswer != null && lobby.ActionProcessingService.InputHandler.TryRemove(token, out var pending))
                pending.TrySetResult(new WebSocketCommand { Data = deleteAnswer });
        }

        private Task<AgentToolResult> Run(PlayerDTO actor, string tool, object? args = null) =>
            catalog.RunAsync(tool, new AgentCall { GameId = gameId, Actor = actor, Origin = AgentOrigin.Mcp, InitiatedBy = actor.Name },
                JsonSerializer.SerializeToElement(args ?? new { }));

        private List<WebSocketCommand> ChatTo(PlayerDTO who)
        {
            lock (sent)
                return sent.Where(x => x.To == who && x.Command.Command == WebSocketCommandNames.CmdChatPush).Select(x => x.Command).ToList();
        }

        private List<MessageModel> StoredMessages()
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            return db.Set<MessageModel>().ToList();
        }

        private async Task<PlayerDTO> AddAgent(PlayerDTO by, string name, Guid? owner = null)
        {
            var processed = await lobby.HandleCommand(by, new WebSocketCommand
            {
                Command = WebSocketCommandNames.AgentPlayerAdd,
                Data = new JObject { ["name"] = name, ["ownerPlayerId"] = owner },
            });
            Assert.Equal(WebSocketCommandNames.ResultOk, processed.Result);
            return processed.Data!.ToObject<PlayerDTO>()!;
        }

        [Fact]
        public async Task SendChat_PostsAsThePlayer_MarkedAsAi()
        {
            var result = await Run(player, "send_chat", new { text = "I search the room." });

            Assert.False(result.IsError, result.Text);
            var toGm = Assert.Single(ChatTo(gm));
            Assert.Equal("I search the room.", toGm.Data!.ToString());
            Assert.True(toGm.ViaAgent);
            Assert.Equal(player.Id, toGm.PlayerId);
            var stored = Assert.Single(StoredMessages());
            Assert.True(stored.ViaAgent);
        }

        [Fact]
        public async Task SendChat_FromAPlayer_IsNotMarked_WhateverTheClientSends()
        {
            var json = new WebSocketCommand { Command = WebSocketCommandNames.CmdChatPush, Data = "hi", ViaAgent = true };
            await lobby.HandleCommand(player, json);

            Assert.False(Assert.Single(ChatTo(gm)).ViaAgent);
            Assert.False(Assert.Single(StoredMessages()).ViaAgent);
        }

        [Fact]
        public async Task SendChat_CommandAnsweredToTheSender_ComesBackToTheModel()
        {
            var result = await Run(player, "send_chat", new { text = "/w Nobody hello" });

            Assert.False(result.IsError, result.Text);
            Assert.Contains("No player named", result.Text);
            Assert.Empty(ChatTo(gm));
        }

        [Fact]
        public async Task SendChat_RefusesClientCommands()
        {
            var result = await Run(player, "send_chat", new { text = "/c Chat.SendMessage" });

            Assert.True(result.IsError);
            Assert.Empty(StoredMessages());
        }

        [Fact]
        public async Task Roll_ReturnsTheRoll_AndEveryoneSeesIt()
        {
            var result = await Run(player, "roll", new { dice = "2d6+3" });

            Assert.False(result.IsError, result.Text);
            var roll = JObject.Parse(result.Text);
            Assert.Equal("2d6+3", roll["dice"]!.ToString());
            Assert.InRange(roll["result"]!.Value<int>(), 5, 15);
            Assert.Single(ChatTo(gm));
        }

        [Fact]
        public async Task SetProperty_OnTheGame_IsRefusedToAPlayer_AllowedToTheGm()
        {
            var refused = await Run(player, "set_property", new { parentId = "game", name = "weather", value = "rain" });
            Assert.True(refused.IsError, refused.Text);

            var done = await Run(gm, "set_property", new { parentId = "game", name = "weather", value = "rain" });
            Assert.False(done.IsError, done.Text);

            var updated = await Run(gm, "set_property", new { parentId = "game", name = "weather", value = "snow" });
            Assert.False(updated.IsError, updated.Text);

            var read = await Run(player, "get_properties", new { parentId = "game", name = "weather" });
            Assert.Contains("snow", read.Text);
        }

        [Fact]
        public async Task ProtectedProperty_IsNeverRead_OrSet()
        {
            using (var scope = services.CreateScope())
            {
                var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
                db.Add(new PropertyModel { Id = Guid.NewGuid(), ParentID = gameId, Name = "api_token", Value = "secret-123", IsProtected = true, EntityName = "GameModel" });
                db.SaveChanges();
            }

            var read = await Run(gm, "get_properties", new { parentId = "game" });
            Assert.DoesNotContain("secret-123", read.Text);

            var set = await Run(gm, "set_property", new { parentId = "game", name = "api_token", value = "x" });
            Assert.True(set.IsError);
            Assert.Contains("protected", set.Text);
        }

        [Fact]
        public async Task AgentPlayer_ActsWithItsOwnRights_AndItsChatIsMarked()
        {
            var narrator = await AddAgent(gm, "Narrator");
            Assert.True(narrator.IsAgent);

            var said = await Run(narrator, "send_chat", new { text = "The door creaks open." });
            Assert.False(said.IsError, said.Text);
            Assert.True(ChatTo(player).Last().ViaAgent);

            // Read on the game only, like a joining player: it can't change the game.
            var refused = await Run(narrator, "set_property", new { parentId = "game", name = "weather", value = "fog" });
            Assert.True(refused.IsError, refused.Text);
        }

        [Fact]
        public async Task AgentPlayerAdd_IsRefusedToAPlayer()
        {
            var processed = await lobby.HandleCommand(player, new WebSocketCommand
            {
                Command = WebSocketCommandNames.AgentPlayerAdd,
                Data = new JObject { ["name"] = "Sneaky" },
            });

            Assert.Equal(WebSocketCommandNames.ErrorPermission, processed.Command);
        }

        [Fact]
        public async Task AgentPlayerAdd_ReachesEveryone_InCamelCase()
        {
            await AddAgent(gm, "Narrator");

            WebSocketCommand toPlayer;
            lock (sent)
                toPlayer = sent.Single(x => x.To == player && x.Command.Command == WebSocketCommandNames.AgentPlayerAdd).Command;
            Assert.Equal("Narrator", toPlayer.Data!["name"]!.ToString());
            Assert.True(toPlayer.Data["isAgent"]!.Value<bool>());
            Assert.Null(toPlayer.Data["Name"]);
        }

        // The model gets refusals and replies meant for the sender; the player's own open
        // browser doesn't (they didn't do anything).
        [Fact]
        public async Task Refusals_AndRepliesToTheSender_StayWithTheAi()
        {
            var refused = await Run(player, "set_property", new { parentId = "game", name = "weather", value = "rain" });
            var reply = await Run(player, "send_chat", new { text = "/w Nobody hello" });

            Assert.True(refused.IsError);
            Assert.Contains("No player named", reply.Text);
            lock (sent)
                Assert.DoesNotContain(sent, x => x.To == player);
        }

        [Fact]
        public async Task Overview_CountsCoGmsAsGms()
        {
            using (var scope = services.CreateScope())
            {
                var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
                db.Set<PermissionModel>().Single(p => p.ModelID == gameId && p.PlayerID == player.Id).Permission = Permission.Read | Permission.Edit;
                db.SaveChanges();
            }

            var overview = JObject.Parse((await Run(player, "get_game_overview")).Text);

            Assert.True(overview["you"]!["isGm"]!.Value<bool>());
            Assert.Contains(overview["players"]!, p => p["name"]!.ToString() == "Ana" && p["isGm"]?.Value<bool>() == true);
        }

        [Fact]
        public async Task Overview_ListsPlayers_WithAgentsMarked()
        {
            await AddAgent(gm, "Narrator");

            var result = await Run(player, "get_game_overview");

            Assert.False(result.IsError, result.Text);
            var overview = JObject.Parse(result.Text);
            Assert.Equal("Ana", overview["you"]!["name"]!.ToString());
            Assert.Contains(overview["players"]!, p => p["name"]!.ToString() == "Narrator" && p["isAgent"]?.Value<bool>() == true);
            Assert.DoesNotContain(overview["players"]!, p => p["name"]!.ToString() == "System");
        }

        [Fact]
        public async Task ChangingTools_NeedARunningGame_ReadsDoNot()
        {
            registry.Games.TryRemove(gameId, out _);

            var said = await Run(player, "send_chat", new { text = "anyone?" });
            Assert.True(said.IsError);
            Assert.Contains("isn't running", said.Text);

            var overview = await Run(player, "get_game_overview");
            Assert.False(overview.IsError, overview.Text);
        }

        [Fact]
        public async Task Changes_GoToTheEventLog_WithWhoAskedForThem()
        {
            await Run(player, "send_chat", new { text = "hello" });

            var entry = Assert.Single(lobby.EventLog.GetEntries(), e => e.Category == "AI");
            Assert.Equal("Ana", entry.Player);
            Assert.Contains("send_chat", entry.Message);
        }

        [Fact]
        public async Task UnknownTool_AndBadArguments_AreErrorsForTheModel()
        {
            Assert.True((await Run(player, "format_disk")).IsError);

            var missing = await Run(player, "move_element", new { left = 1, top = 2 });
            Assert.True(missing.IsError);
            Assert.Contains("elementId", missing.Text);
        }

        private List<ActionModel> StoredActions()
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            return db.Set<ActionModel>().ToList();
        }

        private static object RollAction(string stepType = "RollDice") => new
        {
            prefix = "my",
            name = "check",
            description = "A d20 check.",
            hook = 0,
            content = new object[] { new { Type = stepType, Data = new { DiceString = "1d20", PrintToChat = true } } },
        };

        [Fact]
        public async Task CreateAction_ByTheGm_AddsItSwitchedOff_AndItRunsByName()
        {
            var result = await Run(gm, "create_action", RollAction());

            Assert.False(result.IsError, result.Text);
            Assert.Contains("\"call\":\"my/check\"", result.Text);
            var stored = Assert.Single(StoredActions());
            Assert.Equal("check", stored.Name);
            Assert.False(stored.IsEnabled);
            Assert.Contains("RollDice", stored.Content);

            var run = await Run(gm, "run_action", new { name = "my/check" });
            Assert.False(run.IsError, run.Text);
        }

        [Fact]
        public async Task CreateAction_IsRefusedToAPlayer()
        {
            var result = await Run(player, "create_action", RollAction());

            Assert.True(result.IsError);
            Assert.Empty(StoredActions());
        }

        [Fact]
        public async Task CreateAction_WithAnUnknownStep_NamesIt_AndAddsNothing()
        {
            var result = await Run(gm, "create_action", new
            {
                name = "nested",
                content = new object[]
                {
                    new { Type = "RollDice", Data = new { DiceString = "1d6" } },
                    new { Type = "If", Data = new { Then = new object[] { new { Type = "MakeCoffee", Data = new { } } } } },
                },
            });

            Assert.True(result.IsError);
            Assert.Contains("MakeCoffee", result.Text);
            Assert.Contains("ACTIONS.md", result.Text);
            Assert.Empty(StoredActions());
        }

        [Fact]
        public void EveryTool_HasAnObjectSchema_AndAUniqueName()
        {
            var tools = services.GetServices<IAgentTool>().ToList();
            Assert.NotEmpty(tools);
            Assert.Equal(tools.Count, tools.Select(t => t.Name).Distinct().Count());
            Assert.All(tools, t =>
            {
                Assert.Matches("^[a-z][a-z_]*$", t.Name);
                Assert.Equal("object", t.InputSchema["type"]!.ToString());
                Assert.False(string.IsNullOrWhiteSpace(t.Description));
            });
        }
    }
}
