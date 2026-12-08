using NordvikManager.Application.Services;
using NordvikManager.Data.Contexts;
using NordvikManager.Domain.Entities;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Entities.Resources;
using NordvikManager.Domain.Enums;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Services.Agents.Tools;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // Folders and playlists: an AI sees which folder each card, template, material and map is
    // in (as the panels show them, so a player only the folders on the way to what they see),
    // and the GM's playlists and soundboards.
    public partial class AgentToolsScenarioTests
    {
        /// <summary>A folder in a panel's tree; linked into the tree when it's next read.</summary>
        private Guid Folder(string entryType, string name, Guid? parent = null) =>
            TreeEntry(entryType, name, parent, target: null);

        /// <summary>Files an item (a card, material, playlist...) in a folder of a panel's tree.</summary>
        private void File(string entryType, Guid target, Guid? folder) =>
            TreeEntry(entryType, target.ToString(), folder, target);

        private Guid TreeEntry(string entryType, string name, Guid? parent, Guid? target)
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            var id = Guid.NewGuid();
            db.Add(new TreeEntryModel
            {
                Id = id,
                Name = name,
                EntryType = entryType,
                IsFolder = target == null,
                TargetId = target,
                Parent = parent is { } p ? db.Set<TreeEntryModel>().Find(p) : null,
                NewItem = true,
                Game = db.Set<GameModel>().Find(gameId)!,
            });
            db.SaveChanges();
            return id;
        }

        private static List<string?> Names(JToken list, string field = "key") =>
            list.Select(x => x[field]?.ToString()).OrderBy(x => x).ToList();

        [Fact]
        public async Task ListMaterials_SaysEachOnesFolder_AndNarrowsToOne()
        {
            var tokens = Folder(AgentFolders.Materials, "Tokens");
            var monsters = Folder(AgentFolders.Materials, "Monsters", tokens);
            Folder(AgentFolders.Materials, "Handouts"); // empty: listed all the same
            var goblin = AddMaterial(gm.Id!.Value, "goblin.json", Encoding.UTF8.GetBytes("{}"), MimeType.JSON);
            var hero = AddMaterial(gm.Id!.Value, "hero.json", Encoding.UTF8.GetBytes("{}"), MimeType.JSON);
            AddMaterial(gm.Id!.Value, "map.png", new byte[] { 0x89, 0x50 }, MimeType.PNG);
            File(AgentFolders.Materials, goblin, monsters);
            File(AgentFolders.Materials, hero, tokens);

            var all = await RunOk(gm, "list_materials");
            Assert.Equal(new[] { "Handouts", "Tokens", "Tokens/Monsters" }, all["folders"]!.Select(f => f.ToString()));
            var byKey = all["materials"]!.ToDictionary(m => m["key"]!.ToString(), m => m["folder"]?.Type == JTokenType.Null ? null : m["folder"]?.ToString());
            Assert.Equal("Tokens/Monsters", byKey["goblin.json"]);
            Assert.Equal("Tokens", byKey["hero.json"]);
            Assert.Null(byKey["map.png"]);

            // A folder takes its subfolders in; "/" is what's in none; case doesn't matter.
            Assert.Equal(new[] { "goblin.json", "hero.json" }, Names((await RunOk(gm, "list_materials", new { folder = "tokens" }))["materials"]!));
            Assert.Equal(new[] { "goblin.json" }, Names((await RunOk(gm, "list_materials", new { folder = "Tokens/Monsters/" }))["materials"]!));
            Assert.Equal(new[] { "map.png" }, Names((await RunOk(gm, "list_materials", new { folder = "/" }))["materials"]!));

            var wrong = await Run(gm, "list_materials", new { folder = "Monstres" });
            Assert.True(wrong.IsError);
            Assert.Contains("Tokens/Monsters", wrong.Text);
        }

        [Fact]
        public async Task ListMaterials_ShowsAPlayerOnlyTheFoldersOnTheWayToTheirOwn()
        {
            var secret = Folder(AgentFolders.Materials, "GM secrets");
            var mine = Folder(AgentFolders.Materials, "Ana's");
            File(AgentFolders.Materials, AddMaterial(gm.Id!.Value, "twist.txt", Encoding.UTF8.GetBytes("x"), MimeType.None), secret);
            File(AgentFolders.Materials, AddMaterial(player.Id!.Value, "diary.txt", Encoding.UTF8.GetBytes("x"), MimeType.None), mine);

            var own = await RunOk(player, "list_materials");

            Assert.Equal(new[] { "Ana's" }, own["folders"]!.Select(f => f.ToString()));
            Assert.Equal("Ana's", Assert.Single(own["materials"]!)["folder"]!.ToString());
            Assert.DoesNotContain("GM secrets", own.ToString());
        }

        [Fact]
        public async Task ListCards_ListsTheCards_NotTemplates_WithTheirFolders()
        {
            var template = await Template("Goblin", ("hp", "7"));
            var goblin = Guid.Parse((await RunOk(gm, "create_card", new { name = "Goblin 1", templateId = template }))["id"]!.ToString());
            await RunOk(gm, "create_card", new { name = "Innkeeper" });
            var npcs = Folder(TreeEntryTypes.Card, "NPCs");
            var monsters = Folder(TreeEntryTypes.Card, "Monsters", npcs);
            File(TreeEntryTypes.Card, goblin, monsters);
            var templateFolder = Folder(TreeEntryTypes.CardTemplate, "Bestiary");
            File(TreeEntryTypes.CardTemplate, template, templateFolder);

            var cards = await RunOk(gm, "list_cards");
            Assert.Equal(new[] { "Goblin 1", "Innkeeper" }, Names(cards["cards"]!, "name"));
            var goblinRow = cards["cards"]!.Single(c => c["name"]!.ToString() == "Goblin 1");
            Assert.Equal("NPCs/Monsters", goblinRow["folder"]!.ToString());
            Assert.Equal(template.ToString(), goblinRow["templateId"]!.ToString());
            Assert.Equal(new[] { "NPCs", "NPCs/Monsters" }, cards["folders"]!.Select(f => f.ToString()));

            Assert.Equal(new[] { "Goblin 1" }, Names((await RunOk(gm, "list_cards", new { folder = "NPCs" }))["cards"]!, "name"));
            Assert.Equal(new[] { "Innkeeper" }, Names((await RunOk(gm, "list_cards", new { search = "keeper" }))["cards"]!, "name"));

            var templates = JArray.Parse((await Run(gm, "list_templates")).Text);
            Assert.Equal("Bestiary", templates.Single(t => t["name"]!.ToString() == "Goblin")["folder"]!.ToString());
        }

        private Guid AddPlaylist(string name, PlaylistKind kind, params Guid[] tracks)
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            var id = Guid.NewGuid();
            db.Add(new PlaylistModel
            {
                Id = id,
                GameId = gameId,
                Name = name,
                Description = "",
                Kind = kind,
                Resources = db.Set<ResourceModel>().Where(r => tracks.Contains(r.Id)).ToList(),
            });
            db.SaveChanges();
            return id;
        }

        [Fact]
        public async Task ListPlaylists_ShowsTheGmThePlaylistsAndSoundboards_WithTracksAndFolders()
        {
            var rain = AddMaterial(gm.Id!.Value, "rain.mp3", new byte[] { 1 }, MimeType.MP3);
            var tavern = AddMaterial(gm.Id!.Value, "tavern.mp3", new byte[] { 1 }, MimeType.MP3);
            var door = AddMaterial(gm.Id!.Value, "door.mp3", new byte[] { 1 }, MimeType.MP3);
            var calm = AddPlaylist("Calm", PlaylistKind.Music, rain, tavern);
            AddPlaylist("Battle", PlaylistKind.Music);
            AddPlaylist("Effects", PlaylistKind.Soundboard, door);
            var ambience = Folder(TreeEntryTypes.Playlist, "Ambience");
            File(TreeEntryTypes.Playlist, calm, ambience);

            var all = await RunOk(gm, "list_playlists");

            var music = all["playlists"]!["items"]!;
            Assert.Equal(new[] { "Battle", "Calm" }, Names(music, "name"));
            var calmRow = music.Single(p => p["name"]!.ToString() == "Calm");
            Assert.Equal("Ambience", calmRow["folder"]!.ToString());
            Assert.Equal("stopped", calmRow["state"]!.ToString());
            Assert.Equal(new[] { "rain.mp3", "tavern.mp3" }, Names(calmRow["tracks"]!, "name"));
            Assert.Equal(new[] { "Ambience" }, all["playlists"]!["folders"]!.Select(f => f.ToString()));
            Assert.Equal("Effects", Assert.Single(all["soundboards"]!["items"]!)["name"]!.ToString());

            var soundboards = await RunOk(gm, "list_playlists", new { kind = "soundboard" });
            Assert.Null(soundboards["playlists"]);
            Assert.Equal(new[] { "Calm" }, Names((await RunOk(gm, "list_playlists", new { kind = "music", folder = "Ambience" }))["playlists"]!["items"]!, "name"));

            // Those panels are the GM's.
            var refused = await Run(player, "list_playlists");
            Assert.True(refused.IsError);
            Assert.Contains("runs the game", refused.Text);
        }
    }
}
