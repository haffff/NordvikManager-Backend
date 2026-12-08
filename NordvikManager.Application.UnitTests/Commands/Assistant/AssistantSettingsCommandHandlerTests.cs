using System.Text.Json.Nodes;
using NordvikManager.Application.Commands.Assistant;
using NordvikManager.Application.Commands.ServerSettings;
using NordvikManager.Application.DataTransferObjects.Assistant;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.DataTransferObjects.ServerSettings;
using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Entities;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Entities.Interfaces;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Services.Assistant;
using NordvikManager.Infrastructure.Services.Proxy;
using NordvikManager.Infrastructure.Services.Sandbox;
using NordvikManager.Infrastructure.Services.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace NordvikManager.Application.UnitTests.Commands.Assistant
{
    // The in-game assistant's settings: the server's AI provider (local admin; the key never
    // leaves the server) and each game's switch, who may ask and the daily limit (GMs).
    public class AssistantSettingsCommandHandlerTests : HandlerTestBase, IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "nordvik-assistant-" + Guid.NewGuid().ToString("N"));
        private readonly ServerSettingsOptions options;
        private readonly ServerSettingsStore store;
        private readonly GameModel game;
        private readonly Guid aliceId = Guid.NewGuid();
        private readonly Guid narratorId = Guid.NewGuid();

        public AssistantSettingsCommandHandlerTests()
        {
            options = new ServerSettingsOptions { FilePath = Path.Combine(folder, "server-settings.json") };
            store = new ServerSettingsStore(options);

            game = BuildGame();
            game.MasterId = PlayerId;
            foreach (var p in new[] { new PlayerModel { Id = aliceId, Name = "Alice" }, new PlayerModel { Id = narratorId, Name = "Narrator", IsAgent = true } })
            {
                Db.Players.Add(p);
                game.Players.Add(p);
            }
            Db.SaveChanges();
            PermissionsMock.Setup(p => p.CheckIfHasPermissions(aliceId, It.IsAny<IEntity>(), Permission.Edit)).Returns(false);
        }

        public new void Dispose()
        {
            base.Dispose();
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }

        private ServerSettingsView View() => new(store, options, ProxyOptions.From(Array.Empty<string>()),
            new SandboxOrigins(new ConfigurationBuilder().Build(), NullLogger<SandboxOrigins>.Instance),
            AddonRegistryOptions.FromConfiguration(new ConfigurationBuilder().Build()));

        private Task<ServerSettingsDTO> SetServer(string? url, string? model, string? key = null, bool clear = false, int rounds = 6, int timeout = 60) =>
            new SetAssistantServerSettingsCommandHandler(Db, Mapper, View()).Handle(new SetAssistantServerSettingsCommand
            {
                BaseUrl = url, Model = model, ApiKey = key, ClearApiKey = clear, MaxToolRounds = rounds, TimeoutSeconds = timeout,
            }, default);

        private Task<GameAssistantSettingsDTO> SetGame(PlayerDTO by, bool enabled = true, AssistantAccess access = AssistantAccess.Everyone, int limit = 5, Guid? actAs = null) =>
            new SetGameAssistantSettingsCommandHandler(Db, Mapper, store).Handle(new SetGameAssistantSettingsCommand
            {
                GameId = game.Id, Player = by, Enabled = enabled, Access = access, DailyLimitPerPlayer = limit, ActAsPlayerId = actAs,
            }, default);

        private Task<GameAssistantSettingsDTO> GetGame(PlayerDTO by) =>
            new GetGameAssistantSettingsCommandHandler(Db, Mapper, store).Handle(new GetGameAssistantSettingsCommand { GameId = game.Id, Player = by }, default);

        private Task<AssistantRunConfig?> RunConfig() =>
            new GetAssistantRunConfigCommandHandler(Db, Mapper, store).Handle(new GetAssistantRunConfigCommand { GameId = game.Id }, default);

        private PlayerDTO Alice() => new() { Id = aliceId, Name = "Alice" };

        [Fact]
        public async Task ServerSettings_SaveTheProvider_ButNeverSendTheKeyBack()
        {
            var dto = await SetServer("https://api.openai.com/v1/", "gpt-4.1-mini", key: "sk-secret");

            Assert.Equal("https://api.openai.com/v1", dto.Assistant.BaseUrl);
            Assert.True(dto.Assistant.HasApiKey);
            Assert.DoesNotContain("sk-secret", System.Text.Json.JsonSerializer.Serialize(dto));
            Assert.Equal("sk-secret", store.Load().Assistant.ApiKey);
        }

        [Fact]
        public async Task ServerSettings_KeepTheKey_UnlessCleared_OrTheAddressChanges()
        {
            await SetServer("https://api.openai.com/v1", "gpt-4.1-mini", key: "sk-secret");

            await SetServer("https://api.openai.com/v1", "gpt-4.1");
            Assert.Equal("sk-secret", store.Load().Assistant.ApiKey);

            // A new address never gets the old key.
            await SetServer("https://evil.example/v1", "gpt-4.1");
            Assert.Null(store.Load().Assistant.ApiKey);

            await SetServer("https://evil.example/v1", "gpt-4.1", key: "sk-other");
            await SetServer("https://evil.example/v1", "gpt-4.1", clear: true);
            Assert.Null(store.Load().Assistant.ApiKey);
        }

        [Theory]
        [InlineData("ftp://x.example", "m", 6, 60)]
        [InlineData("not a url", "m", 6, 60)]
        [InlineData("https://x.example", null, 6, 60)]
        [InlineData(null, "m", 6, 60)]
        [InlineData("https://x.example", "m", 0, 60)]
        [InlineData("https://x.example", "m", 6, 1)]
        public async Task ServerSettings_RefuseWhatCantWork(string? url, string? model, int rounds, int timeout)
        {
            await Assert.ThrowsAsync<ServerSettingsException>(() => SetServer(url, model, rounds: rounds, timeout: timeout));
        }

        [Fact]
        public async Task TestConnection_AsksTheSavedProvider_WithItsKey()
        {
            await SetServer("http://localhost:11434/v1", "llama3.2", key: "k");
            var client = new Mock<IChatModelClient>();
            client.Setup(c => c.CompleteAsync(It.IsAny<ChatModelEndpoint>(), It.IsAny<IReadOnlyList<JsonObject>>(), null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ChatModelReply { Content = " OK " });

            var reply = await new TestAssistantConnectionCommandHandler(Db, Mapper, store, client.Object).Handle(new TestAssistantConnectionCommand(), default);

            Assert.Equal("OK", reply);
            client.Verify(c => c.CompleteAsync(It.Is<ChatModelEndpoint>(e => e.BaseUrl == "http://localhost:11434/v1" && e.Model == "llama3.2" && e.ApiKey == "k"),
                It.IsAny<IReadOnlyList<JsonObject>>(), null, It.IsAny<CancellationToken>()));
        }

        [Fact]
        public async Task TestConnection_WithoutAProvider_SaysSo()
        {
            await Assert.ThrowsAsync<ServerSettingsException>(() =>
                new TestAssistantConnectionCommandHandler(Db, Mapper, store, Mock.Of<IChatModelClient>()).Handle(new TestAssistantConnectionCommand(), default));
        }

        [Fact]
        public async Task GameSettings_StartOff_GmsOnly_AndSayWhetherTheServerHasAProvider()
        {
            var before = await GetGame(Alice());
            Assert.False(before.Enabled);
            Assert.Equal(AssistantAccess.Gms, before.Access);
            Assert.False(before.ServerConfigured);
            Assert.False(before.CanEdit);

            await SetServer("https://api.openai.com/v1", "gpt-4.1-mini", key: "sk-secret");
            var after = await GetGame(Player());
            Assert.True(after.ServerConfigured);
            Assert.Equal("gpt-4.1-mini", after.Model);
            Assert.True(after.CanEdit);
        }

        [Fact]
        public async Task GameSettings_AreTheGmsToChange()
        {
            var saved = await SetGame(Player(), access: AssistantAccess.Everyone, limit: 3, actAs: narratorId);

            Assert.True(saved.Enabled);
            Assert.Equal(narratorId, (await GetGame(Alice())).ActAsPlayerId);
            await Assert.ThrowsAsync<PermissionException>(() => SetGame(Alice()));
        }

        [Fact]
        public async Task GameSettings_ActOnlyAsOneOfTheGamesAiPlayers_WithinLimits()
        {
            await Assert.ThrowsAsync<WrongArgumentsException>(() => SetGame(Player(), actAs: aliceId));
            await Assert.ThrowsAsync<WrongArgumentsException>(() => SetGame(Player(), actAs: Guid.NewGuid()));
            await Assert.ThrowsAsync<WrongArgumentsException>(() => SetGame(Player(), limit: -1));
            await Assert.ThrowsAsync<WrongArgumentsException>(() => SetGame(Player(), access: (AssistantAccess)7));
        }

        [Fact]
        public async Task RunConfig_IsNull_UntilTheServerHasAProvider_ThenCarriesTheKeyAndTheGamesChoices()
        {
            await SetGame(Player(), limit: 4);
            Assert.Null(await RunConfig());

            await SetServer("https://api.openai.com/v1", "gpt-4.1-mini", key: "sk-secret", rounds: 3, timeout: 30);
            var config = await RunConfig();

            Assert.NotNull(config);
            Assert.Equal("sk-secret", config!.Endpoint.ApiKey);
            Assert.Equal(TimeSpan.FromSeconds(30), config.Endpoint.Timeout);
            Assert.Equal(3, config.MaxToolRounds);
            Assert.True(config.Enabled);
            Assert.Equal(4, config.DailyLimitPerPlayer);
        }
    }
}
