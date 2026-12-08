using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Data.Contexts;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Services.Agents.Tools;
using NordvikManager.WebSockets;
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
    // Part 3: cards, the game's settings and actions.
    public partial class AgentToolsScenarioTests
    {
        private async Task<Guid> Template(string name, params (string Name, string Value)[] properties)
        {
            var processed = await lobby.HandleCommand(gm, new WebSocketCommand
            {
                Command = WebSocketCommandNames.TemplateAdd,
                Data = new JObject { ["name"] = name },
            });
            Assert.Equal(WebSocketCommandNames.ResultOk, processed.Result);
            var id = Guid.Parse(processed.Data!["id"]!.ToString());
            foreach (var (key, value) in properties)
                await RunOk(gm, "set_property", new { parentId = id, name = key, value });
            return id;
        }

        private List<PropertyModel> StoredProperties(Guid parentId)
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            return db.Set<PropertyModel>().Where(p => p.ParentID == parentId).ToList();
        }

        private List<CardModel> StoredCards()
        {
            using var scope = services.CreateScope();
            var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
            return db.Set<CardModel>().ToList();
        }

        [Fact]
        public async Task CreateCard_FromATemplate_CopiesEachPropertyOnce_ThenSetsTheGivenOnes()
        {
            var template = await Template("Goblin", ("hp", "7"), ("ac", "15"));
            var templates = JArray.Parse((await Run(gm, "list_templates")).Text);
            Assert.Contains(templates, t => t["name"]!.ToString() == "Goblin" && t["id"]!.ToString() == template.ToString());

            var card = await RunOk(gm, "create_card", new { name = "Goblin 1", templateId = template, properties = new { hp = "5", notes = "angry" } });

            var props = StoredProperties(Guid.Parse(card["id"]!.ToString()));
            Assert.Equal("5", Assert.Single(props, p => p.Name == "hp").Value);
            Assert.Equal("15", Assert.Single(props, p => p.Name == "ac").Value);
            Assert.Equal("angry", Assert.Single(props, p => p.Name == "notes").Value);
        }

        [Fact]
        public async Task CreateCard_ForAPlayer_IsTheirs()
        {
            var template = await Template("Hero", ("hp", "10"));
            var card = await RunOk(gm, "create_card", new { name = "Ana's hero", templateId = template, ownerPlayerId = player.Id });
            var id = card["id"]!.ToString();

            var read = await Run(player, "get_properties", new { parentId = id, name = "hp" });
            Assert.Contains("10", read.Text);
            Assert.Single(StoredProperties(Guid.Parse(id)), p => p.Name == "player_owner");
        }

        [Fact]
        public async Task CreateCard_BlankByAPlayer_IsRefused()
        {
            await Refused(player, "create_card", new { name = "Mine" });
            Assert.Empty(StoredCards());
        }

        [Fact]
        public async Task UpdateCard_KeepsWhatIsNotGiven()
        {
            var id = (await RunOk(gm, "create_card", new { name = "Bob" }))["id"]!.ToString();
            await RunOk(gm, "update_card", new { cardId = id, description = "A farmer." });
            await RunOk(gm, "update_card", new { cardId = id, name = "Bob the Brave" });

            var card = Assert.Single(StoredCards());
            Assert.Equal("Bob the Brave", card.Name);
            Assert.Equal("A farmer.", card.Description);
            await Refused(player, "update_card", new { cardId = id, name = "Bob the Bad" });
        }

        [Fact]
        public async Task DeleteCard_NeedsRemove()
        {
            var id = (await RunOk(gm, "create_card", new { name = "Bob" }))["id"]!.ToString();

            await Refused(player, "delete_card", new { cardId = id });
            Assert.Single(StoredCards());
            await RunOk(gm, "delete_card", new { cardId = id });
            Assert.Empty(StoredCards());
        }

        [Fact]
        public async Task DeleteProperty_RemovesIt_ButNeverAProtectedOne()
        {
            await RunOk(gm, "set_property", new { parentId = "game", name = "weather", value = "rain" });
            using (var scope = services.CreateScope())
            {
                var db = (DndOneContext)scope.ServiceProvider.GetRequiredService<IDbContext>();
                db.Add(new PropertyModel { Id = Guid.NewGuid(), ParentID = gameId, Name = "api_token", Value = "x", IsProtected = true, EntityName = "GameModel" });
                db.SaveChanges();
            }

            await Refused(player, "delete_property", new { parentId = "game", name = "weather" });
            await RunOk(gm, "delete_property", new { parentId = "game", name = "weather" });
            Assert.DoesNotContain(StoredProperties(gameId), p => p.Name == "weather");

            Assert.Contains("protected", (await Refused(gm, "delete_property", new { parentId = "game", name = "api_token" })).Text);
            Assert.Contains("no property", (await Refused(gm, "delete_property", new { parentId = "game", name = "nothing" })).Text);
        }

        [Fact]
        public async Task UpdateGameSettings_WritesTheAllowedOnes_AsTheSettingsPanelDoes()
        {
            await RunOk(gm, "update_game_settings", new { name = "Curse of the Moon", baseDistanceUnit = "m", baseDistancePerSquare = 1.5, useSquaredSystem = true });

            var props = StoredProperties(gameId);
            Assert.Equal("m", props.Single(p => p.Name == "baseDistanceUnit").Value);
            Assert.Equal("1.5", props.Single(p => p.Name == "baseDistancePerSquare").Value);
            Assert.Equal("true", props.Single(p => p.Name == "useSquaredSystem").Value);
            Assert.Equal("Curse of the Moon", JObject.Parse((await Run(gm, "get_game_overview")).Text)["game"]!.ToString());
        }

        [Theory]
        [InlineData("password")]
        [InlineData("somethingElse")]
        public async Task UpdateGameSettings_RefusesWhatIsNotOffered(string key)
        {
            var args = new Dictionary<string, object> { [key] = "true", ["baseDistanceUnit"] = "m" };

            await Refused(gm, "update_game_settings", args);
            Assert.DoesNotContain(StoredProperties(gameId), p => p.Name == key || p.Name == "baseDistanceUnit");
        }

        [Fact]
        public async Task UpdateGameSettings_IsRefusedToAPlayer_AndChecksValues()
        {
            await Refused(player, "update_game_settings", new { baseDistanceUnit = "m" });
            await Refused(gm, "update_game_settings", new { color = "red" });
            await Refused(gm, "update_game_settings", new { useSquaredSystem = "maybe" });
            Assert.DoesNotContain(StoredProperties(gameId), p => p.Name is "baseDistanceUnit" or "color" or "useSquaredSystem");
        }

        [Fact]
        public async Task UpdateAction_MergesWhatIsGiven_AndChecksTheSteps()
        {
            var id = (await RunOk(gm, "create_action", RollAction()))["id"]!.ToString();
            var listed = JArray.Parse((await Run(gm, "list_actions", new { includeOff = true })).Text);
            Assert.Contains(listed, a => a["id"]!.ToString() == id && a["off"]?.Value<bool>() == true);

            await RunOk(gm, "update_action", new { actionId = id, description = "A better check." });
            var stored = Assert.Single(StoredActions());
            Assert.Equal("check", stored.Name);
            Assert.Equal("my", stored.Prefix);
            Assert.Equal("A better check.", stored.Description);
            Assert.Contains("RollDice", stored.Content);

            var unknown = await Refused(gm, "update_action", new { actionId = id, content = new object[] { new { Type = "MakeCoffee", Data = new { } } } });
            Assert.Contains("MakeCoffee", unknown.Text);
            var huge = new object[] { new { Type = "RollDice", Data = new { DiceString = new string('1', CreateActionTool.MaxContentLength) } } };
            Assert.Contains("too long", (await Refused(gm, "update_action", new { actionId = id, content = huge })).Text);
            Assert.Contains("too long", (await Refused(gm, "create_action", new { name = "big", content = huge })).Text);
            Assert.Contains("RollDice", Assert.Single(StoredActions()).Content);

            await Refused(player, "update_action", new { actionId = id, description = "Mine." });
        }

        [Fact]
        public async Task UpdateAction_OfAnActionThatIsOn_SwitchesItOff_WhenWhatRunsChanges()
        {
            var id = (await RunOk(gm, "create_action", RollAction()))["id"]!.ToString();
            await RunOk(gm, "enable_action", new { actionId = id, enabled = true });

            // Name and description only: it stays on.
            var renamed = await RunOk(gm, "update_action", new { actionId = id, description = "Still the same." });
            Assert.True(renamed["enabled"]!.Value<bool>());
            Assert.True(Assert.Single(StoredActions()).IsEnabled);

            // New steps: off until someone switches it on again.
            var rewritten = await RunOk(gm, "update_action", new
            {
                actionId = id,
                content = new object[] { new { Type = "RollDice", Data = new { DiceString = "2d6" } } },
            });
            Assert.False(rewritten["enabled"]!.Value<bool>());
            Assert.Contains("switched off", rewritten["note"]!.ToString());
            Assert.False(Assert.Single(StoredActions()).IsEnabled);

            // A new hook too.
            await RunOk(gm, "enable_action", new { actionId = id, enabled = true });
            await RunOk(gm, "update_action", new { actionId = id, hook = 19, hookFilter = "go" });
            Assert.False(Assert.Single(StoredActions()).IsEnabled);
        }

        [Fact]
        public async Task EnableAction_AndDeleteAction_AreTheGms()
        {
            var id = (await RunOk(gm, "create_action", RollAction()))["id"]!.ToString();

            await Refused(player, "enable_action", new { actionId = id, enabled = true });
            await RunOk(gm, "enable_action", new { actionId = id, enabled = true });
            Assert.True(Assert.Single(StoredActions()).IsEnabled);
            Assert.Contains("already on", (await RunOk(gm, "enable_action", new { actionId = id, enabled = true }))["text"]!.ToString());

            await Refused(player, "delete_action", new { actionId = id });
            await RunOk(gm, "delete_action", new { actionId = id });
            Assert.Empty(StoredActions());
        }

        [Fact]
        public void Deleting_Tools_AreMarkedDestructive_AndOnlyThey()
        {
            var destructive = services.GetServices<NordvikManager.Services.Agents.IAgentTool>().Where(t => t.Destructive).Select(t => t.Name).OrderBy(n => n);

            Assert.Equal(new[]
            {
                "delete_action", "delete_card", "delete_element", "delete_layout", "delete_material", "delete_property", "delete_template",
                "remove_from_turn_order", "reset_turn_order",
            }, destructive);
            Assert.All(services.GetServices<NordvikManager.Services.Agents.IAgentTool>().Where(t => t.Destructive), t => Assert.False(t.ReadOnly));
        }
    }
}
