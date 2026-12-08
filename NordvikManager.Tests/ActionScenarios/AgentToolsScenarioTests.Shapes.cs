using NordvikManager.Data.Contexts;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Infrastructure.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // Drawing on the map (shapes and text, as the Tools panel's Area and Text tools do) and
    // reading the game's event log.
    public partial class AgentToolsScenarioTests
    {
        private Dictionary<string, string?> StoredObject(string elementId)
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            var id = Guid.Parse(elementId);
            return db.Set<ElementDetailModel>().Where(d => d.ElementId == id).ToDictionary(d => d.Key, d => d.Value);
        }

        [Fact]
        public async Task DrawShape_DrawsAreasAndText_AsTheToolsPanelDoes()
        {
            var (mapId, _) = await ShownMap();

            var rect = (await RunOk(gm, "draw_shape", new { shape = "rect", left = 100, top = 50, width = 200, height = 100, color = "#3366ff" }))["id"]!.ToString();
            var o = StoredObject(rect);
            Assert.Equal("rect", o["type"]);
            Assert.Equal("rgba(51,102,255,0.25)", o["fill"]);
            Assert.Equal("rgba(51,102,255,1)", o["stroke"]);
            Assert.Equal("200", o["width"]);

            // A circle is given by its centre and saved from its corner, as the Area tool saves one.
            var circle = (await RunOk(gm, "draw_shape", new { shape = "circle", left = 300, top = 300, radius = 50, style = "solid" }))["id"]!.ToString();
            o = StoredObject(circle);
            Assert.Equal("250", o["left"]);
            Assert.Equal("rgba(0,0,0,1)", o["stroke"]);

            var text = (await RunOk(gm, "draw_shape", new { shape = "text", left = 10, top = 10, text = "Here be dragons", fontSize = 60 }))["id"]!.ToString();
            Assert.Equal("Here be dragons", StoredObject(text)["text"]);
            Assert.Equal("i-text", StoredObject(text)["type"]);

            var polygon = await RunOk(gm, "draw_shape", new { shape = "polygon", points = new[] { new { x = 0, y = 0 }, new { x = 100, y = 0 }, new { x = 50, y = 80 } } });
            Assert.Equal(100, polygon["layer"]!.Value<int>());

            Assert.Equal(4, JObject.Parse((await Run(gm, "list_elements", new { mapId })).Text)["elements"]!.Count());

            Assert.True((await Run(gm, "draw_shape", new { shape = "rect", left = 0, top = 0, width = 10 })).IsError);
            Assert.True((await Run(gm, "draw_shape", new { shape = "polygon", points = new[] { new { x = 0, y = 0 } } })).IsError);
            Assert.True((await Run(gm, "draw_shape", new { shape = "rect", left = 0, top = 0, width = 10, height = 10, color = "red" })).IsError);
            Assert.True((await Run(gm, "draw_shape", new { shape = "star" })).IsError);
        }

        [Fact]
        public async Task DrawShape_GmOnly_HidesItFromPlayers()
        {
            var (mapId, _) = await ShownMap();

            var hidden = (await RunOk(gm, "draw_shape", new { shape = "text", left = 0, top = 0, text = "Trap", gmOnly = true }))["id"]!.ToString();
            var shown = (await RunOk(gm, "draw_shape", new { shape = "text", left = 0, top = 50, text = "Exit" }))["id"]!.ToString();

            Assert.False(await SeesElement(player, mapId, hidden));
            Assert.True(await SeesElement(player, mapId, shown));
            Assert.True(await SeesElement(gm, mapId, hidden));
        }

        [Fact]
        public async Task ReadEventLog_ShowsTheGmTheLog_Filtered()
        {
            lobby.EventLog.Log("Error", "Action", "Step 2 failed: no target", "Ana");
            lobby.EventLog.Log("Info", "Action", "Fireball ran", "Ana");
            lobby.EventLog.Log("Warning", "Addon", "Blocked a request");

            var all = await RunOk(gm, "read_event_log");
            Assert.Contains("Action", all["categories"]!.Select(c => c.ToString()));
            Assert.Equal("Blocked a request", all["entries"]!.Last()["message"]!.ToString());

            var errors = await RunOk(gm, "read_event_log", new { level = "error" });
            Assert.Equal("Step 2 failed: no target", Assert.Single(errors["entries"]!)["message"]!.ToString());
            Assert.Equal(2, (await RunOk(gm, "read_event_log", new { category = "action" }))["total"]!.Value<int>());
            Assert.Single((await RunOk(gm, "read_event_log", new { search = "fireball" }))["entries"]!);

            var firstId = all["entries"]!.First(e => e["message"]!.ToString() == "Fireball ran")["id"]!.ToString();
            var since = await RunOk(gm, "read_event_log", new { sinceId = firstId, category = "addon" });
            Assert.Equal("Blocked a request", Assert.Single(since["entries"]!)["message"]!.ToString());

            var refused = await Run(player, "read_event_log");
            Assert.True(refused.IsError);
            Assert.Contains("runs the game", refused.Text);
        }
    }
}
