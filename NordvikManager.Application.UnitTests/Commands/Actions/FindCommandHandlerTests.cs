using NordvikManager.Application.Commands.Actions.Find;
using NordvikManager.Domain.Entities;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Entities.Resources;
using NordvikManager.Domain.Enums;
using Newtonsoft.Json.Linq;
using ActionModel = NordvikManager.Domain.Entities.BattleMap.ActionModel;
using CardModel = NordvikManager.Domain.Entities.BattleMap.CardModel;
using ElementDetailModel = NordvikManager.Domain.Entities.BattleMap.ElementDetailModel;

namespace NordvikManager.Application.UnitTests.Commands.Actions
{
    // Find (the action step behind "Find tokens / cards / …"): one query per kind, results in
    // a fixed shape an action can rely on, always limited to the game.
    public class FindCommandHandlerTests : SqliteHandlerTestBase
    {
        private readonly Guid gameId = Guid.NewGuid();
        private readonly Guid mapId = Guid.NewGuid(), otherMapId = Guid.NewGuid();
        private readonly Guid goblin = Guid.NewGuid(), rat = Guid.NewGuid(), wall = Guid.NewGuid(), farToken = Guid.NewGuid();
        private readonly Guid goblinCard = Guid.NewGuid(), template = Guid.NewGuid(), copy = Guid.NewGuid();
        private readonly Guid battleMapId = Guid.NewGuid();

        public FindCommandHandlerTests()
        {
            using var seed = SeedContext();
            var game = new GameModel
            {
                Id = gameId, Name = "g", MasterId = PlayerId, SystemPlayerId = Guid.NewGuid(),
                Players = new List<PlayerModel>
                {
                    new() { Id = PlayerId, Name = "GM", Color = "red" },
                    new() { Id = Guid.NewGuid(), Name = "Wizard" },
                    new() { Id = Guid.NewGuid(), Name = "System", System = true },
                },
                Maps = new List<MapModel>
                {
                    new()
                    {
                        Id = mapId, Name = "Cave", GridSize = 50, Width = 1000, Height = 800,
                        Elements = new List<ElementModel>
                        {
                            // Centres: goblin (125,125), rat (175,125), far token (1025,1025).
                            Element(goblin, "Goblin", 100, 100, isToken: true, cardId: goblinCard),
                            Element(rat, "Rat", 150, 100, isToken: true),
                            Element(farToken, "Far", 1000, 1000, isToken: true),
                            Element(wall, "Wall", 0, 0, isToken: false),
                        },
                    },
                    new() { Id = otherMapId, Name = "Town", GridSize = 70, Elements = new List<ElementModel> { Element(Guid.NewGuid(), "Guard", 0, 0, isToken: true) } },
                },
                Cards = new List<CardModel>
                {
                    new() { Id = goblinCard, Name = "Goblin", Description = "" },
                    new() { Id = template, Name = "Monster", Description = "", IsTemplate = true },
                    new() { Id = copy, Name = "Monster copy", Description = "", IsHidden = true },
                },
                Actions = new List<ActionModel> { new() { Id = Guid.NewGuid(), Name = "attack", Prefix = "dnd5e", Content = "[]" } },
                Layouts = new List<LayoutModel> { new() { Id = Guid.NewGuid(), Name = "Main", Value = "{}" } },
            };
            seed.Games.Add(game);
            seed.BattleMaps!.Add(new NordvikManager.Domain.Entities.BattleMap.BattleMapModel { Id = battleMapId, Name = "Table", MapId = mapId, Game = game });
            seed.Properties.AddRange(
                new PropertyModel { Id = Guid.NewGuid(), EntityName = "CardModel", Name = "potworny", Value = "1", ParentID = goblinCard, Card = game.Cards[0] },
                new PropertyModel { Id = Guid.NewGuid(), EntityName = "CardModel", Name = "potworny", Value = "1", ParentID = template, Card = game.Cards[1] });
            // Another game's token, never found.
            seed.Games.Add(new GameModel
            {
                Id = Guid.NewGuid(), Name = "other", SystemPlayerId = Guid.NewGuid(),
                Maps = new List<MapModel> { new() { Id = Guid.NewGuid(), Name = "Cave", Elements = new List<ElementModel> { Element(Guid.NewGuid(), "Spy", 0, 0, isToken: true) } } },
            });
            seed.SaveChanges();
        }

