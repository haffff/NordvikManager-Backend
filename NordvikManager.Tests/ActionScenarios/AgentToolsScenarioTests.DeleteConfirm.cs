using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Entities.Security;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Services.Implementations.HookArgs;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // An action's deletes are confirmed first (DeleteConfirmation): by the player who started it,
    // or a GM for a hook; once per run; "don't ask again" per player, game and prefix.
    public partial class AgentToolsScenarioTests
    {
        private async Task<string[]> AddElementsAsGm(int count = 1)
        {
            var (mapId, _) = await ShownMap();
            await RunSteps(Enumerable.Range(0, count).Select(_ => Step("Element", new { Shape = "circle", At = "100,100", Radius = "1" })).ToArray(), name: "draw");
            return Db(db => db.Elements!.Where(e => e.MapId == mapId).Select(e => e.Id.ToString()).ToArray());
        }

        private bool ElementExists(string id) => Db(db => db.Elements!.Any(e => e.Id == Guid.Parse(id)));

        /// <summary>Adds an action players may run (enabled, Execute for this player) and runs it as them.</summary>
        private async Task RunAsPlayer(object content, string name, object? args = null)
        {
            await RunOk(gm, "create_action", new { prefix = "test", name, content });
            Db(db =>
            {
                var action = db.Actions!.Single(a => a.Prefix == "test" && a.Name == name);
                action.IsEnabled = true;
                db.Add(new PermissionModel { Id = Guid.NewGuid(), ModelID = action.Id, PlayerID = player.Id!.Value, Permission = Permission.Execute });
                return db.SaveChanges();
            });
            var data = args == null ? new JObject() : JObject.FromObject(args);
            await lobby.ActionProcessingService.ExecActionAsync($"test/{name}",
                new CommandHookArgs { Player = player, Data = data, Command = new WebSocketCommand { Command = WebSocketCommandNames.CmdExecuteAction } },
                data.ToObject<Dictionary<string, object>>());
        }

        private List<(PlayerDTO To, string Message)> DeleteQuestions()
        {
            lock (deleteQuestions) return deleteQuestions.ToList();
        }

        [Fact]
        public async Task DeleteConfirm_AsksWhoStartedIt_OnceARun()
        {
            var ids = await AddElementsAsGm(2);
            var (first, second) = (ids[0], ids[1]);
            lock (deleteQuestions) deleteQuestions.Clear();

            await RunAsPlayer(new[]
            {
                Step("Element", new { Operation = "Delete", ElementId = first }),
                Step("Element", new { Operation = "Delete", ElementId = second }),
            }, "sweep");

            NoErrorsLogged();
            var (to, message) = Assert.Single(DeleteQuestions());
            Assert.Equal(player.Id, to.Id);
            Assert.Contains("'sweep' (from test) is about to delete an element on the map", message);
            Assert.False(ElementExists(first));
            Assert.False(ElementExists(second));
        }

        [Fact]
        public async Task DeleteConfirm_No_StopsTheAction_BeforeDeleting()
        {
            var element = (await AddElementsAsGm())[0];
            deleteAnswer = DeleteConfirmation.No;

            await RunAsPlayer(new[]
            {
                Step("Element", new { Operation = "Delete", ElementId = element }),
                Step("SetVariable", new { Name = "after", Value = "ran" }),
            }, "nope");

            Assert.True(ElementExists(element));
            Assert.Contains(lobby.EventLog.GetEntries(), e => e.Message.Contains("didn't confirm deleting an element on the map"));
        }

        [Fact]
        public async Task DeleteConfirm_DontAskAgain_IsRememberedForThatPrefix_UntilForgotten()
        {
            var ids = await AddElementsAsGm(2);
            var (first, second) = (ids[0], ids[1]);
            lock (deleteQuestions) deleteQuestions.Clear();
            deleteAnswer = DeleteConfirmation.RememberAnswer("test");

            await RunAsPlayer(new[] { Step("Element", new { Operation = "Delete", ElementId = "%id%" }) }, "remove", new { id = first });
            deleteAnswer = null; // asked again, it would go unanswered and stop
            await lobby.ActionProcessingService.ExecActionAsync("test/remove",
                new CommandHookArgs { Player = player, Data = new JObject(), Command = new WebSocketCommand { Command = WebSocketCommandNames.CmdExecuteAction } },
                new Dictionary<string, object> { ["id"] = second });

            Assert.Single(DeleteQuestions());
            Assert.False(ElementExists(first));
            Assert.False(ElementExists(second));
            Assert.Equal(new[] { "test" }, JsonConvert.DeserializeObject<string[]>(Db(db => db.Players!.Single(p => p.Id == player.Id).SkipDeleteConfirmFor)!));

            // The player's settings list it, and can ask again.
            var list = await lobby.HandleCommand(player, new WebSocketCommand { Command = WebSocketCommandNames.DeleteConfirmList });
            Assert.Equal(new[] { "test" }, list.Data!.ToObject<string[]>());
            var forget = await lobby.HandleCommand(player, new WebSocketCommand { Command = WebSocketCommandNames.DeleteConfirmForget, Data = new JObject { ["prefix"] = "test" } });
            Assert.Equal(WebSocketCommandNames.ResultOk, forget.Result);
            Assert.Null(Db(db => db.Players!.Single(p => p.Id == player.Id).SkipDeleteConfirmFor));
            // Only the player's own: the GM's list is empty.
            var gmList = await lobby.HandleCommand(gm, new WebSocketCommand { Command = WebSocketCommandNames.DeleteConfirmList });
            Assert.Empty(gmList.Data!.ToObject<string[]>()!);
        }

        [Fact]
        public async Task DeleteConfirm_AHookRun_AsksTheGm()
        {
            var element = (await AddElementsAsGm())[0];
            lock (deleteQuestions) deleteQuestions.Clear();
            var hookAction = new ActionDto
            {
                Id = Guid.NewGuid(), Name = "cleanup", Prefix = "test", IsEnabled = true,
                Content = JsonConvert.SerializeObject(new[] { Step("Element", new { Operation = "Delete", ElementId = element }) }),
            };

            // Fired by the player's change, but nobody chose to run it: the GM confirms.
            await lobby.ActionProcessingService.ExecActionAsync(hookAction, new CommandHookArgs { Player = player, Data = new JObject() });

            NoErrorsLogged();
            Assert.Equal(gm.Id, Assert.Single(DeleteQuestions()).To.Id);
            Assert.False(ElementExists(element));
        }

        [Fact]
        public async Task DeleteConfirm_AHookRun_WithNoGmConnected_DeletesNothing()
        {
            var element = (await AddElementsAsGm())[0];
            lobby.ConnectedPlayers.Remove(lobby.ConnectedPlayers.Keys.Single(p => p.Id == gm.Id));
            var hookAction = new ActionDto
            {
                Id = Guid.NewGuid(), Name = "cleanup", Prefix = "test", IsEnabled = true,
                Content = JsonConvert.SerializeObject(new[] { Step("Element", new { Operation = "Delete", ElementId = element }) }),
            };

            await lobby.ActionProcessingService.ExecActionAsync(hookAction, new CommandHookArgs { Player = player, Data = new JObject() });

            Assert.True(ElementExists(element));
            Assert.Contains(LoggedErrors(), e => e.Contains("the GM isn't connected"));
        }

        [Fact]
        public async Task DeleteConfirm_CantBeSkipped_ByOverwritingItsVariable()
        {
            var element = (await AddElementsAsGm())[0];

            await RunSteps(new[]
            {
                Step("SetVariable", new { Name = DeleteConfirmation.Key, Value = "true" }),
                Step("Element", new { Operation = "Delete", ElementId = element }),
            }, name: "sneaky");

            Assert.True(ElementExists(element));
            Assert.Contains(LoggedErrors(), e => e.Contains("was overwritten"));
        }
    }
}
