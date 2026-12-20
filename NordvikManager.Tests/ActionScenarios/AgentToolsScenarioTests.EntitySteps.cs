using NordvikManager.Domain.Enums;
using NordvikManager.WebSockets.Core;
using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // The Folder, Template and Layout steps in a real game (they share IFolderService,
    // ITemplateService and ILayoutService with the AI's tools), and the Element step's image and
    // custom shapes.
    public partial class AgentToolsScenarioTests
    {
        // Element details are stored and read back in the server's own culture (DetailsParseHelper).
        private static double Num(string? text) => double.Parse(text!, CultureInfo.CurrentCulture);

        [Fact]
        public async Task ElementStep_AddsAPicture_SizedInSquares_KeepingItsProportions()
        {
            var (mapId, _) = await ShownMap(); // a 50 px grid
            var image = AddMaterial(gm.Id!.Value, "statue.png", PngHeader(400, 200), MimeType.PNG);

            await RunSteps(new[]
            {
                Step("Element", new { Operation = "Add", Shape = "image", ImageId = image.ToString(), At = "300,200", Width = "4", Output = "pic" }),
            });

            NoErrorsLogged();
            var element = Assert.Single(Db(db => db.Elements!.Where(e => e.MapId == mapId).ToList()));
            var o = StoredObject(element.Id.ToString());
            Assert.Equal("image", o["type"]);
            Assert.Equal(image.ToString(), o["resourceId"]);
            // 200 x 100 px around 300,200: its top-left corner on the grid lines at 200,150.
            Assert.Equal((200, 150), (Num(o["left"]), Num(o["top"])));
            Assert.Equal(("left", "top"), ((string?)o["originX"], (string?)o["originY"]));
            // 4 squares wide is 200 px: half the image, and the height follows.
            Assert.Equal((0.5, 0.5), (Num(o["scaleX"]), Num(o["scaleY"])));
        }

        [Theory]
        [InlineData("125,125")] // the square's centre
        [InlineData("110,140")] // anywhere in it
        [InlineData("100,100")] // its top-left corner: the square below and right of it
        public async Task ElementStep_AOneSquarePicture_FillsTheSquareAtIsIn(string at)
        {
            var (mapId, _) = await ShownMap(); // a 50 px grid
            var image = AddMaterial(gm.Id!.Value, "coin.png", PngHeader(64, 64), MimeType.PNG);

            await RunSteps(new[] { Step("Element", new { Shape = "image", ImageId = image.ToString(), At = at, Width = "1" }) });

            NoErrorsLogged();
            var o = StoredObject(Assert.Single(Db(db => db.Elements!.Where(e => e.MapId == mapId).ToList())).Id.ToString());
            Assert.Equal((100, 100), (Num(o["left"]), Num(o["top"])));
            Assert.Equal(50, Num(o["width"]) * Num(o["scaleX"]), 3);
        }

        [Fact]
        public async Task ElementStep_AddsACustomFabricObject_WhereAtSays()
        {
            var (mapId, _) = await ShownMap();

            await RunSteps(new[]
            {
                Step("Element", new { Operation = "Add", Shape = "custom", At = "120,80",
                    Object = """{ "type": "ellipse", "rx": 80, "ry": 40, "fill": "#3366ff88", "id": "not-mine" }""" }),
            });

            NoErrorsLogged();
            var element = Assert.Single(Db(db => db.Elements!.Where(e => e.MapId == mapId).ToList()));
            var o = StoredObject(element.Id.ToString());
            Assert.Equal("ellipse", o["type"]);
            Assert.Equal("80", o["rx"]);
            Assert.Equal((120, 80), (Num(o["left"]), Num(o["top"])));
        }

        [Fact]
        public async Task ElementStep_ACustomObjectWithoutAType_IsRefused()
        {
            var (mapId, _) = await ShownMap();

            await RunSteps(new[] { Step("Element", new { Shape = "custom", Object = """{ "rx": 80 }""" }) });

            Assert.Contains(LoggedErrors(), e => e.Contains("Element:") && e.Contains("\"type\""));
            Assert.Empty(Db(db => db.Elements!.Where(e => e.MapId == mapId).ToList()));
        }

        [Fact]
        public async Task FolderStep_MakesFilesRenamesAndDeletes()
        {
            await RunSteps(new[]
            {
                Step("Folder", new { Operation = "Create", Panel = "Cards", Path = "NPCs/Villagers", Output = "folder" }),
                Step("Card", new { Operation = "Create", Name = "Old Tom", Output = "tom" }),
                Step("Folder", new { Operation = "File", Panel = "Cards", Ids = "%tom%", Folder = "NPCs/Villagers" }),
                Step("Folder", new { Operation = "Rename", Panel = "Cards", Path = "NPCs/Villagers", Name = "Townsfolk" }),
            }, name: "folders");

            NoErrorsLogged();
            var tom = Db(db => db.Cards!.Single(c => c.Name == "Old Tom").Id);
            Assert.Equal("Townsfolk", Db(db => db.TreeEntries!.Where(t => t.TargetId == tom).Select(t => t.Parent!.Name).Single()));

            // A folder with something in it isn't deleted; once empty, it is.
            await RunSteps(new[] { Step("Folder", new { Operation = "Delete", Panel = "Cards", Path = "NPCs/Townsfolk" }) }, name: "delete");
            Assert.Contains(LoggedErrors(), e => e.Contains("isn't empty"));

            // In one action: the second step sees what the first one changed.
            await RunSteps(new[]
            {
                Step("Folder", new { Operation = "File", Panel = "cards", Ids = $"[{{\"id\": \"{tom}\"}}]", Folder = "/" }),
                Step("Folder", new { Operation = "Delete", Panel = "Cards", Path = "NPCs/Townsfolk" }),
            }, name: "empty");
            Assert.Single(LoggedErrors());
            Assert.Null(await CardFolder("Old Tom"));
            Assert.Equal(new[] { "NPCs" }, Db(db => db.TreeEntries!.Where(t => t.IsFolder && t.EntryType == "CardModel").Select(t => t.Name).ToList()));
        }

        [Fact]
        public async Task TemplateStep_CreatesUpdatesAppliesAndDeletes()
        {
            var sheet = AddMaterial(gm.Id!.Value, "goblin.html", System.Text.Encoding.UTF8.GetBytes("<p>goblin</p>"), MimeType.HTML);

            await RunSteps(new[]
            {
                Step("Template", new { Operation = "Create", Name = "Goblin", Page = "goblin.html", Folder = "Monsters", Output = "t" }),
                Step("Template", new { Operation = "Update", TemplateId = "%t%", Name = "Hobgoblin" }),
                Step("Card", new { Operation = "Create", Name = "Grik", Output = "grik" }),
                Step("Template", new { Operation = "Apply", TemplateId = "%t%", CardId = "%grik%" }),
            }, name: "templates");

            NoErrorsLogged();
            var template = Db(db => db.Cards!.Single(c => c.Name == "Hobgoblin"));
            Assert.Equal(sheet, template.MainResource);
            Assert.Equal("Monsters", Db(db => db.TreeEntries!.Where(t => t.TargetId == template.Id).Select(t => t.Parent!.Name).Single()));
            var grik = Db(db => db.Cards!.Single(c => c.Name == "Grik"));
            Assert.Equal(sheet, grik.MainResource);
            Assert.Equal(template.Id.ToString(), StoredProperties(grik.Id).Single(p => p.Name == "template_id").Value);

            await RunSteps(new[] { Step("Template", new { Operation = "Delete", TemplateId = template.Id.ToString() }) }, name: "delete");
            NoErrorsLogged();
            Assert.False(Db(db => db.Cards!.Any(c => c.Id == template.Id)));
        }

        [Fact]
        public async Task LayoutStep_CreatesAppliesAssignsAndDeletes()
        {
            await ShownMap();

            await RunSteps(new[]
            {
                Step("Layout", new { Operation = "Create", Name = "Fight", Preset = "combat", MakeDefault = true, Share = true, Output = "fight" }),
                Step("Layout", new { Operation = "Apply", LayoutId = "%fight%" }),
                Step("Layout", new { Operation = "Default", LayoutId = "%fight%", PlayerId = player.Id.ToString() }),
            }, name: "layouts");

            NoErrorsLogged();
            var layout = Db(db => db.Layouts!.Single(l => l.Name == "Fight"));
            Assert.True(layout.Default);
            Assert.Contains("Battlemap", layout.Value);
            Assert.NotEmpty(SentTo(player, WebSocketCommandNames.LayoutForceChange));
            Assert.Equal(layout.Id, Db(db => db.Players!.Single(p => p.Id == player.Id).LayoutId));

            await RunSteps(new[]
            {
                Step("Layout", new { Operation = "Create", Name = "Bad", Preset = "custom", Spec = "{ \"split\": " }),
            }, name: "bad");
            Assert.Contains(LoggedErrors(), e => e.Contains("'Spec' is not valid JSON"));

            await RunSteps(new[] { Step("Layout", new { Operation = "Delete", LayoutId = layout.Id.ToString() }) }, name: "delete");
            Assert.False(Db(db => db.Layouts!.Any(l => l.Id == layout.Id)));
        }
    }
}