        private static ElementModel Element(Guid id, string name, int left, int top, bool isToken, Guid? cardId = null)
        {
            var details = new List<ElementDetailModel>
            {
                new() { Id = Guid.NewGuid(), Key = "name", Value = name, Type = "String" },
                new() { Id = Guid.NewGuid(), Key = "left", Value = left.ToString(), Type = "Number" },
                new() { Id = Guid.NewGuid(), Key = "top", Value = top.ToString(), Type = "Number" },
                new() { Id = Guid.NewGuid(), Key = "width", Value = "50", Type = "Number" },
                new() { Id = Guid.NewGuid(), Key = "height", Value = "50", Type = "Number" },
                new() { Id = Guid.NewGuid(), Key = "scaleX", Value = "1", Type = "Number" },
                new() { Id = Guid.NewGuid(), Key = "scaleY", Value = "1", Type = "Number" },
                new() { Id = Guid.NewGuid(), Key = "type", Value = isToken ? "image" : "rect", Type = "String" },
            };
            if (isToken)
                details.Add(new() { Id = Guid.NewGuid(), Key = "isToken", Value = "true", Type = "Boolean" });
            if (cardId != null)
                details.Add(new() { Id = Guid.NewGuid(), Key = "tokenData", Value = "{\"cardId\":\"" + cardId + "\"}", Type = "Object" });
            return new ElementModel { Id = id, Details = details };
        }

        private Task<List<JObject>> Find(FindCommand command)
        {
            command.GameId = gameId;
            return new FindCommandHandler(Db, Mapper).Handle(command, CancellationToken.None);
        }

        private static IEnumerable<string?> Names(List<JObject> found) => found.Select(x => (string?)x["name"]).OrderBy(x => x);

        // hidden: no player who isn't a GM sees it, by its permissions or its layer.
        [Fact]
        public async Task Tokens_SayWhetherPlayersSeeThem()
        {
            using (var seed = SeedContext())
            {
                var wizard = seed.Players.Single(p => p.Name == "Wizard").Id;
                seed.Permissions.AddRange(
                    new() { ModelID = goblin, All = true, Permission = Permission.Read },
                    new() { ModelID = rat, All = true, Permission = Permission.None },
                    new() { ModelID = rat, PlayerID = PlayerId, Permission = Permission.All },
                    new() { ModelID = farToken, PlayerID = wizard, Permission = Permission.Read });
                seed.SaveChanges();
            }
            async Task<string> Hidden() => string.Join(",", Names((await Find(new FindCommand { What = "tokens", MapId = mapId })).Where(x => (bool)x["hidden"]!).ToList()));
            Assert.Equal("Rat", await Hidden());

            using (var seed = SeedContext())
            {
                seed.Elements.Single(e => e.Id == goblin).Layer = 101;
                seed.Properties.Add(new PropertyModel { EntityName = "GameModel", ParentID = gameId, Name = "customLayers", Value = "[{\"id\":\"a\",\"fields\":{\"name\":\"Ambush\",\"layerId\":\"101\",\"hidden\":\"false\",\"gmOnly\":\"true\"}}]" });
                // A co-GM isn't one of the players.
                seed.Permissions.Add(new() { ModelID = gameId, PlayerID = seed.Players.Single(p => p.Name == "Wizard").Id, Permission = Permission.All });
                seed.SaveChanges();
            }
            Db.ChangeTracker.Clear(); // else the goblin read before
            Assert.Equal("Far,Goblin,Rat", await Hidden());
        }

        [Fact]
        public async Task Tokens_OfAMap_WithTheirCentreAndCard()
        {
            var found = await Find(new FindCommand { What = "tokens", MapId = mapId });

            Assert.Equal(new[] { "Far", "Goblin", "Rat" }, Names(found));
            var g = found.Single(x => (string?)x["name"] == "Goblin");
            Assert.Equal(goblin.ToString(), (string?)g["id"]);
            Assert.Equal(125, (double)g["x"]!);
            Assert.Equal(125, (double)g["y"]!);
            Assert.Equal(50, (double)g["w"]!);
            Assert.Equal(goblinCard.ToString(), (string?)g["cardId"]);
            Assert.Equal(mapId.ToString(), (string?)g["mapId"]);
            Assert.Null((string?)found.Single(x => (string?)x["name"] == "Rat")["cardId"]);
        }

