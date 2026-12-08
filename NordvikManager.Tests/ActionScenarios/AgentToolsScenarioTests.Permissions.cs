using Newtonsoft.Json.Linq;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // Who sees what: the GM's AI reveals a card to the players and hides it again, as the
    // Permissions tab does; players' AIs can't.
    public partial class AgentToolsScenarioTests
    {
        private async Task<bool> PlayerSeesCard(string name) =>
            (await RunOk(player, "list_cards"))["cards"]!.Any(c => c["name"]!.ToString() == name);

        [Fact]
        public async Task SetPermissions_RevealsACardToEveryone_AndHidesItFromOnePlayer()
        {
            var handout = Guid.Parse((await RunOk(gm, "create_card", new { name = "Old map" }))["id"]!.ToString());
            Assert.False(await PlayerSeesCard("Old map"));

            var shown = await RunOk(gm, "set_permissions", new { id = handout, type = "card", everyone = "see" });
            Assert.Equal("see", shown["everyone"]!.ToString());
            Assert.True(await PlayerSeesCard("Old map"));

            // A player's own level wins over everyone's; by name.
            await RunOk(gm, "set_permissions", new { id = handout, type = "card", players = new { ana = "none" } });
            Assert.False(await PlayerSeesCard("Old map"));

            var perms = await RunOk(gm, "get_permissions", new { id = handout, type = "card" });
            Assert.Equal("see", perms["everyone"]!.ToString());
            var ana = perms["players"]!.Single(p => p["name"]!.ToString() == "Ana");
            Assert.Equal("none", ana["level"]!.ToString());

            // Unset: back to everyone's.
            await RunOk(gm, "set_permissions", new { id = handout, type = "card", players = new System.Collections.Generic.Dictionary<string, string> { [player.Id!.Value.ToString()] = "unset" } });
            Assert.True(await PlayerSeesCard("Old map"));
        }

        [Fact]
        public async Task SetPermissions_SaysWhatsWrong_AndIsTheGmsOnly()
        {
            var card = Guid.Parse((await RunOk(gm, "create_card", new { name = "Secret" }))["id"]!.ToString());

            Assert.Contains("isn't a level", (await Run(gm, "set_permissions", new { id = card, type = "card", everyone = "peek" })).Text);
            Assert.Contains("no player", (await Run(gm, "set_permissions", new { id = card, type = "card", players = new { Bob = "see" } })).Text);
            Assert.Contains("\"type\"", (await Run(gm, "set_permissions", new { id = card, type = "spell", everyone = "see" })).Text);
            Assert.Contains("Say what", (await Run(gm, "set_permissions", new { id = card, type = "card" })).Text);

            var refused = await Run(player, "set_permissions", new { id = card, type = "card", everyone = "see" });
            Assert.True(refused.IsError);
            Assert.Contains("runs the game", refused.Text);
            Assert.True((await Run(player, "get_permissions", new { id = card, type = "card" })).IsError);
            Assert.False(await PlayerSeesCard("Secret"));
        }
    }
}
