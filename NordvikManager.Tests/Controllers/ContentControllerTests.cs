using NordvikManager.Application.Commands.Security.GetEffectivePermissions;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Card.PropertyPacks;
using NordvikManager.Application.Commands.Game.Player.GetPlayer;
using NordvikManager.Application.Commands.Resources.CreateResource;
using NordvikManager.Application.Commands.Resources.FetchLinkedFile;
using NordvikManager.Application.Commands.Resources.FindContentResources;
using NordvikManager.Application.Commands.Security.CheckPermissions;
using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Controllers;
using NordvikManager.Controllers.Requests;
using NordvikManager.Domain.Entities.Auth;
using NordvikManager.Domain.Enums;
using NordvikManager.Services;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebRTC;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.Controllers
{
    // Images shared on Central, browsed and added to a game by whoever runs it.
    public class ContentControllerTests
    {
        private static readonly byte[] File = { 1, 2, 3, 4 };

        private readonly Mock<IMediator> _mediator = new();
        private readonly Mock<ICentralServerService> _central = new();
        private readonly Mock<ILobbyService> _lobbies = new();
        private readonly Guid _gameId = Guid.NewGuid();
        private readonly PlayerDTO _player = new() { Id = Guid.NewGuid(), Name = "GM", IsOwner = true };
        private readonly Dictionary<string, Guid> _inGame = new();
        private readonly CentralContentItem _item = new()
        {
            Id = Guid.NewGuid(), Type = "map", Title = "Old mill", Licence = "cc-by-4.0", Author = "Ann", SourceUrl = "https://example.com/mill",
            Format = "webp", Size = File.Length, Sha256 = Convert.ToHexString(SHA256.HashData(File)).ToLowerInvariant(),
            Owner = new CentralContentOwner { Name = "Uploader" },
        };
        private CreateResourceCommand? _created;

        public ContentControllerTests()
        {
            _mediator.Setup(m => m.Send(It.IsAny<GetPlayerCommand>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new GetPlayerCommandResponse { Player = _player });
            _mediator.Setup(m => m.Send(It.IsAny<FindContentResourcesCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(_inGame);
            _mediator.Setup(m => m.Send(It.IsAny<CreateResourceCommand>(), It.IsAny<CancellationToken>()))
                .Callback<IRequest<(CommandResponse, Guid?)>, CancellationToken>((c, _) => _created = (CreateResourceCommand)c)
                .ReturnsAsync((CommandResponse.Ok, Guid.NewGuid()));
            _central.Setup(c => c.GetContentItemAsync(It.IsAny<string>(), _item.Id)).ReturnsAsync(_item);
            _central.Setup(c => c.GetContentFileAsync(It.IsAny<string>(), _item.Id, It.IsAny<long>())).ReturnsAsync(File);
            _central.Setup(c => c.GetContentPageAsync(It.IsAny<string>(), It.IsAny<CentralContentQuery>()))
                .ReturnsAsync(new CentralContentPage { Data = { _item, new CentralContentItem { Id = Guid.NewGuid() } }, Total = 2 });
        }

        private static string Token()
        {
            var key = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(new byte[32]);
            return new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(
                expires: DateTime.UtcNow.AddMinutes(15),
                signingCredentials: new Microsoft.IdentityModel.Tokens.SigningCredentials(key, Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256)));
        }

        private ContentController Controller(bool centralLogin = true)
        {
            var http = new DefaultHttpContext();
            http.Items["User"] = new User { Id = "user-id", UserName = "gm" };
            if (centralLogin)
                http.Request.Headers.Cookie = $"CentralToken={Token()}";
            return new ContentController(_mediator.Object, _lobbies.Object, _central.Object) { ControllerContext = new ControllerContext { HttpContext = http } };
        }

        private Task<IActionResult> Add(bool centralLogin = true) => Controller(centralLogin).Add(_gameId, new AddContentRequest { Id = _item.Id });

        private static (int Status, JObject Body) Read(IActionResult result)
        {
            var answer = Assert.IsAssignableFrom<ObjectResult>(result);
            return (answer.StatusCode ?? 200, JObject.FromObject(answer.Value!));
        }

        private void AssertRefused(IActionResult result, int status, string code)
        {
            var (actual, body) = Read(result);
            Assert.Equal((status, code), (actual, (string?)body["code"]));
            Assert.False(string.IsNullOrEmpty((string?)body["error"]));
            Assert.Null(_created);
        }

        [Fact]
        public async Task Add_SavesTheFileWithItsCredits_WithinTheUploadLimits()
        {
            var folder = Guid.NewGuid();

            var (status, body) = Read(await Controller().Add(_gameId, new AddContentRequest { Id = _item.Id, ParentFolder = folder }));

            Assert.Equal(200, status);
            Assert.False((bool)body["alreadyAdded"]!);
            Assert.Equal(("Old mill", "image/webp", folder), (_created!.Name, _created.MimeType, _created.ParentFolder));
            Assert.Equal(File, _created.Data);
            Assert.False(_created.SkipQuota);
            Assert.Equal(("Ann", "cc-by-4.0", "https://example.com/mill", _item.Id.ToString()),
                (_created.Credits!.Author, _created.Credits.Licence, _created.Credits.SourceUrl, _created.Credits.CentralContentId));
        }

        // Open windows add the row from this, credits included, without loading the list again.
        [Fact]
        public async Task Add_TellsConnectedGms_WithTheCredits()
        {
            var lobby = TestLobby.Create(mediator: _mediator.Object);
            var sent = new List<WebSocketCommand>();
            var connection = new Mock<IPlayerConnection>();
            connection.Setup(c => c.SendMessageToPlayer(It.IsAny<object>())).Callback<object>(m => { if (m is WebSocketCommand c) sent.Add(c); }).ReturnsAsync(true);
            lobby.ConnectedPlayers[_player] = new List<IPlayerConnection> { connection.Object };
            _lobbies.Setup(l => l.GetLobby(_gameId)).Returns(lobby);

            var (_, body) = Read(await Add());

            var data = Assert.Single(sent, c => c.Command == "resource_add").Data;
            Assert.Equal(((string?)body["id"], "Ann", "cc-by-4.0", _item.Id.ToString()),
                ((string?)data["id"], (string?)data["author"], (string?)data["licence"], (string?)data["centralContentId"]));
        }

        [Theory]
        [InlineData("own-free-use", "Uploader")] // their own work: they are its author
        [InlineData("cc0", null)] // someone else's, whose name wasn't given
        public async Task Add_CreditsTheUploader_OnlyForTheirOwnWork(string licence, string? author)
        {
            _item.Author = null;
            _item.Licence = licence;

            await Add();

            Assert.Equal(author, _created!.Credits!.Author);
        }

        [Fact]
        public async Task Add_ReturnsTheMaterial_WhenItIsInTheGameAlready()
        {
            var existing = _inGame[_item.Id.ToString()] = Guid.NewGuid();

            var (_, body) = Read(await Add());

            Assert.Equal((existing, true), ((Guid)body["id"]!, (bool)body["alreadyAdded"]!));
            Assert.Null(_created);
            _central.Verify(c => c.GetContentFileAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<long>()), Times.Never);
        }

        [Theory]
        [InlineData(new byte[] { 1, 2, 3, 5 })]
        [InlineData(new byte[] { 1, 2, 3 })]
        public async Task Add_Refuses_WhenTheFileIsNotTheOneDescribed(byte[] arrived)
        {
            _central.Setup(c => c.GetContentFileAsync(It.IsAny<string>(), _item.Id, It.IsAny<long>())).ReturnsAsync(arrived);

            AssertRefused(await Add(), 502, "changed");
        }

        [Fact]
        public async Task Add_Refuses_WhenTheItemHasNoHash()
        {
            _item.Sha256 = null;

            AssertRefused(await Add(), 502, "changed");
        }

        [Fact]
        public async Task Add_Refuses_BeforeDownloading_WhenTooBigOrOfAnUnknownKind()
        {
            _item.Size = 101L * 1024 * 1024;
            AssertRefused(await Add(), 413, "too_big");

            _item.Format = "svg";
            AssertRefused(await Add(), 422, "unknown_format");

            _central.Verify(c => c.GetContentFileAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<long>()), Times.Never);
        }

        [Fact]
        public async Task Add_LetsTheUploadLimitAnswer()
        {
            _mediator.Setup(m => m.Send(It.IsAny<CreateResourceCommand>(), It.IsAny<CancellationToken>())).ThrowsAsync(new UploadLimitException("Full."));

            await Assert.ThrowsAsync<UploadLimitException>(() => Add()); // 413, by ApiExceptions
        }

        // ── files that stay on their owner's host ──

        private void Linked(byte[]? arrives)
        {
            _item.Link = new CentralContentLink { Url = "https://example.com/mill.webp" };
            _mediator.Setup(m => m.Send(It.Is<FetchLinkedFileCommand>(c => c.Url == _item.Link.Url), It.IsAny<CancellationToken>())).ReturnsAsync(arrives);
        }

        [Fact]
        public async Task Add_TakesALinkedFileFromItsHost_NotThroughCentral()
        {
            Linked(File);

            Assert.Equal(200, Read(await Add()).Status);

            Assert.Equal(File, _created!.Data);
            _central.Verify(c => c.GetContentFileAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<long>()), Times.Never);
        }

        [Theory]
        [InlineData(null)] // not reachable from here
        [InlineData(new byte[] { 9, 9, 9, 9 })] // another file
        public async Task Add_AsksCentral_WhenTheHostDoesNotGiveTheFile(byte[]? arrives)
        {
            Linked(arrives);

            await Add();

            Assert.Equal(File, _created!.Data);
        }

        [Fact]
        public async Task Add_NeverTakesASwappedFile()
        {
            Linked(new byte[] { 9, 9, 9, 9 });
            _central.Setup(c => c.GetContentFileAsync(It.IsAny<string>(), _item.Id, It.IsAny<long>()))
                .ThrowsAsync(new CentralContentException(410, "Not the one that was shared.", "link_changed"));

            AssertRefused(await Add(), 410, "link_changed");
        }

        // ── property packs ──

        private const string Json = "{\"format\":\"nordvik-property-pack\",\"version\":1,\"template\":\"dnd5e_character\",\"entries\":[{\"name\":\"Goblin\",\"properties\":{\"HP\":\"7\"}}]}";

        private void SharedPack(string json = Json)
        {
            var file = Encoding.UTF8.GetBytes(json);
            (_item.Type, _item.Format, _item.Size, _item.Sha256, _item.Title) = ("property_pack", "json", file.Length, Convert.ToHexString(SHA256.HashData(file)), "Goblins");
            _central.Setup(c => c.GetContentFileAsync(It.IsAny<string>(), _item.Id, It.IsAny<long>())).ReturnsAsync(file);
        }

        [Fact]
        public async Task Add_MakesCardsOfAPack_AndTellsWhoIsConnected()
        {
            SharedPack();
            var card = Guid.NewGuid();
            _mediator.Setup(m => m.Send(It.Is<AddPropertyPackCommand>(c => c.GameId == _gameId && c.Player == _player && c.FolderName == "Goblins" && c.Pack.Entries[0].Properties["HP"] == "7"), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new AddPropertyPackResult(new[] { new CardDto { Id = card, Name = "Goblin" } }, "Goblins", new List<TreeEntryDto>()));
            // Only who may read the card hears of it.
            _mediator.Setup(m => m.Send(It.Is<GetEffectivePermissionsCommand>(c => c.EntityId == card), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<Guid, Permission> { [_player.Id!.Value] = Permission.All });
            var lobby = TestLobby.Create(mediator: _mediator.Object);
            var sent = new List<WebSocketCommand>();
            var connection = new Mock<IPlayerConnection>();
            connection.Setup(c => c.SendMessageToPlayer(It.IsAny<object>())).Callback<object>(m => { if (m is WebSocketCommand c) sent.Add(c); }).ReturnsAsync(true);
            lobby.ConnectedPlayers[_player] = new List<IPlayerConnection> { connection.Object };
            _lobbies.Setup(l => l.GetLobby(_gameId)).Returns(lobby);

            var (status, body) = Read(await Add());

            Assert.Equal((200, 1, "Goblins"), (status, (int)body["cards"]!, (string?)body["folder"]));
            Assert.Null(_created);
            Assert.Equal(card.ToString(), (string?)Assert.Single(sent, c => c.Command == "card_add").Data["id"]);
            Assert.Contains(sent, c => c.Command == "tree_add");
        }

        [Fact]
        public async Task APack_WithAnythingElseInIt_IsRefused()
        {
            SharedPack(Json.Replace("\"version\"", "\"mainResource\":\"x\",\"version\""));

            var (status, body) = Read(await Add());

            Assert.Equal(400, status);
            Assert.Contains("mainResource", (string?)body["error"]);
            _mediator.Verify(m => m.Send(It.IsAny<AddPropertyPackCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Pack_ShowsWhatIsInIt_AndTheGamesTemplate()
        {
            SharedPack();
            _mediator.Setup(m => m.Send(It.Is<FindTemplateNameCommand>(c => c.Key == "dnd5e_character"), It.IsAny<CancellationToken>())).ReturnsAsync("Character");

            var (_, body) = Read(await Call("Pack"));

            Assert.Equal(("dnd5e_character", "Character"), ((string?)body["template"], (string?)body["templateName"]));
            Assert.Equal(("Goblin", "HP", "7"), ((string?)body["entries"]![0]!["name"], (string?)body["entries"]![0]!["properties"]![0]!["name"], (string?)body["entries"]![0]!["properties"]![0]!["value"]));
        }

        [Fact]
        public async Task MakePack_NeedsNoCentralLogin_ButTheGm()
        {
            var card = Guid.NewGuid();
            _mediator.Setup(m => m.Send(It.Is<MakePropertyPackCommand>(c => c.CardIds.Count == 1 && c.CardIds[0] == card), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new MakePropertyPackResult(PropertyPack.Read(Encoding.UTF8.GetBytes(Json)), "Character", new[] { "portrait" }));
            var request = new MakePackRequest { CardIds = { card } };

            var (_, body) = Read(await Controller(centralLogin: false).MakePack(_gameId, request));
            Assert.Equal((1, "Character", "portrait"), ((int)body["cards"]!, (string?)body["template"], (string?)body["leftOut"]![0]));
            Assert.Equal("Goblin", PropertyPack.Read(Encoding.UTF8.GetBytes((string)body["json"]!)).Entries[0].Name);

            _player.IsOwner = false;
            AssertRefused(await Controller().MakePack(_gameId, request), 403, "not_gm");
        }

        public static TheoryData<string> Actions() => new("List", "Thumbnail", "Pack", "Add");

        private Task<IActionResult> Call(string action, bool centralLogin = true) => action switch
        {
            "List" => Controller(centralLogin).List(_gameId),
            "Thumbnail" => Controller(centralLogin).Thumbnail(_gameId, _item.Id),
            "Pack" => Controller(centralLogin).Pack(_gameId, _item.Id),
            _ => Add(centralLogin),
        };

        [Theory]
        [MemberData(nameof(Actions))]
        public async Task Everything_Refuses_APlayerWhoDoesNotRunTheGame(string action)
        {
            _player.IsOwner = false;

            AssertRefused(await Call(action), 403, "not_gm");
            _central.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task List_IsForACoGmToo()
        {
            _player.IsOwner = false;
            _mediator.Setup(m => m.Send(It.Is<CheckPermissionsCommand>(c => c.EntityId == _gameId && c.RequiredPermission == Permission.Edit), It.IsAny<CancellationToken>())).ReturnsAsync(true);

            Assert.Equal(200, Read(await Call("List")).Status);
        }

        [Theory]
        [MemberData(nameof(Actions))]
        public async Task Everything_AsksForALogin_WhenTheCallerHasNoCentralLoginHere(string action)
        {
            AssertRefused(await Call(action, centralLogin: false), 403, CentralContentException.LoginNeeded);
        }

        [Theory]
        [InlineData(false, 502, CentralContentException.Unreachable)]
        [InlineData(true, 403, CentralContentException.LoginNeeded)]
        public async Task List_TellsAnEndedLoginFromACentralThatIsDown(bool centralUp, int status, string code)
        {
            _central.Setup(c => c.GetMetaAsync()).ReturnsAsync(centralUp ? new CentralServerMeta() : null);
            var controller = Controller(centralLogin: false);
            controller.Request.Headers.Cookie = "CentralRefreshToken=refresh-1"; // and can't be renewed

            AssertRefused(await controller.List(_gameId), status, code);
        }

        [Fact]
        public async Task List_NamesTheMaterial_OfWhatTheGameHas()
        {
            var material = _inGame[_item.Id.ToString()] = Guid.NewGuid();

            var page = Assert.IsType<CentralContentPage>(Assert.IsType<OkObjectResult>(await Controller().List(_gameId, "mill", "map", "water", 0)).Value);

            Assert.Equal(new Guid?[] { material, null }, page.Data.ConvertAll(i => i.MaterialId));
            _central.Verify(c => c.GetContentPageAsync(It.IsAny<string>(), new CentralContentQuery("mill", "map", "water", 1)));
        }

        [Fact]
        public async Task List_PassesOnWhyCentralRefused()
        {
            _central.Setup(c => c.GetContentPageAsync(It.IsAny<string>(), It.IsAny<CentralContentQuery>()))
                .ThrowsAsync(new CentralContentException(403, "Confirm your email.", "not_trusted"));

            AssertRefused(await Call("List"), 403, "not_trusted");
        }

        [Fact]
        public async Task Thumbnail_IsBase64()
        {
            _central.Setup(c => c.GetContentThumbnailAsync(It.IsAny<string>(), _item.Id)).ReturnsAsync(File);

            Assert.Equal(Convert.ToBase64String(File), (string?)Read(await Call("Thumbnail")).Body["data"]);
        }
    }
}
