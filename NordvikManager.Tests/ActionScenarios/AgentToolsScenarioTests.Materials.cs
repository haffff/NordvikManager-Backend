using NordvikManager.Data.Contexts;
using NordvikManager.Domain.Entities.Resources;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Services.Agents.Tools;
using NordvikManager.WebSockets.Core;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // Materials and token files: an AI lists and reads the game's files, learns the token
    // format, and saves token files checked against the token editor's schema.
    public partial class AgentToolsScenarioTests
    {
        private const string GoblinToken = """
            {
              "name": "Goblin",
              "object": { "type": "image" },
              "additions": [
                { "name": "hp_bg", "type": "rect", "width": 100, "height": 8, "fill": "black", "originX": "center",
                  "tokenData": { "anchor": "bottom", "offsetY": 4, "maskGroup": "hp", "label": "HP" } },
                { "name": "hp_fill", "type": "rect", "width": 100, "height": 8, "fill": "green", "originX": "center",
                  "tokenData": { "anchor": "bottom", "offsetY": 4, "maskGroup": "hp", "label": "HP",
                    "propDeps": [ { "expression": "FromTo(%hp%, 0, %maxHp%, 0, 100)", "objectProperty": "width", "type": "number", "source": "element" } ] } }
              ],
              "editableProps": [
                { "name": "hp", "dtoProperty": "hp", "label": "HP", "source": "element", "group": "hp" },
                { "name": "maxHp", "dtoProperty": "maxHp", "label": "Max", "source": "element", "group": "hp" }
              ]
            }
            """;

        private static object Goblin() => System.Text.Json.JsonDocument.Parse(GoblinToken).RootElement;

        private Guid AddMaterial(Guid owner, string key, byte[] data, MimeType mimeType)
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            var id = Guid.NewGuid();
            db.Add(new ResourceModel { Id = id, GameId = gameId, PlayerId = owner, Key = key, Name = key, Data = data, MimeType = mimeType });
            db.SaveChanges();
            return id;
        }

        private ResourceModel? StoredMaterial(string key)
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            return db.Set<ResourceModel>().SingleOrDefault(r => r.GameId == gameId && r.Key == key);
        }

        [Fact]
        public async Task ListMaterials_ShowsThePlayerTheirOwn_AndTheGmEveryOne()
        {
            AddMaterial(gm.Id!.Value, "gm_token.json", Encoding.UTF8.GetBytes("{}"), MimeType.JSON);
            AddMaterial(gm.Id!.Value, "map.png", new byte[] { 0x89, 0x50 }, MimeType.PNG);
            AddMaterial(player.Id!.Value, "ana_notes.txt", Encoding.UTF8.GetBytes("hi"), MimeType.None);

            var all = await RunOk(gm, "list_materials");
            Assert.Equal(3, all["total"]!.Value<int>());
            var json = await RunOk(gm, "list_materials", new { kind = "json" });
            Assert.Equal("gm_token.json", Assert.Single(json["materials"]!)["key"]!.ToString());
            // Stored without a type: the extension says what it is.
            var text = await RunOk(gm, "list_materials", new { kind = "text", search = "NOTES" });
            Assert.Equal("Ana", Assert.Single(text["materials"]!)["owner"]!.ToString());

            var own = await RunOk(player, "list_materials");
            Assert.Equal("ana_notes.txt", Assert.Single(own["materials"]!)["key"]!.ToString());

            await Refused(gm, "list_materials", new { kind = "spreadsheets" });
        }

        [Fact]
        public async Task ReadMaterial_GivesText_InParts_AndRefusesPictures()
        {
            var id = AddMaterial(gm.Id!.Value, "basics_token_generic.json", Encoding.UTF8.GetBytes(GoblinToken), MimeType.JSON);
            AddMaterial(gm.Id!.Value, "map.png", new byte[] { 0x89, 0x50, 0x4E, 0x47 }, MimeType.PNG);
            AddMaterial(gm.Id!.Value, "blob.bin", new byte[] { 0xFF, 0xFE, 0x00, 0x01 }, MimeType.None);
            var big = new string('x', ReadMaterialTool.PageLength + 10);
            AddMaterial(gm.Id!.Value, "big.txt", Encoding.UTF8.GetBytes(big), MimeType.PlainText);

            // Players read by key as their client does: the AI reads the generic token to learn from it.
            var byKey = await RunOk(player, "read_material", new { key = "basics_token_generic.json" });
            Assert.Equal("json", byKey["type"]!.ToString());
            Assert.Equal("Goblin", JObject.Parse(byKey["content"]!.ToString())["name"]!.ToString());
            Assert.True(byKey["nextOffset"] is null or { Type: JTokenType.Null });
            var byId = await RunOk(gm, "read_material", new { id });
            Assert.Equal(byKey["content"]!.ToString(), byId["content"]!.ToString());

            var first = await RunOk(gm, "read_material", new { key = "big.txt" });
            Assert.Equal(ReadMaterialTool.PageLength, first["content"]!.ToString().Length);
            var rest = await RunOk(gm, "read_material", new { key = "big.txt", offset = first["nextOffset"]!.Value<int>() });
            Assert.Equal(10, rest["content"]!.ToString().Length);
            Assert.True(rest["nextOffset"] is null or { Type: JTokenType.Null });

            Assert.Contains("image", (await Refused(gm, "read_material", new { key = "map.png" })).Text);
            Assert.Contains("isn't text", (await Refused(gm, "read_material", new { key = "blob.bin" })).Text);
            Assert.Contains("No material", (await Refused(gm, "read_material", new { key = "nothing.json" })).Text);
            await Refused(gm, "read_material");
        }

        [Fact]
        public async Task GetGuide_Tokens_GivesTheGuideAndTheSchema()
        {
            var result = await Run(player, "get_guide", new { topic = "tokens" });

            Assert.False(result.IsError, result.Text);
            Assert.Contains("# Token files", result.Text);
            Assert.Contains("basics_token_generic.json", result.Text);
            Assert.Contains("\"assignableIcons\"", result.Text);
        }

        [Fact]
        public async Task SaveTokenFile_ChecksFirst_AndSavesNothingBroken()
        {
            var broken = JObject.Parse(GoblinToken);
            broken["editableProps"]![0]!["source"] = "everywhere";
            broken.Remove("object");

            var refused = await Refused(gm, "save_token_file", new { content = System.Text.Json.JsonDocument.Parse(broken.ToString()).RootElement });

            Assert.Contains("nothing was saved", refused.Text);
            Assert.Contains("/editableProps/0/source:", refused.Text);
            Assert.Contains("object", refused.Text);
            Assert.Null(StoredMaterial("token_goblin.json"));

            var checkedOnly = await Run(gm, "save_token_file", new { content = Goblin(), checkOnly = true });
            Assert.False(checkedOnly.IsError, checkedOnly.Text);
            Assert.Null(StoredMaterial("token_goblin.json"));
        }

        [Fact]
        public async Task SaveTokenFile_SavesIt_AndATokenIsPlacedFromIt()
        {
            await ShownMap();

            var saved = await RunOk(gm, "save_token_file", new { content = Goblin() });

            Assert.Equal("token_goblin.json", saved["key"]!.ToString());
            var stored = StoredMaterial("token_goblin.json")!;
            Assert.Equal(MimeType.JSON, stored.MimeType);
            Assert.Equal("Goblin", JObject.Parse(Encoding.UTF8.GetString(stored.Data!))["name"]!.ToString());
            // Announced as a new material is: to its maker and the GMs, not to every player.
            Assert.Contains(SentTo(gm, WebSocketCommandNames.ResourceAdd), c => c.Data!["id"]!.ToString() == saved["id"]!.ToString());
            Assert.Empty(SentTo(player, WebSocketCommandNames.ResourceAdd));

            var token = await RunOk(gm, "create_token", new { token = "token_goblin.json", left = 0, top = 0 });
            Assert.False(string.IsNullOrEmpty(token["id"]!.ToString()));
        }

        [Fact]
        public async Task SaveTokenFile_ReplacesOnlyWhenAsked_AndOnlyWhatThePlayerMay()
        {
            await RunOk(gm, "save_token_file", new { content = Goblin(), key = "goblin.json" });

            var again = await Refused(gm, "save_token_file", new { content = Goblin(), key = "goblin.json" });
            Assert.Contains("replace: true", again.Text);

            var changed = JObject.Parse(GoblinToken);
            changed["name"] = "Hobgoblin";
            var content = System.Text.Json.JsonDocument.Parse(changed.ToString()).RootElement;
            // Ana didn't upload it and doesn't run the game.
            await Refused(player, "save_token_file", new { content, key = "goblin.json", replace = true });
            Assert.Equal("Goblin", JObject.Parse(Encoding.UTF8.GetString(StoredMaterial("goblin.json")!.Data!))["name"]!.ToString());

            var replaced = await RunOk(gm, "save_token_file", new { content, key = "goblin.json", replace = true });
            Assert.True(replaced["replaced"]!.Value<bool>());
            Assert.Equal("Hobgoblin", JObject.Parse(Encoding.UTF8.GetString(StoredMaterial("goblin.json")!.Data!))["name"]!.ToString());

            // A player saves a token file of their own.
            var own = await RunOk(player, "save_token_file", new { content = Goblin(), key = "ana_goblin.json" });
            Assert.Equal(player.Id, StoredMaterial("ana_goblin.json")!.PlayerId);
            Assert.True(Guid.TryParse(own["id"]!.ToString(), out _));
        }

        [Fact]
        public async Task SaveTokenFile_TakesAJsonString_AndRefusesABadKey()
        {
            var saved = await RunOk(gm, "save_token_file", new { content = GoblinToken, key = "from_text.json" });
            Assert.Equal("from_text.json", saved["key"]!.ToString());

            await Refused(gm, "save_token_file", new { content = Goblin(), key = "../escape.json" });
            await Refused(gm, "save_token_file", new { content = "{ not json" });
        }

        [Fact]
        public async Task SaveTokenFile_NeedsARunningGame_ButCheckingDoesNot()
        {
            registry.Games.TryRemove(gameId, out _);

            Assert.False((await Run(gm, "save_token_file", new { content = Goblin(), checkOnly = true })).IsError);
            Assert.Contains("isn't running", (await Refused(gm, "save_token_file", new { content = Goblin() })).Text);
        }

        [Fact]
        public void TokenTools_AreMarkedAsTheyShouldBe()
        {
            Assert.True(Tool("list_materials").ReadOnly);
            Assert.True(Tool("read_material").ReadOnly);
            Assert.True(Tool("get_guide").ReadOnly);
            Assert.False(Tool("save_token_file").ReadOnly);
            Assert.True(Tool("save_token_file").ChangesGame);
        }

        [Fact]
        public void DefaultKey_IsMadeFromTheTokensName()
        {
            Assert.Equal("token_goblin_shaman.json", SaveTokenFileTool.DefaultKey("Goblin Shaman!"));
            Assert.Equal("token_custom.json", SaveTokenFileTool.DefaultKey("  "));
        }
    }
}
