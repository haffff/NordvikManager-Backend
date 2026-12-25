using System.Text;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Moq;
using NordvikManager.Application.Commands.Card.PropertyPacks;
using NordvikManager.Application.Commands.TreeEntry.EnsureFolderPath;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Entities;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Entities.Resources;
using NordvikManager.Domain.Entities.Security;
using NordvikManager.Domain.Enums;

namespace NordvikManager.Application.UnitTests.Commands.Card
{
    // Property packs: cards as names and values for one template, made from cards and into cards.
    public class PropertyPackTests : SqliteHandlerTestBase
    {
        private readonly Guid _gameId = Guid.NewGuid();
        private readonly Guid _systemId = Guid.NewGuid();
        private readonly Guid _masterId = Guid.NewGuid();
        private readonly Guid _templateId = Guid.NewGuid();
        private readonly Guid _page = Guid.NewGuid();
        private readonly Mock<IMediator> _mediator = new();

        public PropertyPackTests()
        {
            _mediator.Setup(m => m.Send(It.IsAny<EnsureFolderPathCommand>(), It.IsAny<CancellationToken>()))
                .Returns<EnsureFolderPathCommand, CancellationToken>((c, t) => new EnsureFolderPathCommandHandler(Db, Mapper).Handle(c, t));
            using var db = SeedContext();
            db.Games.Add(new GameModel { Id = _gameId, Name = "Game", SystemPlayerId = _systemId, MasterId = _masterId, Players = new List<PlayerModel> { new PlayerModel { Id = PlayerId, Name = "GM" } } });
            db.Permissions.Add(new PermissionModel { ModelID = _gameId, PlayerID = PlayerId, Permission = Permission.All });
            db.SaveChanges();
            Template(_templateId, "dnd5e_character", ("hp", "10"), ("speed", "30"), ("drop_token_size", "1"));
        }

        private void Template(Guid id, string? key, params (string, string?)[] properties) =>
            Card(id, key ?? "Keyless", c => { c.IsTemplate = true; c.Key = key; c.MainResource = _page; }, properties.Append(("template_id", id.ToString())).ToArray());

        private Guid Card(Guid id, string name, Action<CardModel>? change, params (string Name, string? Value)[] properties)
        {
            using var db = SeedContext();
            var card = new CardModel { Id = id, Name = name, GameId = _gameId, Properties = new List<PropertyModel>() };
            change?.Invoke(card);
            db.Cards.Add(card);
            foreach (var (property, value) in properties)
                card.Properties.Add(new PropertyModel { Id = Guid.NewGuid(), Name = property, Value = value, ParentID = id, Card = card, EntityName = "CardModel" });
            db.SaveChanges();
            return id;
        }

        private Guid Goblin(string name, params (string, string?)[] properties) =>
            Card(Guid.NewGuid(), name, null, properties.Concat(new (string, string?)[] { ("template_id", _templateId.ToString()), ("template_key", "dnd5e_character") }).ToArray());

        private static PropertyPack Pack(params (string Name, string Hp)[] entries) => new("dnd5e_character",
            entries.Select(e => new PropertyPackEntry(e.Name, new Dictionary<string, string> { ["hp"] = e.Hp, ["trait"] = "Nimble" })).ToList());

        private Task<AddPropertyPackResult> Add(PropertyPack pack, string folder = "Goblins", Guid? player = null) =>
            new AddPropertyPackCommandHandler(Db, Mapper, _mediator.Object).Handle(
                new AddPropertyPackCommand { GameId = _gameId, Player = new PlayerDTO { Id = player ?? PlayerId }, Pack = pack, FolderName = folder }, default);

        private Task<MakePropertyPackResult> Make(params Guid[] cards) =>
            new MakePropertyPackCommandHandler(Db, Mapper).Handle(
                new MakePropertyPackCommand { GameId = _gameId, Player = new PlayerDTO { Id = PlayerId }, CardIds = cards }, default);

