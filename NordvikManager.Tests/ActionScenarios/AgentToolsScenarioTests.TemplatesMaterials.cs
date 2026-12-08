using NordvikManager.Application.Services;
using NordvikManager.Services.Agents.Tools;
using NordvikManager.Domain.Enums;
using NordvikManager.WebSockets.Core;
using Newtonsoft.Json.Linq;
using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // Templates and materials: an AI writes text materials (notes, pages, stylesheets) and deletes
    // them, makes and changes card templates, and switches a card to a template or updates it from it.
    public partial class AgentToolsScenarioTests
    {
        private async Task<Guid> Write(string key, string content, object? extra = null)
        {
            var args = JObject.FromObject(new { key, content });
            if (extra != null) args.Merge(JObject.FromObject(extra));
            var result = await RunOk(gm, "write_material", args.ToObject<System.Collections.Generic.Dictionary<string, object>>());
            return Guid.Parse(result["id"]!.ToString());
        }

        [Fact]
        public async Task WriteMaterial_SavesText_ByItsExtension_AndReplacesOnlyWhenAsked()
        {
            await Write("notes_session3.md", "# Session 3\nThe party met the innkeeper.");
            var read = await RunOk(gm, "read_material", new { key = "notes_session3.md" });
            Assert.Contains("innkeeper", read["content"]!.ToString());

            var again = await Run(gm, "write_material", new { key = "notes_session3.md", content = "x" });
            Assert.True(again.IsError);
            Assert.Contains("replace: true", again.Text);

            sent.Clear();
            await RunOk(gm, "write_material", new { key = "notes_session3.md", content = "Rewritten.", replace = true });
            Assert.Equal("Rewritten.", (await RunOk(gm, "read_material", new { key = "notes_session3.md" }))["content"]!.ToString());
            var update = sent.First(s => s.Command.Command == WebSocketCommandNames.ResourceUpdate).Command;
            Assert.Equal("notes_session3.md", update.Data!["key"]!.ToString());

            var badJson = await Run(gm, "write_material", new { key = "data.json", content = "{ not json" });
            Assert.True(badJson.IsError);
            Assert.Contains("valid JSON", badJson.Text);
            var badType = await Run(gm, "write_material", new { key = "picture.png", content = "x" });
            Assert.True(badType.IsError);
            Assert.Contains(".css", badType.Text);
        }

        [Fact]
        public async Task WriteMaterial_FilesItInAFolder()
        {
            Folder(AgentFolders.Materials, "Handouts");
            await Write("letter.txt", "Dear adventurers...", new { folder = "Handouts" });

            var listed = await RunOk(gm, "list_materials", new { folder = "Handouts" });
            Assert.Equal("letter.txt", Assert.Single(listed["materials"]!)["key"]!.ToString());

            var missing = await Run(gm, "write_material", new { key = "other.txt", content = "x", folder = "Nope" });
            Assert.True(missing.IsError);
            Assert.True((await Run(gm, "read_material", new { key = "other.txt" })).IsError); // nothing saved
        }

        [Fact]
        public async Task DeleteMaterial_DeletesYourOwn_OrAnyForTheGm()
        {
            var gmFile = AddMaterial(gm.Id!.Value, "twist.txt", Encoding.UTF8.GetBytes("x"), MimeType.PlainText);
            AddMaterial(player.Id!.Value, "diary.txt", Encoding.UTF8.GetBytes("x"), MimeType.PlainText);

            Assert.True((await Run(player, "delete_material", new { id = gmFile })).IsError);
            await RunOk(player, "delete_material", new { key = "diary.txt" });
            await RunOk(gm, "delete_material", new { key = "twist.txt" });

            Assert.Empty((await RunOk(gm, "list_materials"))["materials"]!);
        }

        [Fact]
        public async Task Stylesheets_AreACssMaterial_InTheGamesList()
        {
            var theme = await Write("theme_purple.css", ":root { --nordvik-accent: #9b59b6; }");

            await RunOk(gm, "update_game_settings", new { customStylesheets = new[] { theme.ToString() } });
            var stored = StoredProperties(gameId).Single(p => p.Name == "customStylesheets").Value;
            Assert.Equal(new[] { theme.ToString() }, JArray.Parse(stored!).Select(x => x.ToString()));

            var bad = await Run(gm, "update_game_settings", new { customStylesheets = new[] { "theme_purple.css" } });
            Assert.True(bad.IsError);
            Assert.Contains("material ids", bad.Text);

            // It's a setting: off with the GM's "AI may change the game" switch, also through set_property.
            SwitchAi(llms: true, aiPlayers: true, gameChanges: false);
            Assert.True((await Run(gm, "set_property", new { parentId = "game", name = "customStylesheets", value = "[]" })).IsError);
        }

        [Fact]
        public async Task Templates_AreMadeChangedAndDeleted()
        {
            var page = await Write("monster_page.html", "<h1>Monster</h1>");
            Folder(TreeEntryTypes.CardTemplate, "Bestiary");

            var made = await RunOk(gm, "create_template", new
            {
                name = "Goblin",
                description = "A small foe.",
                page = "monster_page.html",
                folder = "Bestiary",
                properties = new { hp = "7", ac = "13" },
            });
            var id = Guid.Parse(made["id"]!.ToString());
            var stored = StoredCards().Single(c => c.Id == id);
            Assert.True(stored.IsTemplate);
            Assert.Equal(page, stored.MainResource);
            Assert.Equal("7", StoredProperties(id).Single(p => p.Name == "hp").Value);
            var listed = JArray.Parse((await Run(gm, "list_templates")).Text).Single(t => t["id"]!.ToString() == id.ToString());
            Assert.Equal("Bestiary", listed["folder"]!.ToString());

            await RunOk(gm, "update_template", new { templateId = id, name = "Hobgoblin", page = "" });
            stored = StoredCards().Single(c => c.Id == id);
            Assert.Equal("Hobgoblin", stored.Name);
            Assert.Equal("A small foe.", stored.Description);
            Assert.Null(stored.MainResource);
            Assert.Contains(sent, s => s.Command.Command == WebSocketCommandNames.TemplateUpdate);

            // A card isn't a template.
            var card = Guid.Parse((await RunOk(gm, "create_card", new { name = "Innkeeper" }))["id"]!.ToString());
            Assert.True((await Run(gm, "update_template", new { templateId = card, name = "x" })).IsError);
            Assert.True((await Run(gm, "delete_template", new { templateId = card })).IsError);

            await RunOk(gm, "delete_template", new { templateId = id });
            Assert.DoesNotContain(StoredCards(), c => c.Id == id);
        }

        [Fact]
        public async Task ApplyTemplate_SwitchesACard_AndUpdatesItFromItsOwn()
        {
            var sheet = await Write("sheet.html", "<p>sheet</p>");
            var other = await Write("sheet2.html", "<p>sheet 2</p>");
            var hero = Guid.Parse((await RunOk(gm, "create_template", new { name = "Hero", page = "sheet.html", properties = new { token = "token_hero.json" } }))["id"]!.ToString());
            var card = Guid.Parse((await RunOk(gm, "create_card", new { name = "Ana", properties = new { hp = "12" } }))["id"]!.ToString());

            var unlinked = await Run(gm, "apply_template", new { cardId = card });
            Assert.True(unlinked.IsError);
            Assert.Contains("templateId", unlinked.Text);

            await RunOk(gm, "apply_template", new { cardId = card, templateId = hero });
            var props = StoredProperties(card);
            Assert.Equal(hero.ToString(), props.Single(p => p.Name == "template_id").Value);
            Assert.Equal("token_hero.json", props.Single(p => p.Name == "token").Value);
            Assert.Equal("12", props.Single(p => p.Name == "hp").Value); // its own values stay
            Assert.Equal(sheet, StoredCards().Single(c => c.Id == card).MainResource);

            // The template's page changes: the card takes it when updated from its own.
            await RunOk(gm, "update_template", new { templateId = hero, page = other.ToString() });
            Assert.Equal(sheet, StoredCards().Single(c => c.Id == card).MainResource);
            await RunOk(gm, "apply_template", new { cardId = card });
            Assert.Equal(other, StoredCards().Single(c => c.Id == card).MainResource);
        }
    }
}