        [Fact]
        public async Task Tokens_WithCardOnly()
        {
            Assert.Equal(new[] { "Goblin" }, Names(await Find(new FindCommand { What = "tokens", MapId = mapId, WithCard = true })));
        }

        // Areas on the Cave map (50 px squares). Centres: goblin (125,125), rat (175,125), far (1025,1025).
        private FindCommand InArea(string area) => area switch
        {
            // 4 squares = 200 px from (150,125): goblin and rat, not the far one.
            "NearAPoint_WithinRadiusInSquares" => new() { NearX = 150, NearY = 125, Radius = 4 },
            "NearAToken_ExcludesItself" => new() { NearElementId = goblin, Radius = 2 },
            // The same areas as markers (AreaShape): a cone from the goblin, 2 squares long.
            "Cone_FromATokenTowardAnother" => new() { NearElementId = goblin, Shape = "cone", Radius = 2, TowardElementId = rat },
            "Cone_PointingAway" => new() { NearElementId = goblin, Shape = "cone", Radius = 2, TowardX = 0, TowardY = 125 },
            // From (0,125) east, 3 squares long and 1 wide: the goblin (centre 125) is on it, the rat (175) past its end.
            "Line_OfTheGivenWidth" => new() { NearX = 0, NearY = 125, Shape = "line", Radius = 2.5, Width = 1, TowardX = 100, TowardY = 125 },
            "Rect" => new() { NearX = 100, NearY = 125, Shape = "rect", Width = 0.2, Height = 0.2 },
            _ => throw new ArgumentException(area),
        };