        [Fact]
        public async Task Add_MakesCardsLikeTheTemplates_WithThePacksValues()
        {
            var result = await Add(Pack(("Goblin", "7"), ("Boss", "21")));

            using var db = SeedContext();
            var card = db.Cards.Include(c => c.Properties).Single(c => c.Name == "Goblin");
            Assert.Equal(result.Cards[0].Id, card.Id);
            Assert.Equal((_page, false, null, true), (card.MainResource, card.IsTemplate, card.Key, card.FirstOpen));
            Assert.Equal(
                new[] { "drop_token_size=1", "hp=7", "speed=30", $"template_id={_templateId}", "template_key=dnd5e_character", "trait=Nimble" },
                card.Properties.Select(p => $"{p.Name}={p.Value}").OrderBy(x => x, StringComparer.Ordinal));
            Assert.All(card.Properties, p => Assert.Equal(card.Id, p.ParentID));
            // Private, as any new card: its maker, the system and the game's owner; no row for everyone.
            var rights = db.Permissions.Where(p => p.ModelID == card.Id).ToList();
            Assert.Equal(new[] { PlayerId, _systemId, _masterId }.Order(), rights.Select(p => p.PlayerID).Order());
            Assert.All(rights, p => Assert.Equal((false, Permission.All), (p.All, p.Permission)));
        }

        [Fact]
        public async Task Add_PutsThemInOrderInAFolder_AndAfterWhatIsThereTheNextTime()
        {
            var first = await Add(Pack(("C", "1"), ("A", "1"), ("B", "1")), "Goblins / big");

            Assert.Equal("Goblins   big", first.FolderName);
            using var db = SeedContext();
            var folder = db.TreeEntries.Single(e => e.IsFolder);
            Assert.Equal("CardModel", folder.EntryType);
            var entries = db.TreeEntries.Include(e => e.Next).Where(e => e.Parent!.Id == folder.Id).ToList();
            var order = new List<string>();
            for (var e = entries.Single(x => x.Head == true); e != null; e = e.Next)
                order.Add(e.Name);
            Assert.Equal(new[] { "C", "A", "B" }, order);

            var second = await Add(Pack(("D", "1")), "Goblins / big");
            Assert.Empty(second.NewFolders);
            Assert.True(db.TreeEntries.Single(e => e.Name == "D").NewItem);
            Assert.Equal(1, db.TreeEntries.Count(e => e.IsFolder));
        }

        [Fact]
        public async Task Add_WithoutTheTemplate_SaysWhichOne_AndAddsNothing()
        {
            var e = await Assert.ThrowsAsync<WrongArgumentsException>(() => Add(Pack(("Goblin", "7")) with { Template = "pf2_npc" }));

            Assert.Contains("\"pf2_npc\"", e.Message);
            Assert.Equal((1, 0), (Db.Cards.Count(), Db.TreeEntries.Count()));
        }

        [Fact]
        public async Task Add_NeedsEditOnTheGame()
        {
            await Assert.ThrowsAsync<PermissionException>(() => Add(Pack(("Goblin", "7")), player: Guid.NewGuid()));
        }

        [Fact]
        public async Task Add_OfTheMostEntries_TakesFewCommands()
        {
            Commands.Reset();
            await Add(Pack(Enumerable.Range(0, PropertyPack.MaxEntries).Select(i => ($"G{i}", "1")).ToArray()));

            Assert.Equal(PropertyPack.MaxEntries + 1, Db.Cards.Count());
            Assert.True(Commands.Texts.Count(t => t.StartsWith("SELECT")) < 20, "it doesn't look things up per card");
        }

        [Fact]
        public async Task Make_KeepsWhatDiffersFromTheTemplate_InTheGivenOrder()
        {
            var picture = Guid.NewGuid();
            using (var db = SeedContext())
            {
                db.Resources.Add(new ResourceModel { Id = picture, Name = "p", GameId = _gameId, PlayerId = PlayerId });
                db.SaveChanges();
            }
            var elsewhere = Guid.NewGuid().ToString();
            var a = Goblin("A", ("hp", "7"), ("speed", "30"), ("portrait", picture.ToString()), ("row", elsewhere), ("player_owner", PlayerId.ToString()));
            var b = Goblin("B", ("hp", "10"), ("notes", null));

            var made = await Make(b, a);

            Assert.Equal(new[] { "B", "A" }, made.Pack.Entries.Select(e => e.Name));
            Assert.Equal(new Dictionary<string, string> { ["notes"] = "" }, made.Pack.Entries[0].Properties);
            Assert.Equal(new Dictionary<string, string> { ["hp"] = "7", ["row"] = elsewhere }, made.Pack.Entries[1].Properties);
            Assert.Equal(new[] { "portrait" }, made.LeftOut);
        }

        [Fact]
        public async Task Make_NeverIncludesASecretValue()
        {
            var id = Goblin("A", ("token", "secret-1"));
            using (var db = SeedContext())
            {
                db.Properties.Single(p => p.Name == "token").IsProtected = true;
                db.SaveChanges();
            }

            var made = await Make(id);

            Assert.DoesNotContain("secret-1", made.Pack.Write());
            Assert.Equal(new[] { "token" }, made.LeftOut);
        }

