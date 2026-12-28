using NordvikManager.Application.Commands.Actions.GetActions;
using NordvikManager.Application.Commands.Actions.ResolveQuery;
using NordvikManager.Application.Commands.ActionTemplates;
using NordvikManager.Application.Commands.Addons.GetAddons;
using NordvikManager.Application.Commands.Addons.GetAddonsFromRepository;
using NordvikManager.Application.Commands.Addons.GetAddonCategories;
using NordvikManager.Application.Commands.Addons.GetAddonReadme;
using NordvikManager.Application.Commands.Addons.InstallAddon;
using NordvikManager.Application.Commands.Addons.SetAddonEnabled;
using NordvikManager.Application.Commands.Addons.UninstallAddon;
using NordvikManager.Application.Commands.Card.GetAllCards;
using NordvikManager.Application.Commands.Card.GetCard;
using NordvikManager.Application.Commands.Game.Player.GetPlayer;
using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Entities.Auth;
using NordvikManager.Models;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Services;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.ComponentModel;
using System.Threading.Tasks;
using NordvikManager.Services.Implementations.HookArgs;
using NordvikManager.Application.Commands.Addons.GetAddon;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Api;

namespace NordvikManager.Api.Endpoints
{
    /// <summary>api/Addon (AddonController delegates here).</summary>
    public sealed class AddonEndpoints
    {
        private readonly IMediator mediator;
        private readonly IServiceProvider serviceProvider;
        private readonly ILobbyService lobbyService;
        private readonly NordvikManager.Application.Interfaces.IGameEventLogger gameEventLogger;

        public AddonEndpoints(
            IMediator mediator,
            ILobbyService lobbyService,
            IServiceProvider serviceProvider,
            NordvikManager.Application.Interfaces.IGameEventLogger gameEventLogger)
        {
            this.mediator = mediator;
            this.serviceProvider = serviceProvider;
            this.lobbyService = lobbyService;
            this.gameEventLogger = gameEventLogger;
        }        /// <summary>
        /// Resolves the lobby for <paramref name="gameId"/> and attaches it to the scoped
        /// game event logger so that MediatR handlers dispatched from this HTTP request
        /// write to the correct in-memory event log.
        /// </summary>
        /// <summary>
        /// Start-to-end trace of addon install/uninstall operations (category "AddonOp"),
        /// so a stuck or failed operation can be followed in the server console.
        /// </summary>
        private static Microsoft.Extensions.Logging.ILogger OpLog(IServiceProvider provider) =>
            provider.GetService<Microsoft.Extensions.Logging.ILoggerFactory>()?.CreateLogger("AddonOp")
            ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        private void AttachLobbyLog(Guid gameId)
        {
            var lobby = lobbyService.GetLobby(gameId);
            if (lobby == null) return;
            (gameEventLogger as NordvikManager.Services.Implementations.LobbyGameEventLogger)
                ?.Attach(lobby.EventLog);
        }

        // =========================================================================
        // Actions / Steps / Hooks
        // =========================================================================

        // Without a page: every action (the Actions panel lists them all).
        [ApiRoute("GET", "api/Addon/actions")]
        public async Task<ApiResult> GetActions(User? user, Guid gameId, int? page)
        {
            GetPlayerCommandResponse player = await GetPlayer(user, gameId);

            GetActionsCommand getActionsCommand = new GetActionsCommand()
            {
                GameId = gameId,
                Player = player.Player,
                Page = page,
                flatList = true
            };

            var (resp, dto) = await mediator.Send(getActionsCommand);

            if (resp != NordvikManager.Domain.Enums.CommandResponse.Ok)
            {
                return ApiResult.BadRequest(resp);
            }

            return ApiResult.Ok(dto);
        }

        // The templates a GM can make an action from: their own, the addons' and the built-in ones.
        [ApiRoute("GET", "api/Addon/actionTemplates")]
        public async Task<ApiResult> GetActionTemplates(User? user, Guid gameId)
        {
            var player = await GetPlayer(user, gameId);
            return ApiResult.Ok(await mediator.Send(new GetActionTemplatesCommand { GameId = gameId, Player = player.Player, UserId = user?.Id }));
        }

        /// <summary>The text of a template file: one template, or a list of them.</summary>
        public class ImportActionTemplatesRequest { public string Json { get; set; } }

