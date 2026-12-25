using MediatR;
using NordvikManager.Application.Commands.Card.PropertyPacks;
using NordvikManager.Application.Commands.Game.Player.GetPlayer;
using NordvikManager.Application.Commands.Resources.CreateResource;
using NordvikManager.Application.Commands.Resources.FetchLinkedFile;
using NordvikManager.Application.Commands.Resources.FindContentResources;
using NordvikManager.Application.Commands.Resources.Upload;
using NordvikManager.Application.Commands.Security.CheckPermissions;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Services;
using NordvikManager.Controllers.Requests;
using NordvikManager.Domain.Enums;
using NordvikManager.Services;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace NordvikManager.Api.Endpoints
{
    /// <summary>
    /// api/Content (ContentController delegates here): images and property packs shared on
    /// Central, for whoever runs the game to add as materials and cards. They're asked for with the caller's own Central login, which
    /// their cookies hold: someone connected over the data channel has none here.
    /// </summary>
    public sealed class ContentEndpoints
    {
        /// <summary>The most a file may be; Central's own limit is lower by default.</summary>
        public const long MaxFileSize = 100L * 1024 * 1024;

        private const string PropertyPackType = "property_pack";

        private readonly IMediator _mediator;
        private readonly ILobbyService _lobbyService;
        private readonly ICentralServerService _central;

        public ContentEndpoints(IMediator mediator, ILobbyService lobbyService, ICentralServerService central)
        {
            _mediator = mediator;
            _lobbyService = lobbyService;
            _central = central;
        }

        /// <summary>A page of what's shared, newest first; what the game already has names its material.</summary>
        [ApiRoute("GET", "api/Content/List")]
        public Task<ApiResult> List(ApiContext context, Guid gameId, string? q = null, string? type = null, string? tag = null, int page = 1)
            => ForGm(context, gameId, async (_, token) =>
            {
                var result = await _central.GetContentPageAsync(token, new CentralContentQuery(q, type, tag, Math.Max(1, page)));
                var added = await AddedAsync(gameId, result.Data.Select(i => i.Id));
                foreach (var item in result.Data)
                    item.MaterialId = added.TryGetValue(item.Id.ToString(), out var id) ? id : null;
                return ApiResult.Ok(result);
            });

        /// <summary>An item's preview, as base64: a browser-hosted game can't answer with raw bytes.</summary>
        [ApiRoute("GET", "api/Content/Thumbnail")]
        public Task<ApiResult> Thumbnail(ApiContext context, Guid gameId, Guid id)
            => ForGm(context, gameId, async (_, token) =>
                ApiResult.Ok(new { data = Convert.ToBase64String(await _central.GetContentThumbnailAsync(token, id)), mimeType = "image/webp" }));

        /// <summary>
        /// Adds an item to the game: a copy, which stays when the item is later removed from
        /// Central. An image becomes a material with its credits; one that's there already isn't
        /// added again. A property pack becomes new cards in a folder with its title.
        /// </summary>
        [ApiRoute("POST", "api/Content/Add")]
        public Task<ApiResult> Add(ApiContext context, Guid gameId, AddContentRequest request)
            => ForGm(context, gameId, async (player, token) =>
            {
                var item = await _central.GetContentItemAsync(token, request.Id);
                if (item.Type == PropertyPackType)
                    return await AddPackAsync(gameId, player, token, item);
                if ((await AddedAsync(gameId, new[] { item.Id })).TryGetValue(item.Id.ToString(), out var existing))
                    return ApiResult.Ok(new { id = existing, name = item.Title, alreadyAdded = true });

                var mimeType = item.Format switch { "png" => "image/png", "jpeg" => "image/jpeg", "webp" => "image/webp", _ => null };
                if (mimeType == null)
                    return Refused(422, "This GM server can't use this kind of file. Update it and try again.", "unknown_format");
                if (item.Size > MaxFileSize)
                    return Refused(413, $"This file is too big for this GM server: at most {MaxFileSize / (1024 * 1024)} MB.", "too_big");

                var data = await FileAsync(token, item);

                var name = string.IsNullOrWhiteSpace(item.Title) ? "Shared image" : item.Title;
                var credits = new ResourceCredits
                {
                    // "My own work" names no author: it's who shared it.
                    Author = item.Author ?? (item.Licence == "own-free-use" ? item.Owner?.Name : null),
                    Licence = item.Licence,
                    SourceUrl = item.SourceUrl,
                    CentralContentId = item.Id.ToString(),
                };
                var (_, id) = await _mediator.Send(new CreateResourceCommand
                {
                    GameId = gameId,
                    Player = player,
                    Name = name,
                    Data = data,
                    MimeType = mimeType,
                    ParentFolder = request.ParentFolder,
                    StorageKind = data.Length > Uploads.MaxBlobSize ? ResourceStorageKind.ManagedFile : ResourceStorageKind.Blob,
                    Credits = credits,
                });
                await AnnounceAsync(gameId, player, id, name, mimeType, credits);
                return ApiResult.Ok(new { id, name, alreadyAdded = false });
            });

        /// <summary>What's in a shared property pack, and whether this game has its template.</summary>
        [ApiRoute("GET", "api/Content/Pack")]
        public Task<ApiResult> Pack(ApiContext context, Guid gameId, Guid id)
            => ForGm(context, gameId, async (_, token) =>
            {
                var item = await _central.GetContentItemAsync(token, id);
                if (item.Type != PropertyPackType)
                    return ApiResult.BadRequest(new { error = "This isn't a property pack." });
                var pack = await ReadPackAsync(token, item);
                return ApiResult.Ok(new
                {
                    template = pack.Template,
                    templateName = await _mediator.Send(new FindTemplateNameCommand { GameId = gameId, Key = pack.Template }),
                    // Lists, not objects: a serializer may change the case of an object's keys.
                    entries = pack.Entries.Select(e => new { name = e.Name, properties = e.Properties.Select(p => new { name = p.Key, value = p.Value }).ToList() }).ToList(),
                });
            });

        /// <summary>A property pack made from cards of the game: its file's text, to save and share on Central's page. Needs no Central login.</summary>
        [ApiRoute("POST", "api/Content/MakePack")]
        public Task<ApiResult> MakePack(ApiContext context, Guid gameId, MakePackRequest request)
            => ForGmHere(context, gameId, async player =>
            {
                var made = await _mediator.Send(new MakePropertyPackCommand { GameId = gameId, Player = player, CardIds = request.CardIds });
                return ApiResult.Ok(new { json = made.Pack.Write(), template = made.TemplateName, cards = made.Pack.Entries.Count, leftOut = made.LeftOut });
            });

        private async Task<ApiResult> AddPackAsync(Guid gameId, PlayerDTO player, string token, CentralContentItem item)
        {
            var pack = await ReadPackAsync(token, item);
            var added = await _mediator.Send(new AddPropertyPackCommand { GameId = gameId, Player = player, Pack = pack, FolderName = item.Title ?? "" });
            var lobby = _lobbyService.GetLobby(gameId);
            if (lobby != null)
            {
                var call = new GameCall(_mediator, lobby, player);
                foreach (var card in added.Cards)
                    await call.TellAsync(WebSocketCommandNames.CardAdd, JObject.FromObject(card, Camel));
                await call.AnnounceFoldersAsync(added.NewFolders.ToList(), TreeEntryTypes.Card);
            }
            return ApiResult.Ok(new { name = item.Title, alreadyAdded = false, cards = added.Cards.Count, folder = added.FolderName });
        }

        private static readonly JsonSerializer Camel = new() { ContractResolver = new CamelCasePropertyNamesContractResolver() };

        private async Task<PropertyPack> ReadPackAsync(string token, CentralContentItem item)
        {
            if (item.Size > PropertyPack.MaxBytes)
                throw new CentralContentException(413, "This property pack is too big.", "too_big");
            return PropertyPack.Read(await FileAsync(token, item));
        }

        /// <summary>
        /// An item's file: the very one it describes (and an administrator may have approved),
        /// or a CentralContentException. A linked one comes from its owner's host. If that
        /// doesn't give it, Central is asked, which fetches it too and notes what's wrong.
        /// </summary>
        private async Task<byte[]> FileAsync(string token, CentralContentItem item)
        {
            bool IsIt(byte[]? data) => data != null && data.Length == item.Size
                && string.Equals(Convert.ToHexString(SHA256.HashData(data)), item.Sha256, StringComparison.OrdinalIgnoreCase);

            if (item.Link != null)
            {
                var linked = await _mediator.Send(new FetchLinkedFileCommand { Url = item.Link.Url });
                if (IsIt(linked))
                    return linked!;
            }
            var data = await _central.GetContentFileAsync(token, item.Id, item.Size);
            return IsIt(data) ? data : throw new CentralContentException(502, "The file that arrived isn't the one that was shared, so it wasn't added. Please try again.", "changed");
        }

        // Runs what a GM asked with their Central token; what Central refuses, and why, is answered.
        private Task<ApiResult> ForGm(ApiContext context, Guid gameId, Func<PlayerDTO, string, Task<ApiResult>> work)
            => ForGmHere(context, gameId, async player =>
            {
                var token = await CentralTokenCookies.GetOrRefreshAsync(context, _central);
                // A login that couldn't be renewed because Central is down is still a login.
                if (string.IsNullOrEmpty(token) && !string.IsNullOrEmpty(context.ReadCookie("CentralRefreshToken")) && await _central.GetMetaAsync() == null)
                    return Refused(502, "The central server can't be reached. Please try again later.", CentralContentException.Unreachable);
                if (string.IsNullOrEmpty(token))
                    return Refused(403, "Shared content needs your login on this GM server. Open the game there (not through an invite link) and log in.", CentralContentException.LoginNeeded);
                return await work(player, token);
            });

        private async Task<ApiResult> ForGmHere(ApiContext context, Guid gameId, Func<PlayerDTO, Task<ApiResult>> work)
        {
            var player = (await _mediator.Send(new GetPlayerCommand { GameID = gameId, User = context.User }))?.Player;
            if (player == null)
                return ApiResult.BadRequest();
            if (player.IsOwner != true && !await _mediator.Send(new CheckPermissionsCommand { Player = player, EntityId = gameId, RequiredPermission = Permission.Edit }))
                return Refused(403, "Only the GM can add shared content to this game.", "not_gm");

            try
            {
                return await work(player);
            }
            catch (CentralContentException e)
            {
                return Refused(e.Status, e.Message, e.Code);
            }
            catch (WrongArgumentsException e)
            {
                return Refused(400, e.Message, null);
            }
        }

        private static ApiResult Refused(int status, string error, string? code) => ApiResult.Status(status, new { error, code });

        private Task<Dictionary<string, Guid>> AddedAsync(Guid gameId, IEnumerable<Guid> items) =>
            _mediator.Send(new FindContentResourcesCommand { GameId = gameId, ContentIds = items.Select(i => i.ToString()).ToList() });

        // resource_add to whoever is connected and sees it (its maker and the GMs), as for any new material.
        private async Task AnnounceAsync(Guid gameId, PlayerDTO player, Guid? id, string name, string mimeType, ResourceCredits credits)
        {
            var lobby = _lobbyService.GetLobby(gameId);
            if (lobby == null)
                return;
            await lobby.HandlePostCommand(player, new WebSocketCommand
            {
                Command = WebSocketCommandNames.ResourceAdd,
                Result = WebSocketCommandNames.ResultOk,
                Data = JToken.FromObject(new { id, name, path = (string?)null, mimeType, playerId = player.Id, playerName = player.Name,
                    author = credits.Author, licence = credits.Licence, sourceUrl = credits.SourceUrl, centralContentId = credits.CentralContentId }),
            });
        }
    }
}
