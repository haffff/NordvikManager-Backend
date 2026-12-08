using NordvikManager.Application.Mapping;
using NordvikManager.Application.Extension;
using NordvikManager.Application.Services;
using NordvikManager.Domain.Entities.Interfaces;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Data.Contexts;
using NordvikManager.Domain.Entities.BattleMap;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace NordvikManager.Application.UnitTests
{
    /// <summary>
    /// Shared base for handler tests — a fresh InMemory DB + the real mapper + a
    /// permissive <see cref="IPermissionService"/> mock, constructed fresh per test
    /// method (xUnit creates a new instance of the test class for every [Fact]).
    /// </summary>
    public abstract class HandlerTestBase : IDisposable
    {
        protected readonly DndOneContext Db;
        protected readonly IMapper Mapper;
        protected readonly Mock<IPermissionService> PermissionsMock;
        // Unconfigured (Loose) — every Blob-storage test path never touches this; only
        // ManagedFile/Linked-storage tests need to Setup specific calls on it.
        protected readonly Mock<IFileStorageProvider> StorageMock = new();
        protected IFileStorageProvider Storage => StorageMock.Object;
        protected readonly Guid PlayerId = Guid.NewGuid();
        private readonly string _dbName = Guid.NewGuid().ToString();
        protected IServiceProvider TestServiceProvider { get; private set; }
        /// <summary>The server's settings (server-settings.json), in memory: defaults until a test changes them.</summary>
        protected readonly MemoryServerSettingsStore ServerSettings = new();

        protected HandlerTestBase()
        {
            var options = new DbContextOptionsBuilder<DndOneContext>()
                .UseInMemoryDatabase(_dbName)
                .Options;
            Db = new DndOneContext(options);

            // IPermissionService that always grants every permission
            PermissionsMock = new Mock<IPermissionService>();
            PermissionsMock.Setup(p => p.CheckIfHasPermissions(
                    It.IsAny<Guid>(), It.IsAny<IEntity>(), It.IsAny<Permission>()))
                .Returns(true);
            PermissionsMock.Setup(p => p.GetPermission(
                    It.IsAny<Guid>(), It.IsAny<IEntity>(), It.IsAny<bool>()))
                .Returns(Permission.All);
            PermissionsMock.Setup(p => p.SetGenericPermissions(
                    It.IsAny<IEntity>(), It.IsAny<Permission>()))
                .Returns(true);
            PermissionsMock.Setup(p => p.SetPermissions(
                    It.IsAny<Guid>(), It.IsAny<IEntity>(), It.IsAny<Permission?>()))
                .Returns(true);
            PermissionsMock.Setup(p => p.GetPermittedIds(
                    It.IsAny<Guid>(), It.IsAny<IEnumerable<Guid>>(), It.IsAny<Permission>()))
                .Returns((Guid _, IEnumerable<Guid> ids, Permission _) => ids.ToHashSet());
            PermissionsMock.Setup(p => p.UnsetPermission(
                    It.IsAny<Guid>(), It.IsAny<IEntity>(), It.IsAny<Permission>()))
                .Returns(true);

            // Wire the mapper and PermissionsExtension's service locator
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IMapper, AppMapper>();
            services.AddSingleton(PermissionsMock.Object);
            var sp = services.BuildServiceProvider();
            TestServiceProvider = sp;
            Mapper = sp.GetRequiredService<IMapper>();
            PermissionsExtension.ServiceProvider = sp;
        }

        // Build a game that already has the player in its Players list so that
        // GenericAddHandler.CheckPermissions / ThrowIfNoPermission pass.
        /// <summary>The game's AI switches (Settings → Game → AI), stored as the settings panel stores them.</summary>
        protected void SwitchAi(Guid gameId, bool llms, bool aiPlayers)
        {
            foreach (var (name, on) in new[] { (NordvikManager.Application.Commands.Agent.AiSwitches.LlmsProperty, llms), (NordvikManager.Application.Commands.Agent.AiSwitches.AiPlayersProperty, aiPlayers) })
            {
                var existing = Db.Properties.FirstOrDefault(p => p.ParentID == gameId && p.Name == name);
                if (existing != null)
                    existing.Value = on ? "true" : "false";
                else
                    Db.Properties.Add(new NordvikManager.Domain.Entities.BattleMap.PropertyModel { Id = Guid.NewGuid(), ParentID = gameId, Name = name, Value = on ? "true" : "false", EntityName = "GameModel" });
            }
            Db.SaveChanges();
        }

        protected GameModel BuildGame(Guid? gameId = null)
        {
            var id = gameId ?? Guid.NewGuid();
            var game = new GameModel
            {
                Id = id,
                Name = "Test Game",
                SystemPlayerId = Guid.NewGuid(),
                Maps = new List<MapModel>(),
                Players = new List<PlayerModel>
                {
                    new PlayerModel { Id = PlayerId, Name = "Tester" }
                },
            };
            Db.Games.Add(game);
            Db.SaveChanges();
            return game;
        }

        // A second game (BuildGame would add the same player twice).
        protected GameModel OtherGame()
        {
            var game = new GameModel { Id = Guid.NewGuid(), Name = "Other", SystemPlayerId = Guid.NewGuid(), Maps = new List<MapModel>(), Players = new List<PlayerModel>() };
            Db.Games.Add(game);
            Db.SaveChanges();
            return game;
        }

        protected NordvikManager.Application.DataTransferObjects.Game.PlayerDTO Player() =>
            new NordvikManager.Application.DataTransferObjects.Game.PlayerDTO { Id = PlayerId, Name = "Tester" };

        // A second context instance over the same InMemory DB, for reading back
        // state written by a handler under test without hitting the tracked instance.
        protected DndOneContext SeedContext() => new DndOneContext(
            new DbContextOptionsBuilder<DndOneContext>()
                .UseInMemoryDatabase(_dbName)
                .Options);

        public void Dispose() => Db.Dispose();
    }
}