        [Fact]
        public async Task Make_LeavesOutACopy_OfTheTemplatesSecret()
        {
            var id = Goblin("A", ("api_key", "old-secret"), ("hp", "7"));
            using (var db = SeedContext())
            {
                db.Properties.Add(new PropertyModel { Id = Guid.NewGuid(), Name = "api_key", Value = "new-secret", IsProtected = true, ParentID = _templateId, Card = db.Cards.Single(c => c.Id == _templateId), EntityName = "CardModel" });
                db.SaveChanges();
            }

            var made = await Make(id);

            Assert.Equal(new[] { "hp" }, made.Pack.Entries[0].Properties.Keys);
            Assert.Equal(new[] { "api_key" }, made.LeftOut);
        }

        [Fact]
        public async Task Make_Refuses_WhatCannotBeAPack()
        {
            var keyless = Guid.NewGuid();
            Template(keyless, null);
            var other = Card(Guid.NewGuid(), "Sword", null, ("template_id", keyless.ToString()));
            var blank = Card(Guid.NewGuid(), "Blank", null);
            async Task<string> Why(params Guid[] ids) => (await Assert.ThrowsAsync<WrongArgumentsException>(() => Make(ids))).Message;

            Assert.Contains("no cards", await Why());
            Assert.Contains("\"Blank\" wasn't made from a template", await Why(blank));
            Assert.Contains("one template", await Why(Goblin("A"), other));
            Assert.Contains("no key", await Why(other));
            Assert.Contains("aren't in this game", await Why(Guid.NewGuid()));
            Assert.Contains("MB", await Why(Goblin("Big", ("notes", new string('x', PropertyPack.MaxBytes)))));
        }

        [Fact]
        public async Task WhatIsMade_CanBeReadAndAdded()
        {
            var made = await Make(Goblin("Gobelin « Żółw » \"x\"", ("hp", "7"), ("born", "2024-01-02T03:04:05Z")));

            var read = PropertyPack.Read(Encoding.UTF8.GetBytes(made.Pack.Write()));

            Assert.Equal(made.Pack.Entries[0].Name, read.Entries[0].Name);
            Assert.Equal(made.Pack.Entries[0].Properties, read.Entries[0].Properties);
            Assert.Single((await Add(read)).Cards);
        }

        [Theory]
        [InlineData("[]")]
        [InlineData("{")]
        [InlineData("""{"format":"nordvik-entity","version":1,"template":"t","entries":[{"name":"a","properties":{}}]}""")]
        [InlineData("""{"format":"nordvik-property-pack","version":2,"template":"t","entries":[{"name":"a","properties":{}}]}""")]
        [InlineData("""{"format":"nordvik-property-pack","version":1,"entries":[{"name":"a","properties":{}}]}""")]
        [InlineData("""{"format":"nordvik-property-pack","version":1,"template":"t","entries":[]}""")]
        [InlineData("""{"format":"nordvik-property-pack","version":1,"template":"t","mainResource":"x","entries":[{"name":"a","properties":{}}]}""")]
        [InlineData("""{"format":"nordvik-property-pack","version":1,"template":"t","entries":[{"name":"a","properties":{},"permissions":[]}]}""")]
        [InlineData("""{"format":"nordvik-property-pack","version":1,"template":"t","entries":[{"name":"a","properties":{"hp":7}}]}""")]
        [InlineData("""{"format":"nordvik-property-pack","version":1,"template":"t","entries":[{"name":"a","properties":{"Template_Id ":"x"}}]}""")]
        [InlineData("""{"format":"nordvik-property-pack","version":1,"template":"t","entries":[{"name":" ","properties":{}}]}""")]
        [InlineData("""{"format":"nordvik-property-pack","version":1,"template":"t","entries":[{"name":"a","properties":{"hp":"\ud800"}}]}""")]
        [InlineData("""{"format":"nordvik-property-pack","version":1,"template":"t","entries":[{"name":"a","properties":{"\ud800":"7"}}]}""")]
        [InlineData("""{"format":"nordvik-property-pack","version":1,"template":"\ud800","entries":[{"name":"a","properties":{}}]}""")]
        public void Read_Refuses_AnythingButNamesAndTexts(string json)
        {
            Assert.Throws<WrongArgumentsException>(() => PropertyPack.Read(Encoding.UTF8.GetBytes(json)));
        }
    }
}
