using NordvikManager.Application.Commands.Actions;
using NordvikManager.Application.Commands.ActionTemplates;
using NordvikManager.Application.Commands.Addons.GetActionAddon;
using NordvikManager.Application.Commands.Properties.Proxy;
using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Entities;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Entities.Security;
using NordvikManager.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.UnitTests.Commands.ActionTemplates
{
    // Listing, importing and deleting templates, and what an action made from an addon's
    // template keeps of the addon, on a real SQLite database.
    public class ActionTemplateHandlersTests : SqliteHandlerTestBase
    {
        private readonly Guid gameId = Guid.NewGuid();
        private readonly Guid strangerId = Guid.NewGuid();
        private readonly Guid addonId = Guid.NewGuid();
        private PlayerDTO Gm => new() { Id = PlayerId, Name = "GM" };

        public ActionTemplateHandlersTests()
        {
            using var seed = SeedContext();
            seed.Games.Add(new GameModel
            {
                Id = gameId, Name = "Campaign", SystemPlayerId = Guid.NewGuid(), MasterId = PlayerId,
                Players = new List<PlayerModel> { new() { Id = PlayerId, Name = "GM" }, new() { Id = strangerId, Name = "Player" } },
                Addons = new List<AddonModel>
                {
                    new() { Id = addonId, Name = "Sync", Key = "sync", Network = new AddonNetwork { Hosts = new() { "https://api.example.com" } }, ActionTemplates = new() { Row("fetch") } },
                    new() { Id = Guid.NewGuid(), Name = "Off", Key = "off", IsEnabled = false, ActionTemplates = new() { Row("hidden") } },
                },
            });
            seed.Games.Add(new GameModel
            {
                Id = Guid.NewGuid(), Name = "Other", SystemPlayerId = Guid.NewGuid(),
                Addons = new List<AddonModel> { new() { Id = Guid.NewGuid(), Name = "Elsewhere", Key = "elsewhere", ActionTemplates = new() { Row("elsewhere") } } },
            });
            seed.Permissions.Add(new PermissionModel { Id = Guid.NewGuid(), ModelID = gameId, PlayerID = PlayerId, Permission = Permission.All });
            seed.SaveChanges();
        }

        private static ActionTemplateModel Row(string key) => new() { Id = Guid.NewGuid(), Key = key, Name = key, Category = "other", Start = "toolbar,chatCommand", Content = "[]" };

        private static string File(string key, string name) => $"{{ \"key\": \"{key}\", \"name\": \"{name}\", \"content\": [{{ \"Type\": \"Exit\", \"Data\": {{}} }}] }}";

        private Task<List<ActionTemplateDto>> List(string? user = "me", PlayerDTO? player = null) =>
            new GetActionTemplatesCommandHandler(Db, Mapper).Handle(new GetActionTemplatesCommand { GameId = gameId, Player = player ?? Gm, UserId = user }, CancellationToken.None);

        private Task<List<string>> Import(string json, string user = "me", PlayerDTO? player = null) =>
            new ImportActionTemplatesCommandHandler(Db, Mapper).Handle(new ImportActionTemplatesCommand { GameId = gameId, Player = player ?? Gm, UserId = user, Json = json }, CancellationToken.None);

        private Task<bool> Delete(Guid id, string user = "me") =>
            new DeleteActionTemplateCommandHandler(Db, Mapper).Handle(new DeleteActionTemplateCommand { Id = id, UserId = user }, CancellationToken.None);

        private async Task<Guid> MakeFrom(string? source)
        {
            var (_, id) = await new AddActionCommandHandler(Db, Mapper).Handle(new AddActionCommand
            {
                GameId = gameId, Player = Gm,
                Action = new ActionDto { Name = "Copy", Prefix = "mine", Description = "", Content = "[]", Source = source },
            }, CancellationToken.None);
            Db.ChangeTracker.Clear();
            return id;
        }

        private Task<bool> MayReach(Guid action, string url) => ProxySupport.IsAllowedByAddonAsync(Db, action, null, url, CancellationToken.None);

        [Fact]
        public async Task List_HasMine_TheEnabledAddons_AndTheBuiltIns()
        {
            await Import(File("shout", "Shout"));
            await Import(File("theirs", "Theirs"), user: "someone else");

            var all = await List();

            Assert.Equal("shout", Assert.Single(all, t => t.From == "mine").Key);
            var addons = Assert.Single(all, t => t.From == "addon");
            Assert.Equal(("fetch", "sync", "Sync"), (addons.Key, addons.AddonKey, addons.AddonName));
            Assert.Equal(new[] { "toolbar", "chatCommand" }, addons.Start);
            Assert.Equal("https://api.example.com", Assert.Single(addons.AddonNetwork!.Hosts!));
            Assert.Contains(all, t => t.From == "builtin" && t.Key == "area_damage");
        }

        [Fact]
        public async Task ListAndImport_AreForWhoRunsTheGame()
        {
            var stranger = new PlayerDTO { Id = strangerId, Name = "Player" };
            await Assert.ThrowsAsync<PermissionException>(() => List(player: stranger));
            await Assert.ThrowsAsync<PermissionException>(() => Import(File("a", "A"), player: stranger));
        }

        [Fact]
        public async Task Import_TakesAList_AndReplacesByKey()
        {
            Assert.Equal(new[] { "One", "Two" }, await Import($"[{File("one", "One")}, {File("two", "Two")}]"));
            await Import(File("one", "Better one"));

            Assert.Equal(new[] { "Better one", "Two" }, (await List()).Where(t => t.From == "mine").Select(t => t.Name));
        }

        [Fact]
        public async Task Import_WithOneWrong_KeepsNone()
        {
            await Assert.ThrowsAsync<WrongArgumentsException>(() => Import($"[{File("one", "One")}, {{ \"key\": \"two\" }}]"));
            await Assert.ThrowsAsync<WrongArgumentsException>(() => Import($"[{File("one", "One")}, {File("one", "Again")}]"));
            await Assert.ThrowsAsync<WrongArgumentsException>(() => Import("[]"));
            Assert.DoesNotContain(await List(), t => t.From == "mine");
        }

        [Fact]
        public async Task Delete_TakesOnlyYourOwn()
        {
            await Import(File("one", "One"));
            var mine = (await List()).Single(t => t.From == "mine").Id;
            var addons = (await List()).Single(t => t.From == "addon").Id;

            await Assert.ThrowsAsync<ResourceNotFoundException>(() => Delete(mine, user: "someone else"));
            await Assert.ThrowsAsync<ResourceNotFoundException>(() => Delete(addons));
            await Delete(mine);
            Assert.DoesNotContain(await List(), t => t.From == "mine");
        }

        [Fact]
        public async Task ActionFromAnAddonsTemplate_KeepsToTheAddonsNetwork_AlsoOnceItIsGone()
        {
            var copy = await MakeFrom("addon:sync/fetch");
            var own = await MakeFrom("builtin:area_damage");

            Assert.True(await MayReach(copy, "https://api.example.com/x"));
            Assert.False(await MayReach(copy, "https://evil.example.com/x"));
            Assert.True(await MayReach(own, "https://evil.example.com/x"));
            Assert.Equal("sync", await new GetActionAddonCommandHandler(Db, Mapper).Handle(new GetActionAddonCommand { ActionId = copy }, CancellationToken.None));

            using (var other = SeedContext())
            {
                other.Addons!.Remove(other.Addons.Single(a => a.Id == addonId));
                other.SaveChanges();
                Assert.Empty(other.ActionTemplates!.Where(t => t.Key == "fetch"));
            }
            Assert.False(await MayReach(copy, "https://evil.example.com/x"));
        }

        [Theory]
        [InlineData("addon:sync/nope")]
        [InlineData("addon:elsewhere/elsewhere")]
        public async Task ActionFromATemplateThatIsntThere_IsRefused(string source) =>
            await Assert.ThrowsAsync<WrongArgumentsException>(() => MakeFrom(source));

        [Fact]
        public async Task Update_LeavesSettingsAndSource_UnlessTold()
        {
            var id = await MakeFrom("addon:sync/fetch");
            async Task<ActionModel> Update(string? settings, string? source)
            {
                await new UpdateActionCommandHandler(Db, Mapper).Handle(new UpdateActionCommand
                {
                    GameId = gameId, Player = Gm,
                    Action = new ActionDto { Id = id, Name = "Copy", Prefix = "mine", Description = "", Content = "[]", Settings = settings, Source = source },
                }, CancellationToken.None);
                Db.ChangeTracker.Clear();
                return await Db.Actions!.AsNoTracking().SingleAsync(a => a.Id == id);
            }

            Assert.Contains("\"value\":\"7\"", (await Update("[{ \"key\": \"dc\", \"type\": \"number\", \"value\": 7 }]", null)).Settings);
            var same = await Update(null, "builtin:other");
            Assert.NotNull(same.Settings);
            Assert.Equal("addon:sync/fetch", same.Source);
            Assert.NotNull(same.SourceNetwork);
            var free = await Update("", "");
            Assert.Null(free.Settings);
            Assert.Null(free.Source);
            Assert.True(await MayReach(id, "https://evil.example.com/x"));
        }
    }
}
