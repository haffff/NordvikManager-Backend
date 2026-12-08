using NordvikManager.Application.Commands.Properties.GetProperties;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // The GM's own map layers: the AI sees them (list_layers, list_elements) and puts elements on them
    // (update_element); making, moving and removing them stays with the GM's layer menu.
    public partial class AgentToolsScenarioTests
    {
        // As the GM's layer menu adds one: after the layer with that number, or at the top.
        private async Task AddLayer(string name, int? after = null)
        {
            var processed = await lobby.HandleCommand(gm, new WebSocketCommand
            {
                Command = WebSocketCommandNames.CustomLayerAdd,
                Data = new JObject { ["name"] = name, ["afterLayerId"] = after },
            });
            Assert.Equal(WebSocketCommandNames.ResultOk, processed.Result);
        }

        [Fact]
        public async Task ListLayers_TheBuiltInOnesAndTheGmsOwn_BottomUp()
        {
            await AddLayer("Secrets");
            await AddLayer("Fog", after: -100);

            var layers = JArray.Parse((await Run(player, "list_layers")).Text);

            Assert.Equal(new[] { "map", "Fog", "grid", "token", "Secrets" }, layers.Select(l => l["name"]!.ToString()));
            var numbers = layers.Select(l => l["layer"]!.Value<int>()).ToList();
            Assert.Equal(numbers.OrderBy(n => n), numbers);
            Assert.True(layers.Single(l => (string?)l["name"] == "Fog")["custom"]!.Value<bool>());
            Assert.False(layers.Single(l => (string?)l["name"] == "grid")["custom"]!.Value<bool>());
            Assert.All(layers, l => Assert.Equal("visible", l["visibility"]!.ToString()));
        }

        [Fact]
        public async Task ListLayers_ShowsWhatTheGmHid()
        {
            await AddLayer("Secrets");
            await AddLayer("Traps");
            using (var scope = services.CreateScope())
            {
                var list = (await scope.ServiceProvider.GetRequiredService<IMediator>().Send(
                    new GetPropertiesCommand { Player = gm, ParentID = gameId, PropertyName = "customLayers" })).Single();
                var items = JArray.Parse(list.Value!);
                foreach (var (name, flags) in new[] { ("Secrets", new JObject { ["hidden"] = "false", ["gmOnly"] = "true" }),
                                                      ("Traps", new JObject { ["hidden"] = "true", ["gmOnly"] = "false" }) })
                {
                    var processed = await lobby.HandleCommand(gm, new WebSocketCommand
                    {
                        Command = WebSocketCommandNames.PropertyListItemUpdate,
                        Data = new JObject
                        {
                            ["propertyId"] = list.Id,
                            ["itemId"] = items.Single(i => (string?)i["fields"]!["name"] == name)["id"],
                            ["fields"] = flags,
                        },
                    });
                    Assert.Equal(WebSocketCommandNames.ResultOk, processed.Result);
                }
            }

            var layers = JArray.Parse((await Run(gm, "list_layers")).Text);
            Assert.Equal("gmOnly", layers.Single(l => (string?)l["name"] == "Secrets")["visibility"]!.ToString());
            Assert.Equal("hidden", layers.Single(l => (string?)l["name"] == "Traps")["visibility"]!.ToString());
        }

        [Fact]
        public async Task UpdateElement_PutsAnElementOnTheGmsOwnLayer_ByName()
        {
            var (mapId, _) = await ShownMap();
            AddTokenFile("goblin.token");
            await AddLayer("Secrets");
            var id = (await RunOk(gm, "create_token", new { token = "goblin.token", left = 100, top = 150 }))["id"]!.ToString();
            var secrets = JArray.Parse((await Run(gm, "list_layers")).Text).Single(l => (string?)l["name"] == "Secrets")["layer"]!.Value<int>();

            await RunOk(gm, "update_element", new { elementId = id, layer = "secrets" });

            var element = JObject.Parse((await Run(gm, "list_elements", new { mapId })).Text)["elements"]!.Single(e => e["id"]!.ToString() == id);
            Assert.Equal(secrets, element["layer"]!.Value<int>());
            Assert.Equal("Secrets", element["layerName"]!.ToString());

            // Back by a built-in name, and by number.
            await RunOk(gm, "update_element", new { elementId = id, layer = "token" });
            await RunOk(gm, "update_element", new { elementId = id, layer = secrets.ToString() });
            element = JObject.Parse((await Run(gm, "list_elements", new { mapId })).Text)["elements"]!.Single(e => e["id"]!.ToString() == id);
            Assert.Equal(secrets, element["layer"]!.Value<int>());
        }

        [Fact]
        public async Task UpdateElement_AnUnknownLayer_ListsTheGamesLayers()
        {
            await ShownMap();
            AddTokenFile("goblin.token");
            await AddLayer("Secrets");
            var id = (await RunOk(gm, "create_token", new { token = "goblin.token", left = 100, top = 150 }))["id"]!.ToString();

            var result = await Run(gm, "update_element", new { elementId = id, layer = "sky" });

            Assert.True(result.IsError);
            Assert.Contains("no layer \"sky\"", result.Text);
            Assert.Contains("Secrets", result.Text);
        }

        [Fact]
        public async Task TheLayerList_IsNotEditedAsAProperty()
        {
            await AddLayer("Secrets");

            var set = await Refused(gm, "set_property", new { parentId = "game", name = "customLayers", value = "[]" });
            Assert.Contains("layer menu", set.Text);
            await Refused(gm, "delete_property", new { parentId = "game", name = "customLayers" });

            Assert.Contains(JArray.Parse((await Run(gm, "list_layers")).Text), l => (string?)l["name"] == "Secrets");
        }
    }
}