        /// <summary>POST addon/importActionTemplates — keep templates as the user's own, in all their games.</summary>
        [ApiRoute("POST", "api/Addon/importActionTemplates")]
        public async Task<ApiResult> ImportActionTemplates(User? user, Guid gameId, ImportActionTemplatesRequest body)
        {
            var player = await GetPlayer(user, gameId);
            try
            {
                var names = await mediator.Send(new ImportActionTemplatesCommand
                {
                    GameId = gameId,
                    Player = player.Player,
                    UserId = user?.Id ?? string.Empty,
                    Json = body?.Json ?? string.Empty,
                });
                return ApiResult.Ok(new { names });
            }
            catch (WrongArgumentsException e)
            {
                return ApiResult.BadRequest(new { error = e.Message });
            }
        }

        public class DeleteActionTemplateRequest { public Guid Id { get; set; } }

        /// <summary>POST addon/deleteActionTemplate — remove one of the user's own templates.</summary>
        [ApiRoute("POST", "api/Addon/deleteActionTemplate")]
        public async Task<ApiResult> DeleteActionTemplate(User? user, DeleteActionTemplateRequest body)
        {
            await mediator.Send(new DeleteActionTemplateCommand { Id = body?.Id ?? default, UserId = user?.Id ?? string.Empty });
            return ApiResult.Ok();
        }

        [ApiRoute("GET", "api/Addon/StepDefinitions")]
        public async Task<ApiResult> GetStepDefinitions(User? user)
        {
            var services = serviceProvider.GetServices<IActionStepDefinition>();

            GetActionsDefinitionaResponse stepDefinitions = new GetActionsDefinitionaResponse()
            {
                StepDefinitions = StepDefinitionMetadata.Build(services),
                Aliases = StepAliases.Describe(),
            };

            return ApiResult.Ok(stepDefinitions);
        }

        [ApiRoute("GET", "api/Addon/Hooks")]
        public ApiResult GetHooks(User? user)
        {
            return ApiResult.Ok(NordvikManager.Enums.HookInfo.GetAll());
        }

        [ApiRoute("GET", "api/Addon/RunningActions")]
        public async Task<ApiResult> GetRunningActions(User? user, Guid gameId)
        {
            var player = await GetPlayer(user, gameId);

            if (player?.Player == null)
                return ApiResult.Unauthorized(new { error = "You are not a player in this game." });

            if (player.Player.IsOwner != true &&
                (player.Player.Permission == null || (player.Player.Permission & NordvikManager.Domain.Enums.Permission.Edit) == 0))
                return ApiResult.Forbid();

            var lobby = lobbyService.GetLobby(gameId);
            if (lobby == null)
                return ApiResult.NotFound("Game lobby not found.");

            var entries = lobby.ActionProcessingService.RunningActions.Values
                .Select(x => new
                {
                    x.RunId,
                    x.ActionName,
                    x.ParentRunId,
                    StartedBy = x.StartedByName,
                    x.StartedAt,
                    x.FinishedAt,
                    State = x.State.ToString(),
                    x.CurrentStep,
                    x.FaultMessage,
                    x.WaitingOnToken
                });

            return ApiResult.Ok(entries);
        }

        [ApiRoute("POST", "api/Addon/SupplyInput")]
        public async Task<ApiResult> SupplyInput(User? user, Guid gameId, Guid token, object data)
        {
            var player = await GetPlayer(user, gameId);

            if (player?.Player == null)
                return ApiResult.Unauthorized(new { error = "You are not a player in this game." });

            if (player.Player.IsOwner != true &&
                (player.Player.Permission == null || (player.Player.Permission & NordvikManager.Domain.Enums.Permission.Edit) == 0))
                return ApiResult.Forbid();

            var lobby = lobbyService.GetLobby(gameId);
            if (lobby == null)
                return ApiResult.NotFound("Game lobby not found.");

            if (!lobby.ActionProcessingService.InputHandler.TryRemove(token, out var tcs))
                return ApiResult.NotFound(new { error = "No action is waiting on that token." });

            var cmd = new WebSocketCommand
            {
                InputToken = token,
                Data = data == null ? null : Newtonsoft.Json.Linq.JToken.FromObject(data),
                Command = WebSocketCommandNames.CmdDebugAction
            }; tcs.TrySetResult(cmd);
            return ApiResult.Ok(new { resolved = token });
        }

