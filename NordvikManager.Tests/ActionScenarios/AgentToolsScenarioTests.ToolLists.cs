using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Services.Agents;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // Each tool costs the model context: a caller is offered only the tools that can work for them.
    public partial class AgentToolsScenarioTests
    {
        private async Task<List<string>> Offered(PlayerDTO actor) =>
            (await services.GetRequiredService<IAgentToolCatalog>().ToolsForAsync(new AgentCall { GameId = gameId, Actor = actor, Origin = AgentOrigin.Mcp }))
                .Select(t => t.Name).ToList();

        [Fact]
        public async Task ToolsFor_APlayer_LeavesOutWhatOnlyWhoRunsTheGameUses()
        {
            var gmTools = await Offered(gm);
            var playerTools = await Offered(player);

            Assert.Contains("play_sound", gmTools);
            Assert.Contains("read_event_log", gmTools);
            Assert.DoesNotContain("play_sound", playerTools);
            Assert.DoesNotContain("set_permissions", playerTools);
            Assert.DoesNotContain("folders", playerTools);
            Assert.Contains("send_chat", playerTools);
            Assert.Contains("write_material", playerTools); // their own materials
            Assert.True(playerTools.Count < gmTools.Count);

            // And a call anyway is refused before it runs.
            var refused = await Run(player, "read_event_log");
            Assert.True(refused.IsError);
            Assert.Contains("runs the game", refused.Text);
        }

        [Fact]
        public async Task ToolsFor_LeavesOutTheBuildingTools_WhileTheGameDoesntAllowChanges()
        {
            SwitchAi(llms: true, aiPlayers: true, gameChanges: false);

            var offered = await Offered(gm);

            Assert.DoesNotContain("create_map", offered);
            Assert.DoesNotContain("draw_shape", offered);
            Assert.Contains("get_game_overview", offered);
            Assert.Contains("play_sound", offered);
            var catalog = services.GetRequiredService<IAgentToolCatalog>();
            Assert.All(catalog.Tools.Where(t => t.ChangesGame), t => Assert.DoesNotContain(t.Name, offered));
        }

        [Theory]
        [InlineData("tokens", "# Token files")]
        [InlineData("styling", "--nordvik-accent")]
        [InlineData("layouts", "turn order")]
        [InlineData("drawing", "CENTRE")]
        public async Task GetGuide_GivesEachTopic_ToAnyPlayer(string topic, string expected)
        {
            var result = await Run(player, "get_guide", new { topic });

            Assert.False(result.IsError, result.Text);
            Assert.Contains(expected, result.Text);
        }

        [Fact]
        public async Task GetGuide_AndFolders_NameTheirChoices_WhenGivenAWrongOne()
        {
            var guide = await Run(gm, "get_guide", new { topic = "dragons" });
            Assert.True(guide.IsError);
            Assert.Contains("styling", guide.Text);

            var folders = await Run(gm, "folders", new { op = "rename", panel = "cards", path = "x" });
            Assert.True(folders.IsError);
            Assert.Contains("create, file, update, delete", folders.Text);
        }
    }
}
