using NordvikManager.Application.ActionTemplates;
using NordvikManager.Application.Commands.Actions;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Enums;
using NordvikManager.Enums;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Services.Implementations.HookArgs;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // The built-in action templates, each made into an action as the template browser does it
    // (its settings filled in) and run on the real engine. The fixture's dice all show 3.
    public partial class SanityAddonScenarioTests
    {
        private static ActionTemplateModel Template(string key) => BuiltInActionTemplates.All.Single(t => t.Key == key);

        // Makes an action from a template, with these settings changed; it's then "mine/<key>".
        private async Task<string> Make(string key, params (string Key, string Value)[] settings)
        {
            var template = Template(key);
            var filled = JArray.Parse(template.Settings ?? "[]");
            foreach (var (name, value) in settings)
                filled.Single(s => s["key"]!.ToString() == name)["value"] = value;

            using var scope = services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new AddActionCommand
            {
                GameId = gameId, Player = gm,
                Action = new ActionDto
                {
                    Name = key, Prefix = "mine", Description = "", IsEnabled = true, Content = template.Content,
                    Settings = filled.ToString(), Source = "builtin:" + key,
                },
            });
            return "mine/" + key;
        }

        // A token needs its card's token file; the orc gets one, and is a beast to pick from.
        private async Task OrcIsABeastWithAToken()
        {
            using (var scope = services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
                var card = db.Cards.Single(c => c.Id == orcCard);
                db.Properties.Add(Property("CardModel", orcCard, "token", "beast_token.json", p => p.Card = card));
                db.Resources.Add(new NordvikManager.Domain.Entities.Resources.ResourceModel
                {
                    Id = Guid.NewGuid(), GameId = gameId, PlayerId = gm.Id!.Value, Name = "beast_token.json", Key = "beast_token.json",
                    MimeType = MimeType.JSON, Data = System.Text.Encoding.UTF8.GetBytes("{\"size\": 1, \"object\": {\"type\": \"image\"}}"),
                });
                await db.SaveChangesAsync();
            }
            await RunSteps(SetTo(orcCard, "beast=1"));
        }

        private int ElementsOnTheMap()
        {
            using var scope = services.CreateScope();
            return scope.ServiceProvider.GetRequiredService<IDbContext>().Elements.Count(e => e.MapId == mapId);
        }

        // What a menu or button click passes along: where the player is looking.
        private object OnTheMap(object? more = null)
        {
            var args = JObject.FromObject(new { battleMapId, mapId });
            if (more != null) args.Merge(JObject.FromObject(more));
            return args;
        }

        public static IEnumerable<object[]> BuiltIns() => BuiltInActionTemplates.All.Select(t => new object[] { t.Key });

        [Theory]
        [MemberData(nameof(BuiltIns))]
        public void BuiltInTemplate_UsesOnlyStepsAndFieldsThereAre(string key)
        {
            var steps = StepDefinitionMetadata.Build(services.GetServices<IActionStepDefinition>()).ToDictionary(d => d.Value);
            void Check(JToken list)
            {
                foreach (var step in list)
                {
                    var type = step["Type"]!.ToString();
                    Assert.True(steps.ContainsKey(type), $"{key}: no step {type}");
                    foreach (var field in ((JObject)step["Data"]!).Properties().Where(p => p.Name != "Label"))
                    {
                        Assert.True(steps[type].Arguments.Any(a => a.Name == field.Name), $"{key}: {type} has no field {field.Name}");
                        if (field.Value is JArray inner)
                            Check(inner);
                    }
                }
            }

            Check(JArray.Parse(Template(key).Content));
            Assert.False(string.IsNullOrWhiteSpace(Template(key).Description));
        }

        // What a GM can click to start it can also be typed in chat or called by another action.
        [Theory]
        [MemberData(nameof(BuiltIns))]
        public void BuiltInTemplate_WithAMenuOrButton_HasAChatCommandAndManualToo(string key)
        {
            var starts = Template(key).Start.Split(',');
            if (!starts.Any(s => s is "mapMenu" or "tokenMenu" or "cardMenu" or "toolbar"))
                return;
            Assert.Contains("chatCommand", starts);
            Assert.Contains("manual", starts);
            Assert.False(string.IsNullOrWhiteSpace(Template(key).Command), $"{key} has no command");
        }

        [Theory]
        [InlineData("yes", "0")]     // 8 dice of 3 = 24, the goblin has 20
        [InlineData("half", "8")]
        [InlineData("no", "20")]
        public async Task AreaDamage_AsksTheGm(string answer, string hp)
        {
            gmAnswer = answer;
            pointAnswer = JObject.FromObject(new { x = 150, y = 125, mapId });
            await Run(await Make("area_damage"), gm, OnTheMap());

            NoErrors();
            Assert.Equal(hp, PropertyValue(goblinCard, "hp"));
            Assert.Equal("30", PropertyValue(orcCard, "hp"));
        }


        [Fact]
        public async Task AreaDamage_WithItsSettingsChanged_WithoutAsking()
        {
            gmAnswer = "no";
            pointAnswer = JObject.FromObject(new { x = 150, y = 125, mapId });
            await Run(await Make("area_damage", ("damageDice", "2d6"), ("askGm", "false"), ("radius", "2")), gm, OnTheMap());

            NoErrors();
            Assert.Equal("14", PropertyValue(goblinCard, "hp"));
            Assert.Equal("1", PropertyValue(rat, "bar1_value"));
            Assert.DoesNotContain(sent, s => s.Command.Command == "request_input");
        }

        // The goblin's centre is at 125,125 and the rat's at 175,125, a square apart; the dice show 3.
        [Fact]
        public async Task AreaDamage_Square_HitsWhatItCovers()
        {
            pointAnswer = JObject.FromObject(new { x = 150, y = 125, mapId });
            await Run(await Make("area_damage", ("shape", "square"), ("radius", "2"), ("damageDice", "1d6"), ("askGm", "false")), gm, OnTheMap());

            NoErrors();
            var asked = Assert.Single(sent, s => s.Command.Command == "request_point");
            Assert.Equal("rect", asked.Command.Data!["area"]!["shape"]!.ToString());
            Assert.Equal("17", PropertyValue(goblinCard, "hp"));
            Assert.Equal("4", PropertyValue(rat, "bar1_value"));
            Assert.Equal("30", PropertyValue(orcCard, "hp"));
        }

        // Right-clicked on the caster: the cone starts at it, and the caster isn't in it.
        [Fact]
        public async Task AreaDamage_Cone_StartsAtTheClickedToken()
        {
            pointAnswer = JObject.FromObject(new { x = 400, y = 125, mapId });
            await Run(await Make("area_damage", ("shape", "cone"), ("radius", "3"), ("damageDice", "1d6"), ("askGm", "false")),
                gm, OnTheMap(new { elementId = goblin }));

            NoErrors();
            Assert.DoesNotContain(sent, s => s.Command.Command == "request_targets");
            var asked = Assert.Single(sent, s => s.Command.Command == "request_point");
            Assert.Equal("cone", asked.Command.Data!["area"]!["shape"]!.ToString());
            Assert.Equal(goblin.ToString(), asked.Command.Data!["fromId"]!.ToString());
            Assert.Equal("20", PropertyValue(goblinCard, "hp"));
            Assert.Equal("4", PropertyValue(rat, "bar1_value"));
        }

        // Started without a token: the player picks the caster first.
        [Fact]
        public async Task AreaDamage_Line_AsksForTheCaster()
        {
            targetsAnswer = new JArray(goblin.ToString());
            pointAnswer = JObject.FromObject(new { x = 400, y = 125, mapId });
            await Run(await Make("area_damage", ("shape", "line"), ("damageDice", "1d6"), ("askGm", "false")), gm, OnTheMap());

            NoErrors();
            Assert.Contains(sent, s => s.Command.Command == "request_targets");
            Assert.Equal("line", Assert.Single(sent, s => s.Command.Command == "request_point").Command.Data!["area"]!["shape"]!.ToString());
            Assert.Equal("20", PropertyValue(goblinCard, "hp"));
            Assert.Equal("4", PropertyValue(rat, "bar1_value"));
            Assert.Equal("30", PropertyValue(orcCard, "hp"));
        }

        // A setting is the GM's: whoever starts the action can't pass another value.
        [Fact]
        public async Task Settings_WinOverWhatACallerPasses()
        {
            await Run(await Make("damage_everyone", ("damageDice", "1d6")), gm, OnTheMap(new { damageDice = "9d6" }));

            NoErrors();
            Assert.Equal("17", PropertyValue(goblinCard, "hp"));
            Assert.Equal("27", PropertyValue(orcCard, "hp"));
            Assert.Equal("4", PropertyValue(rat, "bar1_value"));
        }

        // Nothing checks who types a chat command, so the template browser puts this step first in
        // one made for GMs (FrontEnd ActionTemplates/templates.js, GM_ONLY).
        [Fact]
        public async Task GmOnlyChatCommand_StopsAPlayer()
        {
            var steps = JArray.Parse(Template("damage_everyone").Content);
            steps.Insert(0, JObject.FromObject(new
            {
                Type = "RequirePermission",
                Data = new { Label = "Only GMs", EntityId = "%gameId%", Permission = "Edit", StopIfDenied = true },
            }));
            using (var scope = services.CreateScope())
                await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new AddActionCommand
                {
                    GameId = gameId, Player = gm,
                    Action = new ActionDto
                    {
                        Name = "hazard", Prefix = "mine", Description = "", IsEnabled = true, Content = steps.ToString(),
                        Settings = Template("damage_everyone").Settings, Hook = Hook.ChatCommand, HookFilter = "hazard",
                        GenericPermission = Permission.Execute, // so only the step can refuse
                    },
                });

            await Run("mine/hazard", player, OnTheMap());
            Assert.Equal("20", PropertyValue(goblinCard, "hp"));

            await Run("mine/hazard", gm, OnTheMap());
            Assert.NotEqual("20", PropertyValue(goblinCard, "hp"));
        }

        [Fact]
        public async Task MarkTargets_SetsThePropertyOnEach()
        {
            targetsAnswer = new JArray(goblin.ToString(), rat.ToString());
            await Run(await Make("mark_targets", ("title", "Hunter's Mark"), ("markName", "marked")), gm, OnTheMap());

            NoErrors();
            Assert.Equal("true", PropertyValue(goblin, "marked"));
            Assert.Equal("true", PropertyValue(rat, "marked"));
            Assert.Null(PropertyValue(farOrc, "marked"));
            Assert.Contains(Chat(player), m => m.Contains("Hunter's Mark"));
        }

        [Fact]
        public async Task RandomCard_PlacesACopyOfAMarkedCard_OrSaysThereIsNone()
        {
            var action = await Make("random_card", ("poolProperty", "beast"));
            await Run(action, gm, OnTheMap(new { position = new { x = 10, y = 20 } }));
            NoErrors();
            Assert.Contains(Chat(gm), m => m.Contains("'beast'"));
            Assert.Empty(Chat(player));

            await OrcIsABeastWithAToken();
            var before = ElementsOnTheMap();
            await Run(action, gm, OnTheMap(new { position = new { x = 10, y = 20 } }));
            NoErrors();
            Assert.Equal(before + 1, ElementsOnTheMap());
            Assert.DoesNotContain(sent, s => s.Command.Command == "request_point");
            using var scope = services.CreateScope();
            var copy = scope.ServiceProvider.GetRequiredService<IDbContext>().Cards.Single(c => c.GameId == gameId && c.Name == "Orc" && c.Id != orcCard);
            Assert.Null(PropertyValue(copy.Id, "beast"));
        }

        // Typed in chat or called by another action, nothing was clicked: the player picks the place.
        [Fact]
        public async Task RandomCard_WithoutAClick_AsksWhereItGoes()
        {
            await OrcIsABeastWithAToken();
            pointAnswer = JObject.FromObject(new { x = 300, y = 200, mapId });
            var before = ElementsOnTheMap();
            await Run(await Make("random_card", ("poolProperty", "beast")), gm, OnTheMap());

            NoErrors();
            Assert.Contains(sent, s => s.Command.Command == "request_point");
            Assert.Equal(before + 1, ElementsOnTheMap());
        }

        [Theory]
        [InlineData("damage", "17")]
        [InlineData("heal", "23")]
        public async Task DamageOrHealToken_ChangesTheClickedToken(string effect, string hp)
        {
            await Run(await Make("damage_or_heal_token", ("effect", effect)), gm, OnTheMap(new { elementId = goblin }));

            NoErrors();
            Assert.Equal(hp, PropertyValue(goblinCard, "hp"));
            Assert.Equal("30", PropertyValue(orcCard, "hp"));
            Assert.DoesNotContain(sent, s => s.Command.Command == "request_targets");
        }

        [Fact]
        public async Task DamageOrHealToken_WithoutAClick_AsksForTheToken()
        {
            targetsAnswer = new JArray(goblin.ToString());
            await Run(await Make("damage_or_heal_token"), gm, OnTheMap());

            NoErrors();
            Assert.Equal("17", PropertyValue(goblinCard, "hp"));
            Assert.Equal("30", PropertyValue(orcCard, "hp"));
        }

        [Fact]
        public async Task RollInitiative_AddsEveryTokenOnce_HighestFirst()
        {
            await RunSteps(SetTo(orcCard, "initiative=4"));
            var action = await Make("roll_initiative");
            await Run(action, gm, OnTheMap());
            await Run(action, gm, OnTheMap());

            NoErrors();
            await RunSteps(
                new JObject { ["Type"] = "TurnOrder", ["Data"] = new JObject { ["Operation"] = "Get", ["Result"] = "order" } },
                new JObject { ["Type"] = "RunScript", ["Data"] = new JObject { ["Output"] = "", ["Script"] = "var e = vars.order.Entries; return { text: e.length + ' ' + e[0].Name + ' ' + e[0].Initiative };" } },
                SetTo(goblinCard, "order=%text%"));
            NoErrors();
            Assert.Equal("3 Far orc 7", PropertyValue(goblinCard, "order"));
        }

        private async Task<JArray> TurnOrderEntries()
        {
            await RunSteps(
                new JObject { ["Type"] = "TurnOrder", ["Data"] = new JObject { ["Operation"] = "Get", ["Result"] = "order" } },
                new JObject { ["Type"] = "RunScript", ["Data"] = new JObject { ["Output"] = "", ["Script"] = "return { text: JSON.stringify(vars.order.Entries.map(e => ({ name: e.Name, hidden: e.Hidden, current: e.Id === vars.order.CurrentEntryId }))) };" } },
                SetTo(goblinCard, "order=%text%"));
            NoErrors();
            return JArray.Parse(PropertyValue(goblinCard, "order")!);
        }

        [Fact]
        public async Task RollInitiative_HidesTokensPlayersCantSee_AndTheTopOneStarts()
        {
            using (var scope = services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
                db.Permissions.Add(new NordvikManager.Domain.Entities.Security.PermissionModel
                {
                    Id = Guid.NewGuid(), ModelID = rat, All = true, Permission = Permission.Read,
                });
                await db.SaveChangesAsync();
            }
            await RunSteps(SetTo(orcCard, "initiative=4")); // the last one added

            await Run(await Make("roll_initiative"), gm, OnTheMap());

            NoErrors();
            var order = await TurnOrderEntries();
            Assert.Equal(new[] { "Rat" }, order.Where(e => !(bool)e["hidden"]!).Select(e => (string?)e["name"]));
            Assert.Equal("Far orc", (string?)order[0]["name"]);
            Assert.True((bool)order[0]["current"]!);
        }

        // "20/20" isn't a number: that token is left out instead of stopping the damage to the rest.
        [Theory]
        [InlineData("damage_everyone", "4")]
        [InlineData("area_damage", "0")]
        public async Task Damage_LeavesOutATokenWhoseHpIsntANumber(string key, string ratHp)
        {
            gmAnswer = "yes";
            pointAnswer = JObject.FromObject(new { x = 150, y = 125, mapId });
            await RunSteps(SetTo(goblinCard, "hp=20/20"));

            await Run(await Make(key), gm, OnTheMap());

            NoErrors();
            Assert.Equal("20/20", PropertyValue(goblinCard, "hp"));
            Assert.Equal(ratHp, PropertyValue(rat, "bar1_value"));
        }

        [Fact]
        public async Task ChangeScene_DoesOnlyWhatIsFilledIn()
        {
            await Run(await Make("change_scene", ("message", "It's a \"dark\" cave, 100% wet")), gm, OnTheMap());

            NoErrors();
            Assert.Contains(Chat(player), m => m.Contains("dark") && m.Contains("100% wet"));
            Assert.Empty(lobby.ActivePlaylistPlaybacks);
        }

        [Fact]
        public async Task ChangeScene_ShowsTheMap_AndSwitchesTheMusic()
        {
            var music = await SeedMusic();
            using (var scope = services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
                db.Permissions.Add(new NordvikManager.Domain.Entities.Security.PermissionModel
                {
                    Id = Guid.NewGuid(), ModelID = battleMapId, PlayerID = lobby.SystemPlayer.Id!.Value, Permission = NordvikManager.Domain.Enums.Permission.All,
                });
                await db.SaveChangesAsync();
            }
            await RunSteps(Step("Playlist", new { Operation = "Play", PlaylistId = music["Tavern"].ToString() }));

            await RunSteps(Step("Map", new { Operation = "Create", Name = "Cellar", Output = "made" }), SetTo(goblinCard, "cellar=%made%"));
            var cellar = Guid.Parse(PropertyValue(goblinCard, "cellar")!);

            await Run(await Make("change_scene", ("sceneMap", cellar.ToString()), ("music", music["Battle"].ToString())), gm, OnTheMap());

            NoErrors();
            Assert.Equal(music["Battle"], Assert.Single(lobby.ActivePlaylistPlaybacks).Key);
            using var after = services.CreateScope();
            Assert.Equal(cellar, after.ServiceProvider.GetRequiredService<IDbContext>().BattleMaps.Single(b => b.Id == battleMapId).MapId);
        }

        [Theory]
        [InlineData("false", true)]
        [InlineData("true", false)]
        public async Task RandomTable_ShowsALine_ToEveryoneOrTheGm(string gmOnly, bool playersSeeIt)
        {
            await Run(await Make("random_table", ("lines", "one\n\n two \nthree\nfour"), ("gmOnly", gmOnly)), gm);

            NoErrors();
            Assert.Contains(Chat(gm), m => m.Contains("three"));
            Assert.Equal(playersSeeIt, Chat(player).Any(m => m.Contains("three")));
        }

        [Fact]
        public async Task PlaySound_PlaysTheChosenSound()
        {
            var sound = Guid.NewGuid();
            using (var scope = services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
                db.Resources.Add(new NordvikManager.Domain.Entities.Resources.ResourceModel
                {
                    Id = sound, GameId = gameId, PlayerId = gm.Id!.Value, Name = "horn.mp3", Key = "horn.mp3", Data = new byte[] { 1 },
                    MimeType = NordvikManager.Domain.Enums.MimeType.MP3,
                });
                await db.SaveChangesAsync();
            }

            await Run(await Make("play_sound", ("sound", sound.ToString())), gm);

            NoErrors();
            Assert.Contains(sent, s => s.To == player && s.Command.Data?.ToString().Contains(sound.ToString()) == true);
        }

        // Music: other music stops first, and using it again while it plays stops it.
        [Fact]
        public async Task PlaySound_Music_StopsOtherMusic_AndStopsWhenUsedAgain()
        {
            var music = await SeedMusic();
            await RunSteps(Step("Playlist", new { Operation = "Play", PlaylistId = music["Tavern"].ToString() }));
            var action = await Make("play_sound", ("what", "music"), ("music", music["Battle"].ToString()));

            await Run(action, gm);
            NoErrors();
            Assert.Equal(music["Battle"], Assert.Single(lobby.ActivePlaylistPlaybacks).Key);

            await Run(action, gm);
            NoErrors();
            Assert.Empty(lobby.ActivePlaylistPlaybacks);
        }

        [Fact]
        public async Task PlaySound_Music_CanPlayWithOtherMusic()
        {
            var music = await SeedMusic();
            await RunSteps(Step("Playlist", new { Operation = "Play", PlaylistId = music["Tavern"].ToString() }));
            await Run(await Make("play_sound", ("what", "music"), ("music", music["Battle"].ToString()), ("stopOther", "false")), gm);

            NoErrors();
            Assert.Equal(2, lobby.ActivePlaylistPlaybacks.Count);
        }

        [Fact]
        public async Task PlaySound_WithNothingPicked_SaysSo()
        {
            await Run(await Make("play_sound", ("what", "music")), gm);

            Assert.Contains(lobby.EventLog.GetEntries(), e => e.Message.Contains("Pick the sound or the music"));
            Assert.Empty(lobby.ActivePlaylistPlaybacks);
        }

        [Fact]
        public async Task WelcomeMessage_IsWhisperedToWhoLoaded()
        {
            var action = Template("welcome_message");
            await Make("welcome_message", ("message", "Mind the gap."));

            using (var scope = services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
                db.Actions.Single(a => a.Name == "welcome_message").Hook = action.Hook;
                await db.SaveChangesAsync();
            }
            await lobby.ActionProcessingService.CallHookAsync(Hook.Load, new PlayerHookArgs { Player = player });

            NoErrors();
            Assert.Contains(Chat(player), m => m.Contains("Welcome, Wizard!") && m.Contains("Mind the gap."));
            Assert.DoesNotContain(Chat(gm), m => m.Contains("Mind the gap."));
        }

        // In the fixture no player may see a token; these become visible to everyone.
        private async Task PlayersSee(params Guid[] tokens)
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            foreach (var token in tokens)
                db.Permissions.Add(new NordvikManager.Domain.Entities.Security.PermissionModel { Id = Guid.NewGuid(), ModelID = token, All = true, Permission = Permission.Read });
            await db.SaveChangesAsync();
        }

        // A welcome made from the template, hooked to Load; each Load as if that player's game loaded.
        private async Task<Func<PlayerDTO, Task>> Welcome(params (string Key, string Value)[] settings)
        {
            await Make("welcome_message", settings.Append(("message", "Mind the gap.")).ToArray());
            using (var scope = services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
                db.Actions.Single(a => a.Name == "welcome_message").Hook = Template("welcome_message").Hook;
                await db.SaveChangesAsync();
            }
            return who => lobby.ActionProcessingService.CallHookAsync(Hook.Load, new PlayerHookArgs { Player = who });
        }

        [Fact]
        public async Task WelcomeMessage_NotAgainAtAReload_NorToTheGm()
        {
            var load = await Welcome();
            await load(player);
            await load(player);
            await load(gm);

            NoErrors();
            Assert.Single(Chat(player), m => m.Contains("Mind the gap."));
            Assert.DoesNotContain(Chat(gm), m => m.Contains("Mind the gap."));
        }

        [Fact]
        public async Task WelcomeMessage_EveryTime_AndToGms_WhenSetSo()
        {
            var load = await Welcome(("againAfter", "0"), ("greetGms", "true"));
            await load(player);
            await load(player);
            await load(gm);

            NoErrors();
            Assert.Equal(2, Chat(player).Count(m => m.Contains("Mind the gap.")));
            Assert.Contains(Chat(gm), m => m.Contains("Welcome, GM!"));
        }

        // The dice show 3: 2d6 is 6, half of it 3. The orc's card and the rat itself are monsters.
        [Fact]
        public async Task DamageEveryone_OneRoll_OnlyMonsters_HalfWhenTheGmSaysSo()
        {
            gmAnswer = "half";
            await RunSteps(SetTo(orcCard, "monster=1"), SetTo(rat, "monster=1"));
            await PlayersSee(goblin, rat, farOrc);
            await Run(await Make("damage_everyone", ("damageDice", "2d6"), ("rollOnce", "true"), ("onlyWith", "monster"), ("askGm", "true")),
                gm, OnTheMap());

            NoErrors();
            Assert.Equal("20", PropertyValue(goblinCard, "hp"));
            Assert.Equal("27", PropertyValue(orcCard, "hp"));
            Assert.Equal("4", PropertyValue(rat, "bar1_value"));
            Assert.Contains(sent, s => s.Command.Command == "request_input" && s.Command.Data!.ToString().Contains("Far orc 6"));
            Assert.Contains(Chat(player), m => m.Contains("Far orc −3") && m.Contains("Rat −3") && !m.Contains("Goblin"));
        }

        // The goblin is hidden from players: only the GM reads about it.
        [Fact]
        public async Task DamageEveryone_SaysInTheChatWhoWasHurt()
        {
            await PlayersSee(rat, farOrc);
            await Run(await Make("damage_everyone"), gm, OnTheMap());

            NoErrors();
            Assert.Contains(Chat(player), m => m.Contains("Rat −3") && m.Contains("Far orc −3"));
            Assert.DoesNotContain(Chat(player), m => m.Contains("Goblin"));
            Assert.Contains(Chat(gm), m => m.Contains("(hidden)") && m.Contains("Goblin −3"));
        }

        // Right-clicked with the rat selected too: both take the one roll.
        [Fact]
        public async Task DamageOrHealToken_EverySelectedToken()
        {
            await PlayersSee(goblin, rat);
            await Run(await Make("damage_or_heal_token"), gm, OnTheMap(new { elementId = goblin, elementIds = new[] { goblin, rat } }));

            NoErrors();
            Assert.Equal("17", PropertyValue(goblinCard, "hp"));
            Assert.Equal("4", PropertyValue(rat, "bar1_value"));
            Assert.Contains(Chat(player), m => m.Contains("Goblin −3, Rat −3"));
        }

        [Fact]
        public async Task DamageOrHealToken_HealingStopsAtTheMaximum()
        {
            await RunSteps(SetTo(goblinCard, "hp_max=22"), SetTo(rat, "bar1_max=8"));
            await Run(await Make("damage_or_heal_token", ("effect", "heal")), gm, OnTheMap(new { elementIds = new[] { goblin, rat } }));

            NoErrors();
            Assert.Equal("22", PropertyValue(goblinCard, "hp"));
            Assert.Equal("8", PropertyValue(rat, "bar1_value"));
        }

        [Fact]
        public async Task MarkTargets_PickedAgain_TakesItOff()
        {
            targetsAnswer = new JArray(goblin.ToString());
            var action = await Make("mark_targets", ("title", "Bless"));
            await Run(action, gm, OnTheMap());
            targetsAnswer = new JArray(goblin.ToString(), rat.ToString());
            await Run(action, gm, OnTheMap());

            NoErrors();
            Assert.Null(PropertyValue(goblin, "blessed"));
            Assert.Equal("true", PropertyValue(rat, "blessed"));
            Assert.Contains(Chat(player), m => m.Contains("Bless on Rat") && m.Contains("Bless ends on Goblin"));
        }

        [Fact]
        public async Task RollInitiative_ShowsTheRolls_AndCanLeaveOutTokensWithoutACard()
        {
            await RunSteps(SetTo(orcCard, "initiative=4"));
            await PlayersSee(goblin);
            await Run(await Make("roll_initiative", ("onlyWithCard", "true")), gm, OnTheMap());

            NoErrors();
            Assert.Equal(new[] { "Far orc", "Goblin" }, (await TurnOrderEntries()).Select(e => (string?)e["name"]));
            Assert.Contains(Chat(player), m => m.Contains("Goblin 3") && !m.Contains("Far orc"));
            Assert.Contains(Chat(gm), m => m.Contains("Initiative (hidden)") && m.Contains("Far orc 7"));
        }

        // The dice show 3: of weights 1, 2 and 1, the third of four is the second line.
        [Fact]
        public async Task RandomTable_ALineCanBeLikelier_AndSaysWhoRolled()
        {
            await Run(await Make("random_table", ("lines", "1: first\n2: second\nthird")), gm, OnTheMap());

            NoErrors();
            Assert.Contains(Chat(player), m => m.Contains("GM: Rumours") && m.Contains("second"));
        }
    }
}
