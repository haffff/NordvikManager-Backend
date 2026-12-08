using NordvikManager.Application.Commands.Agent;
using NordvikManager.Data.Contexts;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // The game's AI switches (Settings → Game → AI): "Enable LLMs" for any AI at all, "Enable
    // AI players" for agent players. Both off unless a GM turns them on.
    public partial class AgentToolsScenarioTests
    {
        private void SwitchAi(bool llms, bool aiPlayers, bool gameChanges = true)
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            db.Set<PropertyModel>().Single(p => p.ParentID == gameId && p.Name == AiSwitches.LlmsProperty).Value = llms ? "true" : "false";
            db.Set<PropertyModel>().Single(p => p.ParentID == gameId && p.Name == AiSwitches.AiPlayersProperty).Value = aiPlayers ? "true" : "false";
            db.Set<PropertyModel>().Single(p => p.ParentID == gameId && p.Name == AiSwitches.GameChangesProperty).Value = gameChanges ? "true" : "false";
            db.SaveChanges();
        }

        [Fact]
        public async Task LlmsOff_NoToolRuns_NotEvenAReadingOne()
        {
            SwitchAi(llms: false, aiPlayers: true);

            var read = await Run(gm, "get_game_overview");
            var write = await Run(gm, "send_chat", new { text = "hello" });

            Assert.True(read.IsError);
            Assert.Contains("AI is switched off", read.Text);
            Assert.True(write.IsError);
            Assert.Empty(StoredMessages());
        }

        [Fact]
        public async Task LlmsOff_TheAssistantIsRefused_WhateverItsOwnSettings()
        {
            ProviderSet();
            GameSettings();
            SwitchAi(llms: false, aiPlayers: true);

            var refused = await Ask(player, "/ai hello");

            Assert.Contains("AI is switched off", refused.Data!.ToString());
            Assert.DoesNotContain(StoredMessages(), m => m.ViaAgent);
        }

        [Fact]
        public async Task AiPlayersOff_TheyCantBeAdded_NorAct_ButPlayersAisStillCan()
        {
            var narrator = await AddAgent(gm, "Narrator");
            SwitchAi(llms: true, aiPlayers: false);

            var added = await lobby.HandleCommand(gm, new WebSocketCommand
            {
                Command = WebSocketCommandNames.AgentPlayerAdd,
                Data = new JObject { ["name"] = "Familiar" },
            });
            Assert.NotEqual(WebSocketCommandNames.ResultOk, added.Result);

            var asNarrator = await Run(narrator, "send_chat", new { text = "The door creaks." });
            Assert.True(asNarrator.IsError);
            Assert.Contains("AI players are switched off", asNarrator.Text);

            Assert.False((await Run(player, "send_chat", new { text = "I look around." })).IsError);
        }

        [Fact]
        public async Task AiPlayersOff_TheAssistantWontSpeakAsOne()
        {
            ProviderSet();
            var narrator = await AddAgent(gm, "Narrator");
            GameSettings(actAs: narrator.Id);
            SwitchAi(llms: true, aiPlayers: false);

            var refused = await Ask(player, "/ai who are you?");

            Assert.Contains("AI players are switched off", refused.Data!.ToString());
        }

        [Fact]
        public async Task GameChangesOff_TheAiOnlyPlays()
        {
            var (mapId, _) = await ShownMap();
            SwitchAi(llms: true, aiPlayers: true, gameChanges: false);

            var refused = await Run(gm, "create_map", new { name = "Another" });
            Assert.True(refused.IsError);
            Assert.Contains("may not change this game", refused.Text);
            Assert.True((await Run(gm, "create_layout", new { name = "X", preset = "combat" })).IsError);

            Assert.False((await Run(gm, "send_chat", new { text = "Roll!" })).IsError);
            Assert.False((await Run(gm, "roll", new { dice = "1d20" })).IsError);
            Assert.False((await Run(gm, "list_elements", new { mapId })).IsError);
            Assert.False((await Run(gm, "set_property", new { parentId = "game", name = "weather", value = "rain" })).IsError);

            // ...but not the game's settings, which update_game_settings would refuse.
            var setting = await Run(gm, "set_property", new { parentId = "game", name = "disallowPlayerLayouts", value = "true" });
            Assert.True(setting.IsError);
            Assert.Contains("may not change this game", setting.Text);
            Assert.DoesNotContain(StoredProperties(gameId), p => p.Name == "disallowPlayerLayouts");
        }

        [Fact]
        public async Task Refusals_BeforeATool_Runs_GoToTheEventLog_Too()
        {
            SwitchAi(llms: true, aiPlayers: true, gameChanges: false);

            Assert.True((await Run(gm, "create_map", new { name = "Another" })).IsError);
            Assert.True((await Run(gm, "no_such_tool")).IsError);

            var entries = lobby.EventLog.GetEntries().Where(e => e.Category == "AI").Select(e => e.Message).ToList();
            Assert.Contains(entries, m => m.Contains("create_map") && m.Contains("may not change this game"));
            Assert.Contains(entries, m => m.Contains("no_such_tool"));
        }

        [Fact]
        public void GameChanging_Tools_AreTheBuildingOnes()
        {
            var changing = services.GetServices<NordvikManager.Services.Agents.IAgentTool>().Where(t => t.ChangesGame).Select(t => t.Name).OrderBy(n => n);

            Assert.Equal(new[]
            {
                "add_to_turn_order", "apply_layout", "apply_template", "create_action", "create_battle_map", "create_card", "create_folder", "create_layout", "create_map", "create_template",
                "create_token", "delete_action", "delete_card", "delete_element", "delete_folder", "delete_layout", "delete_material", "delete_property", "delete_template", "draw_shape", "enable_action", "move_to_folder",
                "remove_from_turn_order", "reset_turn_order", "save_token_file", "set_default_layout", "set_initiative", "show_map", "sort_turn_order",
                "update_action", "update_card", "update_element", "update_folder", "update_game_settings", "update_map", "update_template", "write_material",
            }, changing);
            Assert.All(services.GetServices<NordvikManager.Services.Agents.IAgentTool>().Where(t => t.ChangesGame), t => Assert.False(t.ReadOnly));
        }

        [Fact]
        public async Task TheSwitches_AreNeverDeletedByAnAi()
        {
            var result = await Run(gm, "delete_property", new { parentId = "game", name = AiSwitches.GameChangesProperty });

            Assert.True(result.IsError);
            Assert.Contains("only a GM changes it", result.Text);
        }

        [Fact]
        public async Task TheSwitches_AreNeverSetByAnAi()
        {
            var result = await Run(gm, "set_property", new { parentId = "game", name = AiSwitches.AiPlayersProperty, value = "false" });

            Assert.True(result.IsError);
            Assert.Contains("only a GM changes it", result.Text);
        }
    }
}
