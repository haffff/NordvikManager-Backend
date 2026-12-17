using NordvikManager.Data.Contexts;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Implementations.HookArgs;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // The Map and Battle Map View steps in a real game, the old Change Map step through its
    // alias, and the AI's create_map with an image (both go through IMapService).
    public partial class AgentToolsScenarioTests
    {
        /// <summary>Adds the action (as the AI would, so old steps are stored in their new form) and runs it as the GM, to its end.</summary>
        private async Task RunSteps(object content, object? args = null, string name = "steps")
        {
            await RunOk(gm, "create_action", new { prefix = "test", name, content });
            await RunAsGm($"test/{name}", args);
        }

        private Task RunAsGm(string action, object? args = null)
        {
            var data = args == null ? new JObject() : JObject.FromObject(args);
            return lobby.ActionProcessingService.ExecActionAsync(action,
                new CommandHookArgs { Player = gm, Data = data, Command = new WebSocketCommand { Command = WebSocketCommandNames.CmdExecuteAction } },
                data.ToObject<Dictionary<string, object>>());
        }

        private List<string> LoggedErrors() =>
            lobby.EventLog.GetEntries().Where(e => e.Level == "Error").Select(e => e.Message).ToList();

        private void NoErrorsLogged()
        {
            var errors = LoggedErrors();
            Assert.True(errors.Count == 0, string.Join(" | ", errors));
        }

        private T Db<T>(Func<DndOneContext, T> read)
        {
            using var scope = services.CreateScope();
            return read((DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>());
        }

        private Guid? ShownBy(Guid viewId) => Db(db => db.BattleMaps!.Where(b => b.Id == viewId).Select(b => (Guid?)b.MapId).FirstOrDefault());

        private Guid MapNamed(string name) => Db(db => db.Maps!.Single(m => m.Name == name).Id);

        private static object Step(string type, object data) => new { Type = type, Data = data };

        /// <summary>A PNG's signature and IHDR: all the Map step reads of it.</summary>
        private static byte[] PngHeader(int width, int height)
        {
            var data = new byte[33];
            new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(data, 0);
            for (var i = 0; i < 4; i++)
            {
                data[16 + i] = (byte)(width >> (24 - 8 * i));
                data[20 + i] = (byte)(height >> (24 - 8 * i));
            }
            return data;
        }

        [Fact]
        public async Task MapStep_CreatesAMapFromAnImage_InAFolder_AndShowsIt()
        {
            var (_, viewId) = await ShownMap();
            var image = AddMaterial(gm.Id!.Value, "harbour.png", PngHeader(3000, 2000), MimeType.PNG);

            await RunSteps(new[]
            {
                Step("Map", new { Operation = "Create", Name = "Harbour", ImageId = "%resourceId%", GridSize = "70", Folder = "Chapter 1/Towns", Output = "made" }),
                Step("Map", new { Operation = "Show", MapId = "%made%" }),
            }, new { resourceId = image.ToString() });

            NoErrorsLogged();
            var map = Db(db => db.Maps!.Single(m => m.Name == "Harbour"));
            Assert.Equal((3000, 2000, 70), (map.Width, map.Height, map.GridSize));
            Assert.Equal(map.Id, ShownBy(viewId));

            // The background: the image, on the map layer, filling the map.
            var element = Assert.Single(Db(db => db.Elements!.Where(e => e.MapId == map.Id).ToList()));
            Assert.Equal(MapService.MapLayer, element.Layer);
            var details = Db(db => db.ElementsDetail!.Where(d => d.ElementId == element.Id).ToList())
                .ToDictionary(d => d.Key, d => d.Value);
            Assert.Equal(image.ToString(), details["resourceId"]);
            Assert.Equal("image", details["type"]);

            // Filed in the Maps panel's folders, made where missing.
            var folders = Db(db => db.TreeEntries!.Where(t => t.EntryType == MapService.TreeEntryType && t.IsFolder).Select(t => t.Name).ToList());
            Assert.Equal(new[] { "Chapter 1", "Towns" }, folders.OrderBy(n => n));
            Assert.Contains(SentTo(player, WebSocketCommandNames.MapChange), c => c.Data!["mapId"]!.ToString() == map.Id.ToString());
        }

        [Fact]
        public async Task MapStep_ATooBigImage_IsScaledIntoRange_KeepingItsProportions()
        {
            await ShownMap();
            var image = AddMaterial(gm.Id!.Value, "world.png", PngHeader(40000, 10000), MimeType.PNG);

            await RunSteps(new[] { Step("Map", new { Name = "World", ImageId = image.ToString() }) });

            NoErrorsLogged();
            var map = Db(db => db.Maps!.Single(m => m.Name == "World"));
            Assert.Equal((MapService.MaxSize, 5000), (map.Width, map.Height));
        }

        [Fact]
        public async Task MapStep_AMaterialThatIsNoImage_FailsWithAReason()
        {
            await ShownMap();
            var notes = AddMaterial(gm.Id!.Value, "notes.txt", System.Text.Encoding.UTF8.GetBytes("just some text here"), MimeType.PlainText);

            await RunSteps(new[] { Step("Map", new { Name = "Notes", ImageId = notes.ToString() }) });

            Assert.Contains(LoggedErrors(), e => e.Contains("isn't a PNG, JPEG, GIF, WebP or BMP image"));
            Assert.Equal(0, Db(db => db.Maps!.Count(m => m.Name == "Notes")));
        }

        [Fact]
        public async Task MapStep_UpdatesTheShownMap_AndDeletesOne()
        {
            var (mapId, _) = await ShownMap("Cave");
            var spare = Guid.Parse((await RunOk(gm, "create_map", new { name = "Spare" }))["id"]!.ToString());

            await RunSteps(new[]
            {
                Step("Map", new { Operation = "Update", Name = "Deep cave", GridVisible = "false" }),
                Step("Map", new { Operation = "Delete", MapId = spare.ToString() }),
            });

            NoErrorsLogged();
            var cave = Db(db => db.Maps!.Single(m => m.Id == mapId));
            Assert.Equal(("Deep cave", false), (cave.Name, cave.GridVisible));
            Assert.Equal(0, Db(db => db.Maps!.Count(m => m.Id == spare)));
        }

        [Fact]
        public async Task BattleMapViewStep_CreatesRenamesAndDeletesAView()
        {
            var (mapId, _) = await ShownMap();

            await RunSteps(new[]
            {
                Step("BattleMapView", new { Name = "Second screen", Output = "view" }),
                Step("BattleMapView", new { Operation = "Rename", BattleMapId = "%view%", Name = "Big screen" }),
            });

            NoErrorsLogged();
            var view = Db(db => db.BattleMaps!.Single(b => b.Name == "Big screen"));
            Assert.Equal(mapId, view.MapId);

            await RunSteps(new[] { Step("BattleMapView", new { Operation = "Delete", BattleMapId = view.Id.ToString() }) }, name: "remove");

            NoErrorsLogged();
            Assert.Equal(0, Db(db => db.BattleMaps!.Count(b => b.Id == view.Id)));
        }

        [Fact]
        public async Task OldChangeMapStep_StillRuns_AsStoredInAnOldAction()
        {
            var (_, viewId) = await ShownMap("First");
            var second = Guid.Parse((await RunOk(gm, "create_map", new { name = "Second" }))["id"]!.ToString());
            await RunOk(gm, "create_action", new { prefix = "test", name = "old", content = new[] { Step("RollDice", new { DiceString = "1d4" }) } });

            // As an addon released before the Map step stored it.
            Db(db =>
            {
                var action = db.Set<ActionModel>().Single(a => a.Name == "old");
                action.Content = new JArray(JObject.FromObject(Step("ChangeMap", new { MapId = second.ToString() }))).ToString();
                return db.SaveChanges();
            });

            await RunAsGm("test/old");

            NoErrorsLogged();
            Assert.Equal(second, ShownBy(viewId));
            Assert.Contains("ChangeMap", Db(db => db.Set<ActionModel>().Single(a => a.Name == "old").Content)); // running never rewrites it
        }

        [Fact]
        public async Task OldChangeMapStep_RunsFromAScript_Too()
        {
            var (_, viewId) = await ShownMap("First");
            var second = Guid.Parse((await RunOk(gm, "create_map", new { name = "Second" }))["id"]!.ToString());

            await RunSteps(new[] { Step("RunScript", new { Script = $"game.step('ChangeMap', {{ MapId: '{second}' }}); return {{}};" }) });

            NoErrorsLogged();
            Assert.Equal(second, ShownBy(viewId));
        }

        [Fact]
        public async Task CreateAction_StoresOldStepsInTheirNewForm()
        {
            var result = await Run(gm, "create_action", new
            {
                prefix = "test",
                name = "upgrade",
                content = new[] { Step("If", new { Condition = "1 = 1", Then = new[] { Step("ChangeMap", new { MapId = "%mapId%" }) } }) },
            });

            Assert.False(result.IsError, result.Text);
            var stored = JArray.Parse(Db(db => db.Set<ActionModel>().Single(a => a.Name == "upgrade").Content));
            var step = stored[0]!["Data"]!["Then"]![0]!;
            Assert.Equal("Map", step["Type"]!.ToString());
            Assert.Equal("Show", step["Data"]!["Operation"]!.ToString());
        }

        // The Basics addon's "Make a map from this image" (Materials right-click), as shipped.
        [Fact]
        public async Task BasicsMapFromImage_MakesTheMap_AndShowsItWhereTheGmLooks()
        {
            var (_, viewId) = await ShownMap();
            var image = AddMaterial(gm.Id!.Value, "Old harbour", PngHeader(1200, 800), MimeType.PNG);
            var shipped = JObject.Parse(System.IO.File.ReadAllText(BasicsAction("map_from_image.json")));

            await RunSteps(System.Text.Json.JsonDocument.Parse(shipped["content"]!.ToString()).RootElement,
                new { resourceId = image.ToString(), resourceName = "Old harbour", mimeType = "image/png", battleMapId = viewId.ToString() });

            NoErrorsLogged();
            var map = Db(db => db.Maps!.Single(m => m.Name == "Old harbour"));
            Assert.Equal((1200, 800), (map.Width, map.Height));
            Assert.Equal(map.Id, ShownBy(viewId));
        }

        private static string BasicsAction(string file, [System.Runtime.CompilerServices.CallerFilePath] string thisFile = "") =>
            System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(thisFile)!, "..", "..",
                "NordvikManager", "BuiltInAddons", "basics", "Actions", file));

        [Fact]
        public async Task CreateMapTool_TakesAnImage()
        {
            await ShownMap();
            var image = AddMaterial(gm.Id!.Value, "forest.png", PngHeader(1600, 900), MimeType.PNG);

            var made = await RunOk(gm, "create_map", new { name = "Forest", imageId = image });

            var map = Db(db => db.Maps!.Single(m => m.Id == Guid.Parse(made["id"]!.ToString())));
            Assert.Equal(("Forest", 1600, 900), (map.Name, map.Width, map.Height));
            Assert.Equal(1, Db(db => db.Elements!.Count(e => e.MapId == map.Id && e.Layer == MapService.MapLayer)));
            Assert.Contains("width is from 100 to 20000", (await Refused(gm, "create_map", new { name = "Tiny", width = 5 })).Text);
        }
    }
}
