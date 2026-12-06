using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using Newtonsoft.Json.Linq;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // A GM-only drawing (Tools → Draw → Area, "Visible to: GM only"): element_add with
    // gmOnly. Players never receive it, neither pushed nor on loading the map, until it's shared.
    public partial class AgentToolsScenarioTests
    {
        private async Task<string> AddDrawing(PlayerDTO by, Guid mapId, bool gmOnly)
        {
            var processed = await lobby.HandleCommand(by, new WebSocketCommand
            {
                Command = WebSocketCommandNames.ElementAdd,
                Data = new JObject
                {
                    ["mapId"] = mapId,
                    ["layer"] = 50,
                    ["object"] = """{"type":"rect","left":10,"top":10,"width":100,"height":80}""",
                    ["gmOnly"] = gmOnly,
                },
            });
            Assert.Equal(WebSocketCommandNames.ResultOk, processed.Result);
            return processed.Data!["id"]!.ToString();
        }

        private async Task<bool> SeesElement(PlayerDTO who, Guid mapId, string id) =>
            JObject.Parse((await Run(who, "list_elements", new { mapId })).Text)["elements"]!.Any(e => e["id"]!.ToString() == id);

        [Fact]
        public async Task GmOnlyDrawing_NeverReachesThePlayers_UntilShared()
        {
            var (mapId, _) = await ShownMap();
            var hidden = await AddDrawing(gm, mapId, gmOnly: true);
            var shown = await AddDrawing(gm, mapId, gmOnly: false);

            Assert.Contains(SentTo(gm, WebSocketCommandNames.ElementAdd), c => c.Data!["id"]!.ToString() == hidden);
            Assert.DoesNotContain(SentTo(player, WebSocketCommandNames.ElementAdd), c => c.Data!["id"]!.ToString() == hidden);
            Assert.Contains(SentTo(player, WebSocketCommandNames.ElementAdd), c => c.Data!["id"]!.ToString() == shown);
            Assert.True(await SeesElement(gm, mapId, hidden));
            Assert.False(await SeesElement(player, mapId, hidden));
            Assert.True(await SeesElement(player, mapId, shown));

            // Moving it doesn't leak it either.
            await lobby.HandleCommand(gm, new WebSocketCommand
            {
                Command = WebSocketCommandNames.ElementUpdate,
                Data = new JObject { ["id"] = hidden, ["object"] = """{"left":40}""" },
            });
            Assert.Empty(SentTo(player, WebSocketCommandNames.ElementUpdate).Where(c => c.Data!["id"]!.ToString() == hidden));

            // Shared with everyone (Permissions → Everyone → See): the players see it.
            await lobby.HandleCommand(gm, new WebSocketCommand
            {
                Command = WebSocketCommandNames.PermissionsUpdate,
                Data = new JObject
                {
                    ["id"] = hidden,
                    ["entityType"] = "ElementModel",
                    ["permissions"] = new JObject { [Guid.Empty.ToString()] = 1 },
                },
            });
            Assert.True(await SeesElement(player, mapId, hidden));
        }
    }
}