        [ApiRoute("POST", "api/Addon/KillAction")]
        public async Task<ApiResult> KillAction(User? user, Guid gameId, Guid runId)
        {
            var player = await GetPlayer(user, gameId);

            if (player?.Player == null)
                return ApiResult.Unauthorized(new { error = "You are not a player in this game." });

            if (player.Player.IsOwner != true &&
                (player.Player.Permission == null || (player.Player.Permission & NordvikManager.Domain.Enums.Permission.Edit) == 0))
                return ApiResult.Forbid();

            var lobby = lobbyService.GetLobby(gameId);
            if (lobby == null)
                return ApiResult.NotFound("Game lobby not found.");

            var running = lobby.ActionProcessingService.RunningActions;
            if (!running.TryGetValue(runId, out var entry))
                return ApiResult.NotFound(new { error = "No running action found with that runId." });

            // A sub-action is part of the action that called it: stopping it alone would let the
            // caller go on as if it had finished. Stop the whole run from its first action down
            // (stopping a run stops its sub-actions), so whoever started it is told.
            entry = ActionRunEntry.RootOf(running, entry);

            if (entry.State is ActionRunState.Completed or ActionRunState.Faulted or ActionRunState.Killed)
                return ApiResult.Conflict(new { error = $"Action already in terminal state: {entry.State}." });

            entry.Kill();
            lobby.EventLog?.Log("Info", "Action", $"Action '{entry.ActionName}' was stopped by {player.Player.Name}.",
                player.Player.Name, details: new { actionName = entry.ActionName, runId = entry.RunId });
            return ApiResult.Ok(new { killed = entry.RunId, action = entry.ActionName });
        }

        // =========================================================================
        // Addon management
        // =========================================================================

        /// <summary>GET addon/installed — list addons installed on this game.</summary>
        [ApiRoute("GET", "api/Addon/installed")]
        public async Task<ApiResult> GetInstalledAddons(User? user, Guid gameId)
        {
            GetPlayerCommandResponse player = await GetPlayer(user, gameId);

            var command = new GetAddonsCommand
            {
                GameId = gameId,
                Player = player.Player,
                Flat = true,
            };

            var dto = await mediator.Send(command);
            return ApiResult.Ok(dto);
        }

        /// <summary>GET addon/repository — list addons available in the remote registry.</summary>
        [ApiRoute("GET", "api/Addon/repository")]
        public async Task<ApiResult> GetRepository(User? user, Guid gameId)
        {
            GetPlayerCommandResponse player = await GetPlayer(user, gameId);

            var command = new GetAddonsFromRepositoryCommand();
            var dto = await mediator.Send(command);
            return ApiResult.Ok(dto);
        }

        /// <summary>GET addon/categories — the remote registry's categories ({ key, name, description }).</summary>
        [ApiRoute("GET", "api/Addon/categories")]
        public async Task<ApiResult> GetCategories(User? user, Guid gameId)
        {
            await GetPlayer(user, gameId);
            return ApiResult.Ok(await mediator.Send(new GetAddonCategoriesCommand()));
        }

        /// <summary>
        /// GET addon/readme?key= — an addon's markdown readme ({ key, url, markdown }), read from the
        /// URL in its registry entry. 404 when it has none; 502 when it can't be read.
        /// </summary>
        [ApiRoute("GET", "api/Addon/readme")]
        public async Task<ApiResult> GetReadme(User? user, Guid gameId, string key)
        {
            await GetPlayer(user, gameId);
            if (string.IsNullOrWhiteSpace(key))
                return ApiResult.BadRequest(new { error = "key is required." });
            try
            {
                var readme = await mediator.Send(new GetAddonReadmeCommand { Key = key.Trim() });
                return readme == null ? ApiResult.NotFound(new { error = $"'{key}' has no readme." }) : ApiResult.Ok(readme);
            }
            catch (InvalidOperationException e)
            {
                return ApiResult.Status(502, new { error = e.Message });
            }
        }

        public class InstallAddonRequest { public string Key { get; set; } }

