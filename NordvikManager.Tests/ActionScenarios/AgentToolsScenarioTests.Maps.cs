using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Data.Contexts;
using NordvikManager.Domain.Entities.Resources;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Services.Agents;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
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
    // Part 3: the tools that change the game (maps, tokens, turn order), as the GM and as a
    // player with Read on the game only.
    public partial class AgentToolsScenarioTests
    {
        private async Task<JObject> RunOk(PlayerDTO actor, string tool, object? args = null)
        {
            var result = await Run(actor, tool, args);
            Assert.False(result.IsError, $"{tool}: {result.Text}");
            return result.Text.TrimStart().StartsWith('{') ? JObject.Parse(result.Text) : new JObject { ["text"] = result.Text };
        }

        private async Task<AgentToolResult> Refused(PlayerDTO actor, string tool, object? args = null)
        {
            var result = await Run(actor, tool, args);
            Assert.True(result.IsError, $"{tool} should be refused: {result.Text}");
            return result;
        }

        private IAgentTool Tool(string name) => services.GetServices<IAgentTool>().Single(t => t.Name == name);

        /// <summary>A map shown in a battle map view, as a new game has.</summary>
        private async Task<(Guid MapId, Guid ViewId)> ShownMap(string name = "Cave")
        {
            var map = await RunOk(gm, "create_map", new { name, gridSize = 50 });
            var mapId = Guid.Parse(map["id"]!.ToString());
            var view = await RunOk(gm, "create_battle_map", new { name = "Main", mapId });
            return (mapId, Guid.Parse(view["id"]!.ToString()));
        }

        private void AddTokenFile(string key)
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            db.Add(new ResourceModel
            {
                Id = Guid.NewGuid(), GameId = gameId, PlayerId = gm.Id!.Value, Key = key, Name = key,
                Data = Encoding.UTF8.GetBytes("""{"object":{"type":"image","opacity":1}}"""),
            });
            db.SaveChanges();
        }

        private List<WebSocketCommand> SentTo(PlayerDTO who, string command)
        {
            lock (sent)
                return sent.Where(x => x.To == who && x.Command.Command == command).Select(x => x.Command).ToList();
        }

        [Fact]
        public async Task CreateMap_NamesIt_AndTheOverviewShowsItsView()
        {
            var (mapId, viewId) = await ShownMap("Dragon's lair");

            var overview = JObject.Parse((await Run(gm, "get_game_overview")).Text);
            Assert.Contains(overview["maps"]!, m => m["name"]!.ToString() == "Dragon's lair" && m["id"]!.ToString() == mapId.ToString());
            Assert.Equal(mapId.ToString(), overview["currentMapId"]!.ToString());
            Assert.Contains(overview["battleMaps"]!, b => b["id"]!.ToString() == viewId.ToString() && b["mapId"]!.ToString() == mapId.ToString());

            await Refused(player, "create_map", new { name = "Mine" });
        }

        [Fact]
        public async Task UpdateMap_ChangesOnlyWhatIsGiven_AndNoChangeIsNoError()
        {
            var (mapId, _) = await ShownMap();

            await RunOk(gm, "update_map", new { gridSize = 70 });
            await RunOk(gm, "update_map", new { mapId, gridSize = 70 });

            var listed = JObject.Parse((await Run(gm, "list_elements", new { mapId })).Text);
            Assert.Equal("Cave", listed["mapName"]!.ToString());
            Assert.Equal(70, listed["gridSize"]!.Value<int>());
            await Refused(player, "update_map", new { mapId, name = "Mine" });
        }

        [Fact]
        public async Task ShowMap_SwitchesTheView()
        {
            var (_, viewId) = await ShownMap("First");
            var second = Guid.Parse((await RunOk(gm, "create_map", new { name = "Second" }))["id"]!.ToString());

            await RunOk(gm, "show_map", new { mapId = second });

            var overview = JObject.Parse((await Run(gm, "get_game_overview")).Text);
            Assert.Equal(second.ToString(), overview["currentMapId"]!.ToString());
            Assert.Contains(SentTo(player, WebSocketCommandNames.MapChange), c => c.Data!["id"]!.ToString() == viewId.ToString());
            await Refused(player, "show_map", new { mapId = second });
        }

        [Fact]
        public async Task Tokens_AreCreatedUpdatedAndDeleted_WithTheElementsRights()
        {
            var (mapId, _) = await ShownMap();
            AddTokenFile("goblin.token");

            var created = await RunOk(gm, "create_token", new { token = "goblin.token", left = 100, top = 150 });
            var id = created["id"]!.ToString();
            Assert.Equal(mapId.ToString(), created["mapId"]!.ToString());
            Assert.Contains(SentTo(player, WebSocketCommandNames.ElementAdd), c => c.Data!["id"]!.ToString() == id);

            await RunOk(gm, "update_element", new { elementId = id, top = 200, angle = 90 });
            var element = JObject.Parse((await Run(gm, "list_elements", new { mapId })).Text)["elements"]!.Single(e => e["id"]!.ToString() == id);
            Assert.Equal(100, element["left"]!.Value<double>());
            Assert.Equal(200, element["top"]!.Value<double>());
            Assert.Equal(50, element["width"]!.Value<double>());
            Assert.Equal(100, element["layer"]!.Value<int>());
            Assert.Contains(element["properties"]!.Children<JProperty>(), p => p.Name == "isToken");

            await Refused(player, "update_element", new { elementId = id, left = 0 });
            await Refused(player, "delete_element", new { elementId = id });
            await RunOk(gm, "delete_element", new { elementId = id });
            Assert.Empty(JObject.Parse((await Run(gm, "list_elements", new { mapId })).Text)["elements"]!);
        }

        [Fact]
        public async Task CreateToken_FromACardWithoutAToken_SaysSo()
        {
            await ShownMap();
            var card = await RunOk(gm, "create_card", new { name = "Bob" });

            var result = await Refused(gm, "create_token", new { cardId = card["id"]!.ToString(), left = 0, top = 0 });
            Assert.Contains("token", result.Text);
            await Refused(gm, "create_token", new { left = 0, top = 0 });
        }

        [Fact]
        public async Task UpdateElement_WithNothingToChange_IsAnError()
        {
            var result = await Refused(gm, "update_element", new { elementId = Guid.NewGuid() });
            Assert.Contains("Nothing to change", result.Text);
        }

        [Fact]
        public async Task TurnOrder_IsBuiltSortedAndCleared_ByTheGmOnly()
        {
            var (mapId, _) = await ShownMap();
            AddTokenFile("goblin.token");
            var goblin = (await RunOk(gm, "create_token", new { token = "goblin.token", left = 0, top = 0 }))["id"]!.ToString();

            var added = await RunOk(gm, "add_to_turn_order", new
            {
                entries = new object[] { new { elementId = goblin, initiative = 8 }, new { name = "Lair action", initiative = 20 } },
            });
            Assert.Equal(2, added["added"]!.Count());
            await Refused(player, "add_to_turn_order", new { entries = new object[] { new { name = "Me" } } });

            await RunOk(gm, "set_initiative", new { elementId = goblin, initiative = 25 });
            var order = JObject.Parse((await Run(gm, "get_turn_order", new { mapId })).Text);
            Assert.Equal(new[] { "Token", "Lair action" }, order["entries"]!.Select(e => e["name"]!.ToString()));
            Assert.Equal(25, order["entries"]![0]!["initiative"]!.Value<double>());

            await RunOk(gm, "sort_turn_order");
            var lair = order["entries"]!.Single(e => e["name"]!.ToString() == "Lair action")["id"]!.ToString();
            await RunOk(gm, "remove_from_turn_order", new { entryIds = new[] { lair } });
            Assert.Single(JObject.Parse((await Run(gm, "get_turn_order")).Text)["entries"]!);

            await Refused(player, "reset_turn_order", new { clear = true });
            await RunOk(gm, "reset_turn_order", new { clear = true });
            Assert.Contains("no turn order", (await Run(gm, "get_turn_order")).Text);
        }
    }
}
