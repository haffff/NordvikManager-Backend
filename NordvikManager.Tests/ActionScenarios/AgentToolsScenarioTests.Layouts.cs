using NordvikManager.Data.Contexts;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Entities;
using NordvikManager.Infrastructure.Interfaces;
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
    // Part 3: layouts made from a spec or a preset, and shown to everyone.
    public partial class AgentToolsScenarioTests
    {
        private List<LayoutModel> StoredLayouts()
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            return db.Set<LayoutModel>().ToList();
        }

        [Fact]
        public async Task CreateLayout_FromAPreset_PointsItsMapAtTheView()
        {
            var (mapId, viewId) = await ShownMap();

            var created = await RunOk(gm, "create_layout", new { name = "Combat", preset = "combat", makeDefault = true });

            var layout = Assert.Single(StoredLayouts());
            Assert.Equal("Combat", layout.Name);
            Assert.True(layout.Default);
            var contents = JObject.Parse(layout.Value)["_contents"]!;
            var map = contents.Single(c => c["type"]!.ToString() == "Battlemap");
            Assert.Equal(viewId.ToString(), map["syncId"]!.ToString());
            Assert.Equal(viewId.ToString(), map["props"]!["withID"]!.ToString());
            Assert.Equal(mapId.ToString(), map["mapId"]!.ToString());
            Assert.Contains(contents, c => c["type"]!.ToString() == "TurnOrderPanel");

            // Not shared: players don't see it.
            Assert.Empty(JArray.Parse((await Run(player, "list_layouts")).Text));
        }

        [Fact]
        public async Task ApplyLayout_SharesIt_AndSwitchesEveryone_ByTheGmOnly()
        {
            await ShownMap();
            var id = (await RunOk(gm, "create_layout", new
            {
                name = "Talk",
                spec = new { split = "columns", items = new object[] { new { panels = new[] { "chat" }, size = 70 }, new { panels = new[] { "players" } } } },
            }))["id"]!.ToString();

            await Refused(player, "apply_layout", new { layoutId = id });
            await RunOk(gm, "apply_layout", new { layoutId = id });

            Assert.Contains(SentTo(player, WebSocketCommandNames.LayoutForceChange), c => c.Data!.ToString() == id);
            Assert.Contains(JArray.Parse((await Run(player, "list_layouts")).Text), l => l["id"]!.ToString() == id);
        }

        [Fact]
        public async Task CreateLayout_WithAnUnknownPanel_ListsTheKnownOnes()
        {
            var result = await Refused(gm, "create_layout", new { name = "X", spec = new { panels = new[] { "coffee machine" } } });

            Assert.Contains("coffee machine", result.Text);
            Assert.Contains("TurnOrderPanel", result.Text);
            Assert.Empty(StoredLayouts());
        }

        [Fact]
        public async Task CreateLayout_WithAMap_NeedsABattleMapView()
        {
            var result = await Refused(gm, "create_layout", new { name = "X", preset = "combat" });
            Assert.Contains("create_battle_map", result.Text);
        }

        [Fact]
        public async Task CreateLayout_ByAPlayer_FollowsTheGamesRule()
        {
            await RunOk(player, "create_layout", new { name = "Mine", spec = new { panels = new[] { "chat" } } });

            await RunOk(gm, "update_game_settings", new { disallowPlayerLayouts = true });
            await Refused(player, "create_layout", new { name = "Mine too", spec = new { panels = new[] { "chat" } } });
            Assert.Single(StoredLayouts());
        }

        [Fact]
        public async Task SetDefaultLayout_MovesTheDefault_AndDeleteLayoutNeedsRemove()
        {
            var first = (await RunOk(gm, "create_layout", new { name = "A", spec = new { panels = new[] { "chat" } }, makeDefault = true }))["id"]!.ToString();
            var second = (await RunOk(gm, "create_layout", new { name = "B", spec = new { panels = new[] { "dice" } }, shareWithPlayers = true }))["id"]!.ToString();

            await RunOk(gm, "set_default_layout", new { layoutId = second });
            Assert.Equal("B", Assert.Single(StoredLayouts(), l => l.Default).Name);
            Assert.Contains(JArray.Parse((await Run(player, "list_layouts")).Text), l => l["id"]!.ToString() == second);

            await Refused(player, "delete_layout", new { layoutId = second });
            await RunOk(gm, "delete_layout", new { layoutId = first });
            Assert.Equal("B", Assert.Single(StoredLayouts()).Name);
        }

        private Guid? LayoutOf(PlayerDTO who)
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            return db.Set<NordvikManager.Domain.Entities.BattleMap.PlayerModel>().Single(p => p.Id == who.Id).LayoutId;
        }

        [Fact]
        public async Task SetDefaultLayout_ForOnePlayer_GivesThemTheirOwn_ByTheGmOnly()
        {
            await RunOk(gm, "create_layout", new { name = "Players", spec = new { panels = new[] { "chat" } }, makeDefault = true });
            var mine = (await RunOk(gm, "create_layout", new { name = "GM", spec = new { panels = new[] { "dice" } } }))["id"]!.ToString();

            await Refused(player, "set_default_layout", new { layoutId = mine, playerId = player.Id });
            await RunOk(gm, "set_default_layout", new { layoutId = mine, playerId = gm.Id });

            Assert.Equal(Guid.Parse(mine), LayoutOf(gm));
            Assert.Null(LayoutOf(player));
            Assert.Equal("Players", Assert.Single(StoredLayouts(), l => l.Default).Name);
            var listed = JArray.Parse((await Run(gm, "list_layouts")).Text).Single(l => l["id"]!.ToString() == mine);
            Assert.Equal(gm.Id.ToString(), Assert.Single((JArray)listed["players"]!).ToString());

            await RunOk(gm, "set_default_layout", new { layoutId = "default", playerId = gm.Id });
            Assert.Null(LayoutOf(gm));
        }
    }
}