        /// <summary>POST addon/install — install from repository by key.</summary>
        [ApiRoute("POST", "api/Addon/install")]
        public async Task<ApiResult> InstallAddon(User? user, Guid gameId, InstallAddonRequest body)
        {
            var log = OpLog(serviceProvider);
            log.LogInformation("[install] request game={GameId} key={Key}", gameId, body?.Key);
            if (string.IsNullOrWhiteSpace(body?.Key))
                return ApiResult.BadRequest(new { error = "key is required." });

            GetPlayerCommandResponse player = await GetPlayer(user, gameId);
            var operationId = Guid.NewGuid();
            log.LogInformation("[install] op={OperationId} player={Player} ({PlayerId}) key={Key} → starting in background",
                operationId, player.Player?.Name, player.Player?.Id, body.Key);

            RunInstallInBackground(gameId, player.Player, operationId, new InstallAddonCommand
            {
                GameID = gameId,
                Player = player.Player,
                AddonSourceKey = body.Key,
            });

            log.LogInformation("[install] op={OperationId} answered 200", operationId);
            return ApiResult.Ok(new { started = true, operationId });
        }

        /// <summary>POST addon/update — re-install latest version from repository.</summary>
        [ApiRoute("POST", "api/Addon/update")]
        public async Task<ApiResult> UpdateAddon(User? user, Guid gameId, InstallAddonRequest body)
        {
            if (string.IsNullOrWhiteSpace(body?.Key))
                return ApiResult.BadRequest(new { error = "key is required." });

            AttachLobbyLog(gameId);
            GetPlayerCommandResponse player = await GetPlayer(user, gameId);

            var command = new InstallAddonCommand
            {
                GameID = gameId,
                Player = player.Player,
                AddonSourceKey = body.Key,
                Reinstall = true,
            };

            await mediator.Send(command);

            return ApiResult.Ok();
        }

        public class UninstallAddonRequest { public string AddonId { get; set; } }

        /// <summary>POST addon/uninstall — uninstall by id or key.</summary>
        [ApiRoute("POST", "api/Addon/uninstall")]
        public async Task<ApiResult> UninstallAddon(User? user, Guid gameId, UninstallAddonRequest body)
        {
            var log = OpLog(serviceProvider);
            log.LogInformation("[uninstall] request game={GameId} addonId={AddonId}", gameId, body?.AddonId);
            if (string.IsNullOrWhiteSpace(body?.AddonId))
                return ApiResult.BadRequest(new { error = "addonId is required." });

            AttachLobbyLog(gameId);
            GetPlayerCommandResponse player = await GetPlayer(user, gameId);
            log.LogInformation("[uninstall] player={Player} ({PlayerId})", player.Player?.Name, player.Player?.Id);

            Guid? addonGuid = Guid.TryParse(body.AddonId, out var g) ? g : null;

            // ensure addon exists and try to get key for hook call — kept on the request
            // thread (unlike the uninstall itself below) so a bad/missing addonId still
            // gets an immediate 400 instead of surfacing only via a background failure toast.
            var getExistingAddonCommand = new GetAddonCommand()
            {
                GameID = gameId,
                Player = player.Player,
                Id = addonGuid ?? Guid.Empty,
                AddonKey = addonGuid == null ? body.AddonId : null,
            };

            var existingAddon = await mediator.Send(getExistingAddonCommand);

            if (existingAddon == null)
            {
                log.LogWarning("[uninstall] addon {AddonId} not found in game {GameId} → 400", body.AddonId, gameId);
                return ApiResult.BadRequest(new { error = "Addon not found." });
            }

            // Refused here, before the addon's Uninstall hook would run in the background.
            if (existingAddon.RequiredBy is { Count: > 0 })
            {
                log.LogInformation("[uninstall] addon {Key} is needed by {RequiredBy} → 409", existingAddon.Key, string.Join(", ", existingAddon.RequiredBy));
                return ApiResult.Conflict(new { error = NordvikManager.Application.Commands.Addons.AddonDependents.RefusalMessage(existingAddon.Name ?? existingAddon.Key, existingAddon.RequiredBy) });
            }

            var operationId = Guid.NewGuid();
            log.LogInformation("[uninstall] op={OperationId} addon={AddonName} id={Id} key={Key} → starting in background",
                operationId, existingAddon.Name, existingAddon.Id, existingAddon.Key);

            RunUninstallInBackground(gameId, player.Player, operationId, existingAddon.Key, new UninstallAddonCommand
            {
                GameID = gameId,
                Player = player.Player,
                AddonId = addonGuid,
                AddonKey = addonGuid == null ? body.AddonId : null,
            });

            log.LogInformation("[uninstall] op={OperationId} answered 200", operationId);
            return ApiResult.Ok(new { started = true, operationId });
        }

