using NordvikManager.Application.Commands.Security.GetEffectivePermissions;
using NordvikManager.Application.Commands.Card.AddCard;
using NordvikManager.Application.Commands.Card.GetCard;
using NordvikManager.Application.Commands.TreeEntry.EnsureFolderPath;
using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.Commands.Security.GetPermissions;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebRTC;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // Covers the Card step's Create (the old CreateCard), added so an action can spawn a new card (e.g.
    // "Create Item Card from SRD") and learn its id in the same run, so follow-up
    // SetProperty steps can target it.
    public class CardStepDefinitionTests
    {
        private readonly Mock<IMediator> _mediator = new();
        private readonly CardStepDefinition _step = new(new CardService());

        private static ActionStep MakeStep(string name, string templateId, string owner = null, string output = "newCardId") =>
            new ActionStep
            {
                Type = "Card",
                Data = JObject.FromObject(new
                {
                    Operation = "Create",
                    Name = name,
                    TemplateId = templateId,
                    Owner = owner,
                    Output = output,
                }),
            };

        // Same GameLobby construction as GetPropertyValueStepDefinitionTests — GameLobby's
        // constructor eagerly resolves services via the scope factory. The mediator is
        // there for announcing the new card (no one is connected here to hear it).
        private GameLobby MakeLobby()
        {
            var actionProcessingService = new Mock<IActionProcessingService>();

            var provider = new Mock<IServiceProvider>();
            provider.Setup(p => p.GetService(typeof(IActionProcessingService)))
                    .Returns(actionProcessingService.Object);
            provider.Setup(p => p.GetService(typeof(IEnumerable<NordvikManager.WebSockets.Handlers.IWebSocketHandler>)))
                    .Returns(new List<NordvikManager.WebSockets.Handlers.IWebSocketHandler>());
            provider.Setup(p => p.GetService(typeof(IMediator))).Returns(_mediator.Object);

            var scope = new Mock<IServiceScope>();
            scope.Setup(s => s.ServiceProvider).Returns(provider.Object);

            var scopeFactory = new Mock<IServiceScopeFactory>();
            scopeFactory.Setup(f => f.CreateScope()).Returns(scope.Object);

            return new GameLobby(scopeFactory.Object)
            {
                GameId = Guid.NewGuid(),
                SystemPlayer = new PlayerDTO { Id = Guid.NewGuid(), Name = "System" },
            };
        }

        [Fact]
        public async Task Execute_StoresNewCardIdInOutputVariable()
        {
            var newId = Guid.NewGuid();
            _mediator.Setup(m => m.Send(It.IsAny<AddCardCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync((CommandResponse.Ok, newId));

            var variables = new Dictionary<string, object>();
            await _step.Execute(_mediator.Object, variables, MakeLobby(), MakeStep("Longsword", Guid.NewGuid().ToString()));

            Assert.Equal(newId.ToString(), variables["newCardId"]);
        }

        [Fact]
        public async Task Execute_PassesNameTemplateIdAndSystemPlayer()
        {
            var lobby = MakeLobby();
            var templateId = Guid.NewGuid();
            AddCardCommand captured = null;
            _mediator.Setup(m => m.Send(It.IsAny<AddCardCommand>(), It.IsAny<CancellationToken>()))
                     .Callback<IRequest<(CommandResponse, Guid)>, CancellationToken>((cmd, _) => captured = (AddCardCommand)cmd)
                     .ReturnsAsync((CommandResponse.Ok, Guid.NewGuid()));

            var variables = new Dictionary<string, object>();
            await _step.Execute(_mediator.Object, variables, lobby, MakeStep("Longsword", templateId.ToString()));

            Assert.Equal("Longsword", captured.Dto.Name);
            Assert.Equal(templateId, captured.Dto.TemplateId);
            Assert.Same(lobby.SystemPlayer, captured.Player);
            Assert.Equal(lobby.GameId, captured.GameID);
        }

        [Fact]
        public async Task Execute_OwnerProvided_SetsDtoOwner()
        {
            var owner = Guid.NewGuid();
            AddCardCommand captured = null;
            _mediator.Setup(m => m.Send(It.IsAny<AddCardCommand>(), It.IsAny<CancellationToken>()))
                     .Callback<IRequest<(CommandResponse, Guid)>, CancellationToken>((cmd, _) => captured = (AddCardCommand)cmd)
                     .ReturnsAsync((CommandResponse.Ok, Guid.NewGuid()));

            var variables = new Dictionary<string, object>();
            await _step.Execute(_mediator.Object, variables, MakeLobby(), MakeStep("Longsword", Guid.NewGuid().ToString(), owner: owner.ToString()));

            Assert.Equal(owner, captured.Dto.Owner);
        }

        [Fact]
        public async Task Execute_OwnerNotProvided_LeavesDtoOwnerNull()
        {
            AddCardCommand captured = null;
            _mediator.Setup(m => m.Send(It.IsAny<AddCardCommand>(), It.IsAny<CancellationToken>()))
                     .Callback<IRequest<(CommandResponse, Guid)>, CancellationToken>((cmd, _) => captured = (AddCardCommand)cmd)
                     .ReturnsAsync((CommandResponse.Ok, Guid.NewGuid()));

            var variables = new Dictionary<string, object>();
            await _step.Execute(_mediator.Object, variables, MakeLobby(), MakeStep("Longsword", Guid.NewGuid().ToString()));

            Assert.Null(captured.Dto.Owner);
        }
            // ── Announcing the new card ──────────────────────────────────────────────
        // Open Cards / Templates panels only learn about new cards from card_add /
        // template_add; a card made by an action (e.g. the 5E item creator) was silent.

        private sealed class RecordingConnection : IPlayerConnection
        {
            public List<WebSocketCommand> Sent { get; } = new();
            public Task<bool> SendMessageToPlayer(object message) { if (message is WebSocketCommand c) Sent.Add(c); return Task.FromResult(true); }
        }

        private (GameLobby lobby, RecordingConnection player) LobbyWithAPlayer(Guid newId)
        {
            _mediator.Setup(m => m.Send(It.IsAny<AddCardCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync((CommandResponse.Ok, newId));
            _mediator.Setup(m => m.Send(It.IsAny<GetCardCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new CardDto { Id = newId, Name = "Longsword" });
            _mediator.Setup(m => m.Send(It.IsAny<GetEffectivePermissionsCommand>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(new Dictionary<Guid, Permission>()); // no restrictions: everyone hears it
            var scopes = new ServiceCollection()
                .AddSingleton(_mediator.Object)
                .AddSingleton(new Mock<IActionProcessingService>().Object)
                .BuildServiceProvider()
                .GetRequiredService<IServiceScopeFactory>();
            var lobby = new GameLobby(scopes) { GameId = Guid.NewGuid(), SystemPlayer = new PlayerDTO { Id = Guid.NewGuid(), Name = "System" } };
            var player = new RecordingConnection();
            lobby.ConnectedPlayers[new PlayerDTO { Id = Guid.NewGuid(), Name = "Player" }] = new List<IPlayerConnection> { player };
            return (lobby, player);
        }

        [Fact]
        public async Task Execute_AnnouncesTheNewCard()
        {
            var newId = Guid.NewGuid();
            var (lobby, player) = LobbyWithAPlayer(newId);

            await _step.Execute(_mediator.Object, new Dictionary<string, object>(), lobby, MakeStep("Longsword", Guid.NewGuid().ToString()));

            var sent = Assert.Single(player.Sent);
            Assert.Equal(WebSocketCommandNames.CardAdd, sent.Command);
            Assert.Equal(WebSocketCommandNames.ResultOk, sent.Result);
            Assert.Equal(newId.ToString(), sent.Data["id"]?.ToString());
            Assert.Equal("Longsword", sent.Data["name"]?.ToString());
        }

        [Fact]
        public async Task Execute_ATemplate_IsAnnouncedAsATemplate()
        {
            var (lobby, player) = LobbyWithAPlayer(Guid.NewGuid());
            var step = MakeStep("Imported", null);
            step.Data["IsTemplate"] = true;

            await _step.Execute(_mediator.Object, new Dictionary<string, object>(), lobby, step);

            Assert.Equal(WebSocketCommandNames.TemplateAdd, Assert.Single(player.Sent).Command);
        }

        // An addon making templates at runtime gives each a key, so cards made from them
        // find it again in another game; importing the same thing twice mustn't fail on it.
        [Theory]
        [InlineData("roll20compat_dnd5e", "roll20compat_dnd5e")]
        [InlineData("", null)]
        [InlineData(null, null)]
        public async Task Execute_PassesTheKey_AndLetsATakenOneTakeANumber(string key, string expected)
        {
            AddCardCommand captured = null;
            _mediator.Setup(m => m.Send(It.IsAny<AddCardCommand>(), It.IsAny<CancellationToken>()))
                     .Callback<IRequest<(CommandResponse, Guid)>, CancellationToken>((cmd, _) => captured = (AddCardCommand)cmd)
                     .ReturnsAsync((CommandResponse.Ok, Guid.NewGuid()));
            var step = MakeStep("Imported", Guid.NewGuid().ToString());
            step.Data["Key"] = key;

            await _step.Execute(_mediator.Object, new Dictionary<string, object>(), MakeLobby(), step);

            Assert.Equal(expected, captured.Dto.Key);
            Assert.True(captured.FreeKey);
        }

        // ── Folder ───────────────────────────────────────────────────────────────
        // Create's Folder puts the card's entry into that folder of the Cards (or
        // Templates) tree, made if missing, so an addon can keep what it creates together.

        private void FolderResolvesTo(Guid? folderId, List<TreeEntryDto> created, Action<EnsureFolderPathCommand> seen = null) =>
            _mediator.Setup(m => m.Send(It.IsAny<EnsureFolderPathCommand>(), It.IsAny<CancellationToken>()))
                     .Callback<IRequest<(Guid?, List<TreeEntryDto>)>, CancellationToken>((cmd, _) => seen?.Invoke((EnsureFolderPathCommand)cmd))
                     .ReturnsAsync((folderId, created));

        [Fact]
        public async Task Execute_WithAFolder_PutsTheCardInIt()
        {
            var folderId = Guid.NewGuid();
            var (lobby, _) = LobbyWithAPlayer(Guid.NewGuid());
            EnsureFolderPathCommand asked = null;
            FolderResolvesTo(folderId, new List<TreeEntryDto>(), c => asked = c);
            AddCardCommand captured = null;
            _mediator.Setup(m => m.Send(It.IsAny<AddCardCommand>(), It.IsAny<CancellationToken>()))
                     .Callback<IRequest<(CommandResponse, Guid)>, CancellationToken>((cmd, _) => captured = (AddCardCommand)cmd)
                     .ReturnsAsync((CommandResponse.Ok, Guid.NewGuid()));
            var step = MakeStep("Old Mill", Guid.NewGuid().ToString());
            step.Data["Folder"] = "Lore/Trilium";

            await _step.Execute(_mediator.Object, new Dictionary<string, object>(), lobby, step);

            Assert.Equal("Lore/Trilium", asked.Path);
            Assert.Equal("CardModel", asked.EntryType);
            Assert.Same(lobby.SystemPlayer, asked.Player);
            Assert.Equal(lobby.GameId, asked.GameID);
            Assert.Equal(folderId, captured.TreeParentId);
        }

        [Fact]
        public async Task Execute_ATemplateWithAFolder_UsesTheTemplatesTree()
        {
            var (lobby, _) = LobbyWithAPlayer(Guid.NewGuid());
            EnsureFolderPathCommand asked = null;
            FolderResolvesTo(Guid.NewGuid(), new List<TreeEntryDto>(), c => asked = c);
            var step = MakeStep("Imported", null);
            step.Data["IsTemplate"] = true;
            step.Data["Folder"] = "Imported";

            await _step.Execute(_mediator.Object, new Dictionary<string, object>(), lobby, step);

            Assert.Equal("CardTemplate", asked.EntryType);
        }

        // Open Cards panels reload their tree for an entry they don't know. The card's own
        // entry carries its name, and tree_add goes to everyone, so only its tree is named.
        [Fact]
        public async Task Execute_WithAFolder_TellsTheTreesToReload_WithoutTheCardsName()
        {
            var (lobby, player) = LobbyWithAPlayer(Guid.NewGuid());
            var lore = new TreeEntryDto { Id = Guid.NewGuid(), Name = "Lore", IsFolder = true, EntryType = "CardModel" };
            FolderResolvesTo(lore.Id, new List<TreeEntryDto> { lore });
            var step = MakeStep("Secret note", Guid.NewGuid().ToString());
            step.Data["Folder"] = "Lore";

            await _step.Execute(_mediator.Object, new Dictionary<string, object>(), lobby, step);

            var tree = Assert.Single(player.Sent, c => c.Command == WebSocketCommandNames.TreeAdd);
            Assert.Equal(WebSocketCommandNames.ResultOk, tree.Result);
            Assert.All(tree.Data, x => Assert.Equal("CardModel", x["entryType"]?.ToString()));
            Assert.Contains(tree.Data, x => x["id"]?.ToString() == lore.Id.ToString() && x["name"]?.ToString() == "Lore");
            Assert.DoesNotContain("Secret note", tree.Data.ToString());
        }

        [Fact]
        public async Task Execute_WithoutAFolder_LeavesTheTreeAlone()
        {
            var (lobby, player) = LobbyWithAPlayer(Guid.NewGuid());

            await _step.Execute(_mediator.Object, new Dictionary<string, object>(), lobby, MakeStep("Longsword", Guid.NewGuid().ToString()));

            _mediator.Verify(m => m.Send(It.IsAny<EnsureFolderPathCommand>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.DoesNotContain(player.Sent, c => c.Command == WebSocketCommandNames.TreeAdd);
        }
    }
}
