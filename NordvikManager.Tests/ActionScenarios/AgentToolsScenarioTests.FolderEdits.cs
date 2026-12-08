using NordvikManager.Application.Services;
using NordvikManager.WebSockets.Core;
using Newtonsoft.Json.Linq;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // Organising folders: an AI makes, renames, moves and removes a panel's folders and files
    // things in them, through the lobby's tree_* commands; that's for who runs the game.
    public partial class AgentToolsScenarioTests
    {
        private async Task<Guid> NewCard(string name) =>
            Guid.Parse((await RunOk(gm, "create_card", new { name }))["id"]!.ToString());

        private async Task<string?> CardFolder(string name) =>
            (await RunOk(gm, "list_cards"))["cards"]!.Single(c => c["name"]!.ToString() == name)["folder"] is { Type: not JTokenType.Null } f
                ? f.ToString() : null;

        [Fact]
        public async Task CreateFolder_MakesThePath_AndMoveToFolder_FilesCardsInIt()
        {
            var goblin = await NewCard("Goblin");
            var innkeeper = await NewCard("Innkeeper");

            var made = await RunOk(gm, "folders", new { op = "create", panel = "cards", path = "NPCs/Villagers" });
            Assert.Equal(2, made["created"]!.Value<int>());
            Assert.Equal(0, (await RunOk(gm, "folders", new { op = "create", panel = "Cards", path = "/NPCs/" }))["created"]!.Value<int>());
            Assert.Contains(sent, c => c.Command.Command == WebSocketCommandNames.TreeAdd);

            await RunOk(gm, "folders", new { op = "file", panel = "cards", ids = new[] { goblin, innkeeper }, folder = "npcs/villagers" });
            Assert.Equal("NPCs/Villagers", await CardFolder("Goblin"));
            Assert.Equal("NPCs/Villagers", await CardFolder("Innkeeper"));

            await RunOk(gm, "folders", new { op = "file", panel = "cards", ids = new[] { goblin }, folder = "/" });
            Assert.Null(await CardFolder("Goblin"));

            var missing = await Run(gm, "folders", new { op = "file", panel = "cards", ids = new[] { goblin }, folder = "Monsters" });
            Assert.True(missing.IsError);
            Assert.Contains("NPCs/Villagers", missing.Text);

            var stranger = await Run(gm, "folders", new { op = "file", panel = "cards", ids = new[] { Guid.NewGuid() }, folder = "NPCs" });
            Assert.True(stranger.IsError);
            Assert.Contains("Not in the cards panel", stranger.Text);

            var badPanel = await Run(gm, "folders", new { op = "create", panel = "dice", path = "x" });
            Assert.True(badPanel.IsError);
            Assert.Contains("materials", badPanel.Text);
        }

        [Fact]
        public async Task UpdateFolder_RenamesAndMoves_ButNeverIntoItself()
        {
            var goblin = await NewCard("Goblin");
            await RunOk(gm, "folders", new { op = "create", panel = "cards", path = "NPCs/Monsters" });
            await RunOk(gm, "folders", new { op = "create", panel = "cards", path = "Bestiary" });
            await RunOk(gm, "folders", new { op = "file", panel = "cards", ids = new[] { goblin }, folder = "NPCs/Monsters" });

            var renamed = await RunOk(gm, "folders", new { op = "update", panel = "cards", path = "NPCs/Monsters", name = "Foes" });
            Assert.Equal("NPCs/Foes", renamed["folder"]!.ToString());
            Assert.Equal("NPCs/Foes", await CardFolder("Goblin"));

            var moved = await RunOk(gm, "folders", new { op = "update", panel = "cards", path = "NPCs/Foes", moveTo = "Bestiary" });
            Assert.Equal("Bestiary/Foes", moved["folder"]!.ToString());
            Assert.Equal("Bestiary/Foes", await CardFolder("Goblin"));

            var loop = await Run(gm, "folders", new { op = "update", panel = "cards", path = "Bestiary", moveTo = "Bestiary/Foes" });
            Assert.True(loop.IsError);
            Assert.Contains("itself", loop.Text);

            await RunOk(gm, "folders", new { op = "update", panel = "cards", path = "Bestiary/Foes", moveTo = "/" });
            Assert.Equal("Foes", await CardFolder("Goblin"));
        }

        [Fact]
        public async Task DeleteFolder_RemovesOnlyEmptyFolders()
        {
            var goblin = await NewCard("Goblin");
            await RunOk(gm, "folders", new { op = "create", panel = "cards", path = "NPCs/Monsters" });
            await RunOk(gm, "folders", new { op = "file", panel = "cards", ids = new[] { goblin }, folder = "NPCs/Monsters" });

            var full = await Run(gm, "folders", new { op = "delete", panel = "cards", path = "NPCs/Monsters" });
            Assert.True(full.IsError);
            Assert.Contains("isn't empty", full.Text);
            Assert.True((await Run(gm, "folders", new { op = "delete", panel = "cards", path = "NPCs" })).IsError);

            await RunOk(gm, "folders", new { op = "file", panel = "cards", ids = new[] { goblin }, folder = "/" });
            await RunOk(gm, "folders", new { op = "delete", panel = "cards", path = "NPCs/Monsters" });
            await RunOk(gm, "folders", new { op = "delete", panel = "cards", path = "NPCs" });
            Assert.Empty((await RunOk(gm, "list_cards"))["folders"]!);
        }

        [Fact]
        public async Task FolderTools_AreForWhoRunsTheGame()
        {
            Folder(TreeEntryTypes.Card, "NPCs");

            var create = await Run(player, "folders", new { op = "create", panel = "cards", path = "Mine" });
            Assert.True(create.IsError);
            Assert.Contains("runs the game", create.Text);
            Assert.True((await Run(player, "folders", new { op = "delete", panel = "cards", path = "NPCs" })).IsError);
        }
    }
}