        /// <summary>
        /// Fire-and-forget: runs an addon uninstall in its own DI scope (mirrors
        /// RunInstallInBackground) and pushes completion/failure over the lobby's WS/WebRTC
        /// channel via OperationProgressPublisher, keyed by operationId. Uninstalling can
        /// itself run addon-authored actions/queries against the game, which was blocking
        /// the request thread (and, for a game host, its own WebRTC signaling) for as long
        /// as those actions took — same class of bug already fixed for installs.
        /// </summary>
        private void RunUninstallInBackground(Guid gameId, NordvikManager.Application.DataTransferObjects.Game.PlayerDTO player, Guid operationId, string? addonKey, UninstallAddonCommand command)
        {
            var log = OpLog(serviceProvider);
            // The app-wide scope factory, taken now: the request's own provider is disposed as
            // soon as the answer is sent (at once over WebRTC), and building the background
            // scope from it crashed with ObjectDisposedException whenever that came first.
            var scopeFactory = serviceProvider.GetRequiredService<IServiceScopeFactory>();
            NordvikManager.Services.OperationProgressPublisher.Begin(operationId, player);
            log.LogInformation("[uninstall] op={OperationId} queued", operationId);
            _ = Task.Run(async () =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                log.LogInformation("[uninstall] op={OperationId} background started", operationId);
                NordvikManager.Services.Implementations.GameLobby? lobby = null;
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var scopedMediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                    var scopedLobbyService = scope.ServiceProvider.GetRequiredService<ILobbyService>();
                    lobby = scopedLobbyService.GetLobby(gameId);
                    log.LogInformation("[uninstall] op={OperationId} lobby={Lobby} connectedPlayers={Count}",
                        operationId, lobby != null ? "found" : "MISSING", lobby?.ConnectedPlayers.Count);

                    (scope.ServiceProvider.GetRequiredService<NordvikManager.Application.Interfaces.IGameEventLogger>()
                        as NordvikManager.Services.Implementations.LobbyGameEventLogger)?.Attach(lobby?.EventLog);

                    try
                    {
                        // Bug fix: this used to be an un-awaited fire-and-forget call made right
                        // before the uninstall proceeded synchronously on the request thread — the
                        // hook's own async work raced the addon's data actually being deleted right
                        // after. Now properly awaited, and still ahead of the removal below, so the
                        // addon's own Uninstall action gets to run against still-live data.
                        if (lobby != null)
                        {
                            log.LogInformation("[uninstall] op={OperationId} Uninstall hook → start", operationId);
                            await lobby.ActionProcessingService.CallHookAsync(NordvikManager.Enums.Hook.Uninstall, new AddonHookArgs
                            {
                                GameId = gameId,
                                PlayerId = player.Id ?? default,
                                AddonKey = addonKey,
                            });
                            log.LogInformation("[uninstall] op={OperationId} Uninstall hook → done ({Ms} ms)", operationId, watch.ElapsedMilliseconds);
                        }

                        log.LogInformation("[uninstall] op={OperationId} UninstallAddonCommand → start", operationId);
                        var (_, addonInfo) = await scopedMediator.Send(command);
                        log.LogInformation("[uninstall] op={OperationId} UninstallAddonCommand → done ({Ms} ms)", operationId, watch.ElapsedMilliseconds);

                        await NordvikManager.Services.OperationProgressPublisher.Complete(
                            lobby, player, operationId, "Addon uninstalled", addonInfo.AddonName);
                        log.LogInformation("[uninstall] op={OperationId} completed, total {Ms} ms", operationId, watch.ElapsedMilliseconds);
                    }
                    catch (Exception ex)
                    {
                        log.LogError(ex, "[uninstall] op={OperationId} FAILED after {Ms} ms", operationId, watch.ElapsedMilliseconds);
                        await NordvikManager.Services.OperationProgressPublisher.Fail(
                            lobby, player, operationId, "Uninstallation failed", ex.Message);
                    }
                }
                catch (Exception ex)
                {
                    // Setup failed, or sending the failure itself did: the player hears nothing.
                    log.LogError(ex, "[uninstall] op={OperationId} background task crashed; the player gets no result", operationId);
                }
            });
        }

        public class SetEnabledRequest { public string AddonId { get; set; } public bool Enabled { get; set; } }

        /// <summary>POST addon/setEnabled — enable or disable an installed addon.</summary>
        [ApiRoute("POST", "api/Addon/setEnabled")]
        public async Task<ApiResult> SetEnabled(User? user, Guid gameId, SetEnabledRequest body)
        {
            if (string.IsNullOrWhiteSpace(body?.AddonId))
                return ApiResult.BadRequest(new { error = "addonId is required." });

            GetPlayerCommandResponse player = await GetPlayer(user, gameId);

            var command = new SetAddonEnabledCommand
            {
                GameID = gameId,
                Player = player.Player,
                AddonId = body.AddonId,
                Enabled = body.Enabled,
            };

            await mediator.Send(command);

            return ApiResult.Ok();
        }

        public class InstallFromFileRequest
        {
            public string FileName { get; set; }
            public string Data { get; set; }
            public string MimeType { get; set; }
        }

        /// <summary>POST addon/installFromFile — install from base64-encoded file, replacing the installed version if there is one.</summary>
        [ApiRoute("POST", "api/Addon/installFromFile")]
        public async Task<ApiResult> InstallFromFile(User? user, Guid gameId, InstallFromFileRequest body)
        {
            if (string.IsNullOrWhiteSpace(body?.Data))
                return ApiResult.BadRequest(new { error = "data is required." });

            byte[] fileBytes;
            try
            {
                var raw = System.Text.RegularExpressions.Regex
                    .Replace(body.Data, @"^data:[^;]+;base64,", "");
                fileBytes = Convert.FromBase64String(raw);
            }            catch
            {
                return ApiResult.BadRequest(new { error = "data must be a valid base64 string." });
            }

            GetPlayerCommandResponse player = await GetPlayer(user, gameId);
            var operationId = Guid.NewGuid();
            var log = OpLog(serviceProvider);
            log.LogInformation("[installFromFile] op={OperationId} player={Player} ({PlayerId}) file={FileName} bytes={Bytes} → starting in background",
                operationId, player.Player?.Name, player.Player?.Id, body.FileName, fileBytes.Length);

            RunInstallInBackground(gameId, player.Player, operationId, new InstallAddonCommand
            {
                GameID = gameId,
                Player = player.Player,
                AddonFile = fileBytes,
                AddonFileName = body.FileName,
                // The GM picked this very file: it replaces the installed version, as an update does.
                Reinstall = true,
            });

            log.LogInformation("[installFromFile] op={OperationId} answered 200", operationId);
            return ApiResult.Ok(new { started = true, operationId });
        }

        /// <summary>
        /// Fire-and-forget: runs an addon install in its own DI scope (mirrors
        /// MaterialsController.LinkDirectory) and pushes progress/completion/failure over
        /// the lobby's WS/WebRTC channel via OperationProgressPublisher, keyed by operationId.
        /// </summary>
        private void RunInstallInBackground(Guid gameId, NordvikManager.Application.DataTransferObjects.Game.PlayerDTO player, Guid operationId, InstallAddonCommand command)
        {
            var log = OpLog(serviceProvider);
            // The app-wide scope factory, taken now: the request's own provider is disposed as
            // soon as the answer is sent (at once over WebRTC), and building the background
            // scope from it crashed with ObjectDisposedException whenever that came first.
            var scopeFactory = serviceProvider.GetRequiredService<IServiceScopeFactory>();
            NordvikManager.Services.OperationProgressPublisher.Begin(operationId, player);
            log.LogInformation("[install] op={OperationId} queued", operationId);
            _ = Task.Run(async () =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                log.LogInformation("[install] op={OperationId} background started", operationId);
                NordvikManager.Services.Implementations.GameLobby? lobby = null;
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var scopedMediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                    var scopedLobbyService = scope.ServiceProvider.GetRequiredService<ILobbyService>();
                    lobby = scopedLobbyService.GetLobby(gameId);
                    log.LogInformation("[install] op={OperationId} lobby={Lobby} connectedPlayers={Count}",
                        operationId, lobby != null ? "found" : "MISSING", lobby?.ConnectedPlayers.Count);

                    (scope.ServiceProvider.GetRequiredService<NordvikManager.Application.Interfaces.IGameEventLogger>()
                        as NordvikManager.Services.Implementations.LobbyGameEventLogger)?.Attach(lobby?.EventLog);

                    try
                    {
                        command.OnProgress = progress =>
                        {
                            log.LogInformation("[install] op={OperationId} progress {Current}/{Total} {Phase}: {Message}",
                                operationId, progress.Current, progress.Total, progress.Phase, progress.Message);
                            NordvikManager.Services.OperationProgressPublisher
                                .Update(lobby, player, operationId, progress.Current, progress.Total, progress.Message)
                                .GetAwaiter().GetResult();
                        };

                        log.LogInformation("[install] op={OperationId} InstallAddonCommand → start", operationId);
                        var (installResponse, addonInfo) = await scopedMediator.Send(command);
                        var alreadyInstalled = installResponse == NordvikManager.Domain.Enums.CommandResponse.AlreadyExists;
                        log.LogInformation("[install] op={OperationId} InstallAddonCommand → {Response} addon={AddonName} key={Key} ({Ms} ms)",
                            operationId, installResponse, addonInfo?.AddonName, addonInfo?.AddonKey, watch.ElapsedMilliseconds);

                        await NordvikManager.Services.OperationProgressPublisher.Complete(
                            lobby, player, operationId,
                            alreadyInstalled ? "Addon already installed" : "Addon installed",
                            addonInfo.AddonName);
                        log.LogInformation("[install] op={OperationId} completion sent", operationId);

                        // AlreadyExists means InstallAddonCommandHandler found this addon already
                        // installed and skipped re-processing it entirely (see its own guard) — its
                        // Install hook already ran the first time. Firing it again here would re-run
                        // the addon's install action a second time for no reason.
                        if (lobby != null && !alreadyInstalled)
                        {
                            log.LogInformation("[install] op={OperationId} Install hook → start ({Count} dependencies first)", operationId, addonInfo.InstalledDependencies.Count);
                            // Each marked fired so RunPendingAddonInstallHooksAsync (run on the next
                            // player join) doesn't fire Install a second time.
                            var dbContext = scope.ServiceProvider.GetRequiredService<IDbContext>();
                            await AddonInstallHooks.FireAsync(lobby.ActionProcessingService, gameId, player.Id ?? default, addonInfo, async addonId =>
                            {
                                var installedAddon = await dbContext.Addons.FindAsync(addonId);
                                if (installedAddon != null)
                                {
                                    installedAddon.InstallHookFired = true;
                                    await dbContext.SaveChangesAsync();
                                }
                            });
                            log.LogInformation("[install] op={OperationId} Install hook → done ({Ms} ms)", operationId, watch.ElapsedMilliseconds);
                        }
                        log.LogInformation("[install] op={OperationId} finished, total {Ms} ms", operationId, watch.ElapsedMilliseconds);
                    }
                    catch (Exception ex)
                    {
                        log.LogError(ex, "[install] op={OperationId} FAILED after {Ms} ms", operationId, watch.ElapsedMilliseconds);
                        await NordvikManager.Services.OperationProgressPublisher.Fail(
                            lobby, player, operationId, "Installation failed", ex.Message);
                    }
                }
                catch (Exception ex)
                {
                    // Setup failed, or sending the failure itself did: the player hears nothing.
                    log.LogError(ex, "[install] op={OperationId} background task crashed; the player gets no result", operationId);
                }
            });
        }

        // =========================================================================
        // Legacy / kept for backwards compat
        // =========================================================================

        [ApiRoute("GET", "api/Addon/addons")]
        public async Task<ApiResult> GetAddons(User? user, Guid gameId)
        {
            GetPlayerCommandResponse player = await GetPlayer(user, gameId);

            GetAddonsCommand getAddonsCommand = new GetAddonsCommand()
            {
                GameId = gameId,
                Player = player.Player,
                Flat = true,
            };

            var dto = await mediator.Send(getAddonsCommand);
            return ApiResult.Ok(dto);
        }

        // =========================================================================
        // Cards / Custom panels
        // =========================================================================

        [ApiRoute("GET", "api/Addon/action")]
        public async Task<ApiResult> GetAction(User? user, Guid gameid, Guid id)
        {
            GetPlayerCommandResponse player = await GetPlayer(user, gameid);

            GetActionByIdCommand getActionsCommand = new GetActionByIdCommand()
            {
                GameId = gameid,
                Player = player.Player,
                Id = id
            };

            var (_, dto) = await mediator.Send(getActionsCommand);

            return ApiResult.Ok(dto);
        }

        [ApiRoute("GET", "api/Addon/customPanel")]
        public async Task<ApiResult> GetCustomPanel(User? user, Guid gameId, string uiName)
        {
            GetPlayerCommandResponse player = await GetPlayer(user, gameId);

            GetCardCommand getCardCommand = new GetCardCommand()
            {
                Player = player.Player,
                Name = uiName,
                GameID = gameId
            };

            var dto = await mediator.Send(getCardCommand);

            return ApiResult.Ok(dto);
        }

        [ApiRoute("GET", "api/Addon/customPanels")]
        public async Task<ApiResult> GetCustomPanels(User? user, Guid gameId)
        {
            GetPlayerCommandResponse player = await GetPlayer(user, gameId);

            GetAllCardsCommand getCards = new GetAllCardsCommand()
            {
                Player = player.Player,
                GameId = gameId,
                CustomUis = true,
            };

            var (response, dtos) = await mediator.Send(getCards);

            return ApiResult.Ok(dtos);
        }

        // =========================================================================
        // Query resolver
        // =========================================================================

        public class ResolveQueryRequest
        {
            public string Expression { get; set; }
            public Dictionary<string, object> Variables { get; set; }
        }

        /// <summary>POST addon/resolveQuery — fill in an expression's tokens (%name%, %name.path%, %q:%) as a running action would.</summary>
        [ApiRoute("POST", "api/Addon/resolveQuery")]
        public async Task<ApiResult> ResolveQuery(User? user, Guid gameId, ResolveQueryRequest body)
        {
            if (string.IsNullOrEmpty(body?.Expression))
                return ApiResult.BadRequest(new { error = "expression is required." });

            var player = await GetPlayer(user, gameId);
            if (player?.Player == null)
                return ApiResult.Unauthorized(new { error = "You are not a player in this game." });

            if (player.Player.IsOwner != true &&
                (player.Player.Permission == null || (player.Player.Permission & NordvikManager.Domain.Enums.Permission.Edit) == 0))
                return ApiResult.Forbid();

            var command = new ResolveQueryCommand
            {
                GameId = gameId,
                Player = player.Player,
                Expression = body.Expression,
                Variables = body.Variables ?? new Dictionary<string, object>(),
            };

            var resolved = await mediator.Send(command);
            return ApiResult.Ok(new { result = resolved.Result, unresolved = resolved.Unresolved });
        }

        // =========================================================================
        // Event log
        // =========================================================================

        [ApiRoute("GET", "api/Addon/EventLog")]
        public async Task<ApiResult> GetEventLog(User? user, Guid gameId, string? sinceId)
        {
            var player = await GetPlayer(user, gameId);
            if (player?.Player == null)
                return ApiResult.Unauthorized(new { error = "You are not a player in this game." });

            if (player.Player.IsOwner != true &&
                (player.Player.Permission == null || (player.Player.Permission & NordvikManager.Domain.Enums.Permission.Edit) == 0))
                return ApiResult.Forbid();

            var lobby = lobbyService.GetLobby(gameId);
            if (lobby == null)
                return ApiResult.NotFound(new { error = "Game lobby not found." });

            Guid? sinceGuid = Guid.TryParse(sinceId, out var g) ? g : (Guid?)null;
            return ApiResult.Ok(lobby.EventLog.GetEntries(sinceGuid));
        }

        [ApiRoute("DELETE", "api/Addon/EventLog")]
        public async Task<ApiResult> ClearEventLog(User? user, Guid gameId)
        {
            var player = await GetPlayer(user, gameId);
            if (player?.Player == null)
                return ApiResult.Unauthorized(new { error = "You are not a player in this game." });

            if (player.Player.IsOwner != true &&
                (player.Player.Permission == null || (player.Player.Permission & NordvikManager.Domain.Enums.Permission.Edit) == 0))
                return ApiResult.Forbid();

            var lobby = lobbyService.GetLobby(gameId);
            if (lobby == null)
                return ApiResult.NotFound(new { error = "Game lobby not found." });

            lobby.EventLog.Clear();
            return ApiResult.Ok(new { cleared = true });
        }

        // =========================================================================
        // Helpers
        // =========================================================================

        private async Task<GetPlayerCommandResponse> GetPlayer(User? user, Guid gameId)
        {
            var currentUser = user;

            GetPlayerCommand playerCmd = new GetPlayerCommand();
            playerCmd.GameID = gameId;
            playerCmd.User = currentUser;

            var player = await mediator.Send(playerCmd);
            return player;
        }
    }

}