        [Theory]
        [InlineData("NearAPoint_WithinRadiusInSquares", "Goblin,Rat")]
        [InlineData("NearAToken_ExcludesItself", "Rat")]
        [InlineData("Cone_FromATokenTowardAnother", "Rat")]
        [InlineData("Cone_PointingAway", "")]
        [InlineData("Line_OfTheGivenWidth", "Goblin")]
        [InlineData("Rect", "Goblin")]
        public async Task Tokens_InAnArea(string area, string expected)
        {
            var command = InArea(area);
            command.What = "tokens";
            command.MapId = mapId;

            var found = await Find(command);

            Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries), Names(found));
        }

        [Fact]
        public async Task Tokens_WithoutAMap_AreThoseOfTheWholeGame_NeverAnotherGames()
        {
            Assert.Equal(new[] { "Far", "Goblin", "Guard", "Rat" }, Names(await Find(new FindCommand { What = "tokens" })));
        }

        [Fact]
        public async Task Elements_IncludeNonTokens_WithTheirCanvasObject()
        {
            var found = await Find(new FindCommand { What = "elements", MapId = mapId });

            var wallFound = found.Single(x => (string?)x["id"] == wall.ToString());
            Assert.False((bool)wallFound["isToken"]!);
            Assert.Equal("rect", (string?)wallFound["type"]);
            Assert.Equal("Wall", (string?)wallFound["object"]!["name"]);
        }

        [Fact]
        public async Task Cards_ByProperty_LeaveTemplatesOutUnlessAsked()
        {
            Assert.Equal(new[] { "Goblin" }, Names(await Find(new FindCommand { What = "cards", Property = "potworny" })));
            Assert.Equal(new[] { "Goblin", "Monster" }, Names(await Find(new FindCommand { What = "cards", Property = "potworny", IncludeTemplates = true })));

            var copyFound = Assert.Single(await Find(new FindCommand { What = "cards", Name = "Monster copy" }));
            Assert.False((bool)copyFound["isTemplate"]!);
            Assert.True((bool)copyFound["isHidden"]!);
        }

        [Fact]
        public async Task MapsBattleMapsPlayersActionsLayouts()
        {
            var cave = Assert.Single(await Find(new FindCommand { What = "maps", Name = "Cave" }));
            Assert.Equal(50, (int)cave["gridSize"]!);

            var table = Assert.Single(await Find(new FindCommand { What = "battleMaps" }));
            Assert.Equal(mapId.ToString(), (string?)table["mapId"]);

            var players = await Find(new FindCommand { What = "players" });
            Assert.Equal(new[] { "GM", "Wizard" }, Names(players));
            Assert.True((bool)players.Single(x => (string?)x["name"] == "GM")["isOwner"]!);

            Assert.Equal("dnd5e", (string?)Assert.Single(await Find(new FindCommand { What = "actions" }))["prefix"]);
            Assert.Single(await Find(new FindCommand { What = "layouts", Name = "Main" }));
        }

        private readonly Guid tavern = Guid.NewGuid(), effects = Guid.NewGuid();

        private void SeedAudioAndFiles()
        {
            using var seed = SeedContext();
            ResourceModel Material(string name, MimeType type, string? key = null, Guid? game = null) => new()
            {
                Id = Guid.NewGuid(), GameId = game ?? gameId, PlayerId = PlayerId, Name = name, Key = key, MimeType = type, Data = new byte[] { 1 },
            };
            var song = Material("song.mp3", MimeType.MP3);
            var door = Material("door.wav", MimeType.Wave);
            var otherGame = seed.Games.Single(g => g.Name == "other").Id;
            seed.Resources.AddRange(song, door, Material("Żółta mapa.png", MimeType.PNG), Material("Settings", MimeType.JSON, "my.settings"),
                Material("notes.md", MimeType.None), Material("spy.png", MimeType.PNG, game: otherGame));
            seed.Playlists.AddRange(
                new PlaylistModel { Id = tavern, GameId = gameId, Name = "Tavern", Description = "", Shuffle = true, Volume = 0.5, Resources = { song, door } },
                new PlaylistModel { Id = effects, GameId = gameId, Name = "Effects", Description = "", Kind = PlaylistKind.Soundboard, Resources = { door } },
                new PlaylistModel { Id = Guid.NewGuid(), GameId = otherGame, Name = "Spies", Description = "" });
            seed.SaveChanges();
        }

        [Fact]
        public async Task Playlists_WithTheirSettings_ByKind()
        {
            SeedAudioAndFiles();

            Assert.Equal(new[] { "Effects", "Tavern" }, Names(await Find(new FindCommand { What = "playlists" })));
            Assert.Equal(new[] { "Effects" }, Names(await Find(new FindCommand { What = "playlists", PlaylistKind = PlaylistKind.Soundboard })));

            var found = Assert.Single(await Find(new FindCommand { What = "playlists", PlaylistKind = PlaylistKind.Music }));
            Assert.Equal(tavern.ToString(), (string?)found["id"]);
            Assert.Equal(("music", "sequential", 2), ((string?)found["kind"], (string?)found["mode"], (int)found["trackCount"]!));
            Assert.True((bool)found["shuffle"]!);
            Assert.Equal(0.5, (double)found["volume"]!);
        }

        [Fact]
        public async Task Materials_ByTypeAndKey_WithoutTheirFile()
        {
            SeedAudioAndFiles();

            Assert.Equal(5, (await Find(new FindCommand { What = "materials" })).Count);
            Assert.Equal(new[] { "door.wav", "song.mp3" }, Names(await Find(new FindCommand { What = "materials", MaterialType = "audio" })));
            // Stored without a type: its name says what it is.
            Assert.Equal(new[] { "notes.md" }, Names(await Find(new FindCommand { What = "materials", MaterialType = "text" })));

            var settings = Assert.Single(await Find(new FindCommand { What = "materials", Key = "my.settings" }));
            Assert.Equal(("Settings", "json", "application/json"), ((string?)settings["name"], (string?)settings["type"], (string?)settings["mimeType"]));
            Assert.Equal(FindShapes.Fields["materials"], settings.Properties().Select(p => p.Name));
        }

        [Theory]
        [InlineData("materials", "żółTA", "Żółta mapa.png")]
        [InlineData("tokens", "gob", "Goblin")]
        [InlineData("cards", "COPY", "Monster copy")]
        [InlineData("maps", "zzz", "")]
        public async Task NameContains_IgnoresCase_ForAnyKind(string what, string part, string expected)
        {
            SeedAudioAndFiles();

            Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries), Names(await Find(new FindCommand { What = what, NameContains = part })));
        }

        [Fact]
        public async Task ById_AnyKind()
        {
            Assert.Equal("Rat", (string?)Assert.Single(await Find(new FindCommand { What = "tokens", Id = rat }))["name"]);
            Assert.Equal("Town", (string?)Assert.Single(await Find(new FindCommand { What = "maps", Id = otherMapId }))["name"]);
        }

        [Fact]
        public async Task UnknownKind_Throws()
        {
            await Assert.ThrowsAsync<ArgumentException>(() => Find(new FindCommand { What = "dragons" }));
        }
    }
}
