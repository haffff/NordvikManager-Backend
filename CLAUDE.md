# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Build, Test & Run

```bash
dotnet build                                                          # Build solution
dotnet run --project NordvikManager                               # Run API (http://localhost:8213)

dotnet test                                                           # Run all tests
dotnet test NordvikManager.Tests                                  # Integration/controller tests only
dotnet test NordvikManager.Application.UnitTests                  # Unit tests only
dotnet test --filter "Name~GetGames_ReturnsOk"                        # Single test by name
dotnet test --filter "ClassName=GameListControllerTests"              # Single test class
```

Release builds: `dotnet publish NordvikManager/NordvikManager.csproj -c Release -r win-x64 -o <dir>` (never the `.sln`, that drags the test projects in). With a RID the csproj makes one self-contained, untrimmed single-file exe; the folder holds only it, `appsettings.json`, `wwwroot/` and `BuiltInAddons/`, and `data/` appears on first start. Outside Development, `Program.Main` switches the current folder to the exe's folder (`Hosting/AppRoot.cs`), so every relative path in appsettings resolves next to the exe however it was started.

The console is the GM's UI (`Hosting/`): outside Development it shows only warnings plus a startup banner (`StartupBanner`: addresses, Central reachability, data/log folders), opens the browser (`BrowserLauncher`; off with `--no-browser` or `"OpenBrowser": false`), writes the full log to `data/logs/nordvik-<date>.log` (`FileLoggerProvider`), and a failed start prints a plain-language reason (`FatalErrorMessage`) and waits for Enter. Never print secrets to the console.

Frontend (separate repo) can be placed as a build in `wwwroot/` or run via `npm start` from the [frontend repo](https://github.com/haffff/NordvikManagerFrontEnd).

## Architecture

Clean Architecture with CQRS. Dependency flow is strictly one-directional:

```
NordvikManager (API/Presentation: ASP.NET Core host, controllers, SIPSorcery; picks the adapters below)
    → NordvikManager.Infrastructure.Imaging  (adapter: SkiaSharp thumbnails — native host only)
    → NordvikManager.Infrastructure.MySql  (adapter: MySQL provider — native host only)
    → NordvikManager.Api  (REST endpoints without ASP.NET Core: the controllers' logic, ApiRouter)
    → NordvikManager.RealTime  (lobby, WebSocket-command handlers, action engine, WebRTC session + signaling)
    → NordvikManager.Application  (commands, handlers, DTOs, services)
    → NordvikManager.Infrastructure  (EF Core DbContexts, repos, HTTP clients)
    → NordvikManager.Domain  (entities, interfaces, enums — no external deps)
```

`NordvikManager.RealTime` is a plain `Microsoft.NET.Sdk` library with no ASP.NET Core and no SIPSorcery, so a browser-wasm GM host can reference it too. Keep it that way: anything needing ASP.NET Core (`HttpContext`, `IFormFile`, middleware, controllers) or a native WebRTC stack goes in `NordvikManager`. It keeps the `NordvikManager.*` namespaces it had before it was split out. WebRTC is reached through `IPeerConnectionFactory` (`WebRTC/IPeerConnection.cs`); the native server registers `SipsorceryPeerConnectionFactory`, a browser-wasm host `BrowserPeerConnectionFactory` (`NordvikManager.Wasm.WebRtc`: the browser's own RTCPeerConnection through `JsBrowserRtc` + `Interop/nordvik-webrtc.js`; unit-tested with a fake `IBrowserRtc`, checked in a real browser by `NordvikManager.Wasm.WebRtc.BrowserCheck`, which is outside the solution). The browser-wasm GM host is `NordvikManager.Wasm.Hosting` (`WasmHost`: the composition, in the solution, `WasmHostTests`) started by `NordvikManager.Wasm.Host` (browser-wasm, outside the solution: .NET in a dedicated worker with the games in a SQLite file on OPFS, read and written in place through `opfs-fs.js`, and its file storage on OPFS too (`BrowserFileStorage`, an `IFileStorageProvider` over `IBrowserFiles` → `opfs-files.js`); the page keeps the GM's UI and the `RTCPeerConnection`s, which the worker reaches through a message bridge; a page starts it with `host.js`, as the frontend's host build does (the full GM app with this backend in its tab, at Central's `/client/host/`); `?selfcheck`; see its README). A JS file the host deploys goes in its `WasmExtraFilesToDeploy` (an input of the bundle step: a change to it alone is deployed). In browser-wasm, reflection-based `System.Text.Json` is off by default: the shared layers use it, so a wasm host sets `<JsonSerializerIsReflectionEnabledByDefault>true</JsonSerializerIsReflectionEnabledByDefault>` (the browser check does); code meant only for wasm uses source-generated contexts. `RealTimeLayerModule.Register` (called by `Startup` and the wasm host) registers the shared real-time services and finds `IWebSocketHandler`s and `IActionStepDefinition`s by scanning the RealTime assembly (`StartupDiscoveryTests` guards it); each host adds its own WebRTC stack, REST dispatcher and Central token refresh.

RealTime, Application, Infrastructure and Domain are what a browser-wasm host reaches, so none of them may reference ASP.NET Core, SIPSorcery, MySQL or SkiaSharp (`SharedAssemblyReferencesTests` guards it). The host brings those: `InfrastructureLayerModule.Register` takes the database used when `UseSqlite` is off (the native server passes `MySqlDatabase.Use` from `NordvikManager.Infrastructure.MySql`), and thumbnails go through `IThumbnailGenerator` (the native server registers `SkiaThumbnailGenerator` before `ApplicationLayerModule.Register`, which otherwise adds a no-thumbnails default that serves images at full size).

Two test projects: `NordvikManager.Tests` (controller/integration) and `NordvikManager.Application.UnitTests` (handler unit tests).

**Layer rules — strictly enforced:**
- `IDbContext` and EF Core queries belong ONLY in `NordvikManager.Application` command handlers (via `HandlerBase`). Never resolve or query `IDbContext` directly in `NordvikManager` or `NordvikManager.RealTime` (controllers, WebRTC dispatchers, WebSocket handlers, services).
- The UI/Presentation layer (`NordvikManager`) dispatches MediatR commands and reads DTOs — it never touches the database directly.
- When you need a new DB operation in a dispatcher or controller, create a Command + Handler pair in `Application/Commands/` and call `mediator.Send()`.

## Shared REST endpoints (NordvikManager.Api)

A browser-wasm GM host has no ASP.NET Core, so the REST requests players tunnel over the data channel are answered there by `ApiRouter` from shared endpoint classes (`NordvikManager.Api/Endpoints/`), instead of replaying them through the ASP.NET pipeline as the native server does. A controller moved to this pattern keeps its routes and attributes and only delegates: `(await endpoints.X(CurrentUser, ...)).ToActionResult()`. The endpoint method has the action's logic, returns `ApiResult` (`Ok`, `Unauthorized`, ... mapped by `ToActionResult` to the same MVC result types) and carries `[ApiRoute("GET", "api/Controller/Action")]`; a `User` parameter is the caller, simple parameters bind from the query (route values first; `[Required]` → 400), one complex one from the JSON body (`[ApiBody]` for a simple type from the body), `[ApiService]` from the services. An endpoint that needs cookies or the tunnel's game takes an `ApiContext` instead (`ReadCookie`, `SetCookie`, `Refreshed`, `TunnelGameId`): the controller makes it with `HttpContext.ToApiContext()` and answers with `HttpContext.Respond(context, result)`, which writes the cookie changes; a tunnelled request has no cookies and takes none back, as with the native tunnel.

- `ApiJson` is the JSON of both (Startup's `AddJsonOptions` calls `ApiJson.Configure`; `ApiJsonTests`); `ApiExceptions` maps exceptions for both (`HandleExceptionMiddleWare` uses it).
- `ApiRouteCoverageTests`: every controller action has an endpoint with its method and path, and every endpoint is an action's, except the controllers about running a server, listed with why in `ApiNativeOnly` (Backup, Meta, ServerSettings, Update; their logic stays in the controller, and the browser host answers them 501 "only on a GM server"). A server-only action of a shared controller is an endpoint with `[ApiRoute(..., NativeOnly = true)]` (Materials' disk linking). A new controller action needs an endpoint, or a place on that list.
- `ApiResult.File` (raw bytes) is native only: the data channel can't carry it, so clients read `api/materials/resource` through its base64 variant (`ResourceWebRTC`; both tunnels rewrite to it).
- The browser host has fixed server settings (`FixedServerSettingsStore`: constant upload limits, nothing to change).
- `GET api/Host/Info` (`HostEndpoints`) says what kind of host this is (`IHostDescription`: `ServerHostDescription` natively, `BrowserHostDescription` in the browser host) and, for a host without the server features, lists every server-only controller and route with its reason (`ApiNativeOnly`, `[ApiRoute(..., NativeOnly = true, Reason = "...")]`; `ApiRouteCoverageTests` requires the reason) plus the host's own limitations. The reasons and limitations are shown to GMs, so they're written for them. The browser host's answer is pinned in `NordvikManager.Tests/WasmHost/Snapshots/host-info.browser.json` (`UPDATE_HOST_INFO_SNAPSHOT=1` rewrites it): when the browser host changes how it works, update `BrowserHostDescription` in the same change, and Central's user-guide page `docs-site/user-guide/getting-started-gm/browser-version.md` (the same lists, for GMs who haven't started it yet).
- The browser host ships the built-in addons (`NordvikManager/BuiltInAddons/`) in the runtime's filesystem (`WasmFilesToIncludeInFileSystem` → `/BuiltInAddons/`; `AppContext.BaseDirectory` is `/` there), so `BuiltInAddons` finds them unchanged. Its addon registry is its Central (`CentralAddonRepository`: Central's `/api/addons`, and packages Central downloads by key), because its page may only connect to Central's origin. `AddonRepositoryService` (a GM server's) only fails when the registry is actually used, so built-in installs work without one.

## CQRS with MediatR

All business logic lives in command handlers. Every command/handler pair follows this structure:

```csharp
// Command — extends CommandBase<TResponse>
public class AddGameCommand : CommandBase<bool>
{
    [JsonIgnore] public User? User { get; set; }
    [Required] public string Name { get; set; }
}

// Handler — extends HandlerBase<TCommand, TResponse>
internal class AddGameCommandHandler : HandlerBase<AddGameCommand, bool>
{
    public async override Task<bool> Handle(AddGameCommand request, CancellationToken cancellationToken)
    {
        await base.Handle(request, cancellationToken); // resolves dbContext from scope if set
        dbContext.Add(entity);
        dbContext.SaveChanges();
        return true;
    }
}
```

`HandlerBase` provides `dbContext` (IDbContext) and `mapper` (IMapper). Always call `await base.Handle(...)` first.

Handlers are auto-discovered by reflection in `ApplicationLayerModule.cs` — any class ending in `CommandHandler` is registered with MediatR automatically. Controllers dispatch via `_mediator.Send(command)`.

## Domain Entities

All entities implement `IEntity` (has `Guid Id`). Named entities also implement `INamedEntity`. Use Data Annotations for keys:

```csharp
public class GameModel : INamedEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public Guid Id { get; set; }
}
```

## Shared content (Central's content browser)

`api/Content` (`ContentEndpoints`; List, Thumbnail, Pack, Add, MakePack) shows whoever runs the game (owner or co-GM) the images and property packs shared on Central, and adds one as a material or as cards. The plan is Central's `plans/content-browser.md`.
- Central is asked with the caller's own Central login (their cookies; the held tokens in the browser host), so a co-GM connected over the data channel gets `central_login`. Refusals are `{ error, code }`: `not_gm`, `central_login`, `not_trusted` (Central's), `unsupported` (a Central without the feature), `unreachable`, `changed`, `too_big`, `unknown_format`. A refused Central login is never passed on as 401, which would mean the login here.
- Add makes a copy, within the game's upload limits, only when its size and SHA-256 are those of the item. An item already in the game (`ResourceModel.CentralContentId`) isn't added again.
- An image that stays on its owner's host (`Link`) is downloaded from there (`FetchLinkedFileCommand`, held to the rules for actions' requests, https only). When that fails or gives another file, Central is asked for it, which fetches and compares it too and notes what's wrong.
- **Property packs** (`Commands/Card/PropertyPacks/`): names and text values for one template, found in the game by its key. `PropertyPack.Read` refuses anything else in the file, as Central's `propertyPack.js` does: change both. `AddPropertyPackCommand` makes all cards or none, in one save (`AddCardCommand` loads the whole tree for each card), private to the GMs. `MakePropertyPackCommand` leaves out what equals the template, protected values, and ids of this game's files, cards and players. MakePack needs no Central login.
- `Author`, `Licence`, `SourceUrl` and `CentralContentId` on `ResourceModel` are the file's credits (`ResourceCredits`). They go into exports with the file and come back on import; writing other bytes over the material clears them.

## Permissions

Permissions are a bitwise enum: `None, Read, Execute, Control, Edit, Remove, All`.

```csharp
game.SetPermissions(player.Id, Permission.All);
game.ThrowIfNoPermission(playerId, Permission.Edit);  // throws if missing
bool ok = _permissionService.CheckIfHasPermissions(playerId, entity, Permission.Read);
```

## Mapping (Mapperly)

All DTO↔Model mappings are partial methods in `Application/Mapping/AppMapper.cs`, generated at compile time by [Mapperly](https://github.com/riok/mapperly). Handlers use the app's own `IMapper` (`Application/Mapping/IMapper.cs`, `mapper.Map<T>(source)`); lists map item by item, and null lists become empty ones. DTOs live in `Application/DataTransferObjects/`.

- A new pair: add a `private partial TTarget ToDto(TSource source)` / `ToModel(...)` method, plus the pair in `Application.UnitTests/Mapping/MappingSnapshotTests.cs` (then `UPDATE_MAPPING_SNAPSHOTS=1 dotnet test --filter MappingSnapshotTests` and review the new golden file).
- A target member nothing maps to fails the build (`RMG012`): map it (`[MapProperty]`, `[MapPropertyFromSource]`) or ignore it (`[MapperIgnoreTarget]`).
- Navigation properties are declared non-nullable but are null unless loaded: flatten them through a helper (`source.Game?.Id`), not `"Game.Id"`.

AutoMapper (commercial from v15) was replaced by this; the golden files in `Mapping/Snapshots/` pin the behaviour it had. **MediatR is pinned to 11.0.0** (`[11.0.0]` in the csproj files): 13+ is commercial and would need a license per installation, so don't upgrade it.

## AI agents (tools for MCP and the in-game assistant)

AIs act in a game through `IAgentToolCatalog` (`NordvikManager.RealTime/Services/Agents/`): one set of tools (`IAgentTool`, found by reflection like the WebSocket handlers) shared by the MCP endpoint and the in-game assistant.
- **AI is opt-in per game:** two game properties, set by a GM in Settings → Game → AI and off unless "true" (`AiSwitches`, Application): `enableLlms` (any AI: `AgentToolCatalog` refuses every tool call, `AssistantService` every `/ai`, agent tokens can't be made and stop resolving) `enableAiPlayers` (agent players can't be added, offered to drive, or act: tokens as one stop resolving, tools and the assistant refuse to act as one), and `allowAiGameChanges` (the tools marked `IAgentTool.ChangesGame`, the ones that build the game: `AgentToolCatalog` refuses them; mark a new building tool. `set_property` stays a play tool but refuses the game's settings, `UpdateGameSettingsTool.IsSetting`, through `AgentToolContext.GameChangesAllowed`; and `update_action` switches an action off when its hook, filter or steps change, as `create_action` makes them off). `GetGame` returns both (`EnableLlms`, `EnableAiPlayers`); `set_property` never changes them.
- **An AI acts as a player, never as the System player** (it has every right and counts as owner): the user's own player, or an **agent player** (`PlayerModel.IsAgent`), an AI-driven player a GM adds with the `agent_player_add` lobby command (`AddAgentPlayerCommand`; removed with `player_kick`). An agent player has no Central account (no login resolves to it), starts with Read on the game, and gets more through the permission UI like any player. GMs may drive every agent player; `AgentOwnerPlayerId` names one more player who may (`GetDrivablePlayersCommand`). Deleting players releases the agents they drove (`AgentPlayersExtension.ReleaseAgentsOf`).
- **Write tools go through the lobby** (`AgentToolContext.RunCommandAsync` → `GameCall.RunAsync` → `GameLobby.HandleCommand`, which returns the processed command; maps, elements, cards, properties and turn order through the game services the action steps share, see Action steps): the same permission checks, hooks and broadcast as the player's own client. A refusal (`error_*` command) becomes an error result the model reads. Read tools use the same queries as the REST endpoints, with the actor's player. Changes need a running game (a lobby); reads don't.
- **Attribution:** chat sent by a tool (`WebSocketCommand.FromAgent`, server-only) or by an agent player is stored and broadcast with `viaAgent` (`MessageModel.ViaAgent`); ChatHandler overwrites whatever a client sends. Every changing call, and every refusal, goes to the game's event log (category "AI", with origin and who asked).
- **MCP (native server only):** `/mcp` (`NordvikManager/Agents/McpSetup.cs`, the official `ModelContextProtocol.AspNetCore`, Streamable HTTP, stateless) lists and calls the catalog's tools. A user connects their own AI client with an **agent token** (`Authorization: Bearer nmat_…`) made in the game (`api/Agent/tokens`, `AgentEndpoints`, native-only): one game, one player they may drive (`AgentPlayersExtension.DrivableBy`), shown once, stored as SHA-256 (`AgentTokenModel`). The `AgentToken` scheme (`AgentTokenAuthenticationHandler`) resolves it on every request (`ResolveAgentTokenCommand`: revoked, expired, banned user, player no longer theirs → 401); it sets no name claim, so `GetUserIntoItemsMiddleWare` never takes it for a Central login, and the JWT scheme skips `nmat_` headers. `McpOriginGuardMiddleWare` (before authentication) refuses other sites' pages; requests are rate-limited per token. Deleting a game deletes its tokens. `api/Agent/connection` gives the dialog the address to connect to (`Mcp:PublicUrl`, else where the server listens).
- **The server owner's MCP settings** (Application Settings → Server → MCP: `ServerSettings.Mcp`, PUT `api/ServerSettings/mcp`): `Enabled` (default off: opt in, like the game's AI switches) and `GmOnly` (only those who run a game connect AI apps to it). Above the game's switches: `McpAccess.RefusalFor` is checked where a token is made, on every request with one (so tokens stop, and work again once allowed) and for the players offered to act as. `api/Agent/access` tells the AI tab whether the caller may connect, and why not.
- **In-game assistant (`/ai`):** the server owner sets an OpenAI-compatible provider in server settings (`ServerSettings.Assistant`: address, model, key; PUT `api/ServerSettings/assistant`, POST `.../assistant/test`). The key is write-only (the DTO has `HasApiKey`), and a changed address drops it, so a key never goes to another provider. GMs turn it on per game (`AssistantSettingsModel`, `api/Assistant/settings`): who may ask, a daily limit for non-GMs (counted in memory), and an agent player it acts as (else the asker). `ChatHandler` sends `/ai` and `/ai!` to `AssistantService` (RealTime), which checks the question (`PrepareAsync`) and starts the tool loop only once the question is in the chat (`WebSocketCommand.AfterSent`, run at the end of `GameLobby.HandlePostCommand`), so the answer never comes first. The loop (`IChatModelClient`/`OpenAiCompatibleChatClient`, Infrastructure) may make `MaxToolRounds` tool calls in all (calls, not model turns: parallel calls over it are answered "not run"), then posts the answer as the actor with `Verbatim` (never parsed as a command or action): to the asker and the GMs, or to everyone with `/ai!`. A question that got no answer gives its daily question back. If the GM's chosen AI player is gone, `/ai` is refused rather than acting as the asker; removing players clears it (`ReleaseAgentsOf`). Refusals and provider errors go to the asker alone. The browser host can't use it (fixed settings; the `no-ai` limitation). Tested with a scripted model in `AgentToolsScenarioTests.Assistant.cs`.
- A new tool: a class implementing `IAgentTool` in `Services/Agents/Tools/`, snake_case name, an object `InputSchema` (`AgentArgs.Schema`), a description written for the model; arguments through `AgentArgs` (a wrong one throws `AgentToolException` with a message for the model); results small (`AgentJson`, `Clip`). Test it in `NordvikManager.Tests/ActionScenarios/AgentToolsScenarioTests*.cs` (real lobby and handlers; one partial file per area). A tool that deletes or wipes sets `Destructive` (MCP's `destructiveHint`: clients ask first). A tool whose commands need Edit on the game itself sets `RunsGameOnly`. Each tool costs the model context, so MCP's tools/list and the assistant offer only `IAgentToolCatalog.ToolsForAsync(call)`: no game-building tools while the game doesn't allow AI changes, and no `RunsGameOnly` ones for anyone but who runs the game (the catalog refuses those calls too, so such a tool needs no check of its own, nor a sentence saying so). Keep descriptions short: the full list for a GM with changes on is about 11k tokens. A handler answering `NoChange` is no error.
- **Tools that change the game** (part 3): elements and tokens (`create_token` builds as `BuildTokenCommand`/the Spawn Token step), cards, game settings (an allow-list in `UpdateGameSettingsTool`: never the password), maps and battle map views, turn order, actions, layouts. Commands that replace a whole entity (`card_update`, `action_update`) are read first and merged. "The shown map" is the first battle map view's (`AgentMaps.ViewsAsync`, as `ActiveMap`). Layouts (`ILayoutService`, shared with the Layout step) come from a spec or preset through `Services/Agents/Layouts/LayoutBuilder.cs` (binary dock panels and `_contents`, as the frontend's `LayoutCloneHelper` loads them); its panel allow-list (`LayoutBuilder.Panels`) must follow the frontend's `src/helpers/PanelsList.js`. A player's own layout (`PlayerModel.LayoutId`, set by `layout_assign` / `set_default_layout` with `playerId`) is what GetGame sends them as `DefaultLayout`, before the game's default.
- **Map layers:** the AI sees the game's layers (`list_layers`: the built-in map/grid/token and the GM's own from the game's `customLayers` list, read by `AgentLayers`), `list_elements` names each element's layer, and `update_element` takes a layer by name or number. Making, renaming, moving, hiding and removing layers stays with the GM's layer menu: the `custom_layer_*` commands number the layers and move a removed layer's elements, so `set_property`/`delete_property` refuse the raw `customLayers` list.
- **Organising and building content:** folders of any panel (one `folders` tool with an `op`: create, file, update, delete; `FolderTools` over `IFolderService`, through the `tree_*` commands; panel names map to tree entry types in `FolderPanels`), templates (`create_template`, `update_template`, `delete_template` through `template_*`, and `apply_template`, which does what the card's Template tab does; all over `ITemplateService`), text materials (`write_material`, `delete_material`; `AgentMaterialFiles.SaveAsync` is shared with `save_token_file` and announces a replaced material with `resource_update`), shapes and text on a map (`draw_shape`: the fabric objects the Tools panel's Area and Text tools save, styled as `areaStyle`), playback (`control_playlist`, `play_sound`, `stop_sound` through `IPlaybackService`), permissions (`get_permissions`, `set_permissions`) and the event log (`read_event_log`, for who runs the game). Grouping elements is left to the client: the group's fabric geometry (text sizes included) is measured there. The game's stylesheets are `update_game_settings { customStylesheets }` (a JSON array of CSS material ids); `get_guide styling` tells the model how and which colour variables (keep it in step with Central's `user-guide/custom-styling.md`).
- **Guides instead of long descriptions:** a how-to the model needs only for one job goes in `get_guide` (`GuideTools`: topics tokens, styling, layouts, drawing), and the tool's description says "read get_guide <topic> first". Descriptions are sent with every request; a guide only when it's read.
- **Materials and token files:** `list_materials` (the actor's own, or all for who runs the game), `read_material` (text only, in 30 000-character parts), `get_guide tokens` (`TokenFileFormat.Guide` + the schema) and `save_token_file` (checked first, `checkOnly` saves nothing; an existing key needs `replace`). The schema (`Services/Agents/TokenFiles/token.schema.json`, embedded) is a copy of NordvikManager-Addons `schemas/token.json`, as the frontend's `src/tokenTool/token.schema.json` is: change all three together (`TokenFileFormatTests.Schema_IsTheAddonRegistrysOne` compares them when the repositories sit side by side). `TokenFileFormat.Check` turns the library's output into "/path: problem" lines a model can act on. **JsonSchema.Net is pinned to 8.0.5** (`[8.0.5]`): 9+ is under the Open Source Maintenance Fee EULA, so don't upgrade it (a test guards the major version).

## Action steps

Steps (`IActionStepDefinition`, `Services/Implementations/ActionSteps/`, found by reflection) are what addon and GM actions are made of. A step's data class (`ActionBody/Data/`) is its editor form: `[Description]`, `[UIType]`, `[ShowIf]`, `[Options]` (fixed choices), `[VariableOutput]` (`StepDefinitionMetadata` sends them to the editor).
- **One step per kind of thing, with an `Operation`** (`[Options("Create", ...)]`, the fields of each operation behind `[ShowIf("Operation", ...)]`): Map, Battle Map View, Element, Card, Turn Order, Playlist, Material, Folder, Template, Layout, not one step per lobby command. Element Add draws a Shape: the marker shapes, an image (a material, sized in squares, `MapShape.ImageAsync`) or a raw fabric.js object (`custom`, `MapShape.CustomAsync`: needs a "type"; id, map and layer are the step's). `StepOperation` parses the common arguments. A field may carry several `[ShowIf]`s, all of which must hold (Element's `Radius`: Operation Add and a Shape that has one); put the Operation one first, as editors that read only one condition (`ConditionField`) get the first. The catalogue sends them all as `Conditions`. Each operation's output is a field of its own when what it holds differs (Turn Order: `Output` is Add's entry id, `Result` Get's turn order).
- **What a step or an AI tool does to the game is written once, in a game service** (one per kind of thing, as `IPlaybackService`: `IMapService`, `IElementService`, `ICardService`, `IPropertyService`, `ITurnOrderService`, `IFolderService` (over `FolderTree`; panel names in `FolderPanels`), `ITemplateService`, `ILayoutService`; `Services/Interfaces` + `Services/Implementations`, registered in `RealTimeLayerModule.RegisterGameServices`, which the test containers call too). Steps and tools take them in their constructors. Each method takes a `GameCall`, who acts: `GameCall.AsSystem(mediator, lobby)` in a step, `context.Game` (the tool's player) in a tool. Changes go through the lobby (`GameCall.RunAsync`, as the player's client sends them). A wrong input or a refusal throws `GameRefusedException` with a sentence: the action engine names the step before it (`ActionProcessingService.ExecuteStepAsync`: "Map: ..."), `AgentToolCatalog` gives it to the model. Checks in a caller's own words (a step's field names, a tool's argument names) stay in the caller. A new step or tool that overlaps the other side uses the service, or adds the method there.
- **Deletes are confirmed** (`DeleteConfirmation`): a step that deletes (Map, Battle Map View, Element, Card, Material, Folder, Template, Layout) calls `DeleteConfirmation.EnsureAsync` after checking its input and before deleting. The run's state (`DeleteConfirmation.Run`, in the variables under its key, shared with called actions; steps can't forge it) says who answers: the player who started the action (execute_action), else a connected GM. The question is a `request_input` with three buttons; "don't ask again" is stored per player and game for the started action's prefix (`PlayerModel.SkipDeleteConfirmFor`, written only by that answer and the `delete_confirm_*` lobby commands, `DeleteConfirmHandler`, which Player Settings uses). No, no answer or nobody to ask stops the action before the delete. A new deleting step calls it too.
- **Old step types never stop working.** A step folded into another one becomes an entry in `StepAliases` (old type → new type, fields set or renamed; the old class goes): stored actions, released addon packages and `game.step("Old", ...)` in scripts are translated as they run, never rewritten. The catalogue (`api/Addon/StepDefinitions`) sends the table so the editor shows old steps in their new form; `create_action`/`update_action` store the new form. Never remove an alias; `StepAliasesTests` checks every one names a step and its fields. Add a new one to NordvikManager-Addons' `REPLACED_STEPS` (`scripts/validate-registry.mjs`) too, which warns about registry addons still using the old type, and to Central's "Replaced steps" table (`addon-guide/actions/steps.md`).

## Dependency Injection

Register new services in `ApplicationLayerModule.Register()` or `InfrastructureLayerModule.Register()`. WebSocket handlers and action step classes are auto-discovered via reflection — any class implementing `IWebSocketHandler` is registered automatically.

Use `AddScoped` for per-request, `AddSingleton` for cached/static data, `AddTransient` for lightweight per-instantiation.

## Authentication

JWT tokens are stored in **cookies** (not Authorization headers). The `OnMessageReceived` handler in Startup extracts the token from the request cookie. JWT secret is auto-generated at startup if not set in config.

**Central session.** Each game has a Central session (`Games.CentralSessionId`). `Services/CentralSessionSync.cs` keeps it in step on every session start: it creates one when the game has none, re-sends the listing including the game password otherwise, and creates a new one when Central answers that the session is gone (Central expires sessions whose GM stays away for `SESSION_EXPIRY_DAYS`). Only the game's GM or the local admin may create or replace it: whoever creates it owns it on Central and may connect to signaling as GM. Starting a session also joins the starting user to it on Central (`JoinSessionAsync`), because Central signaling admits only the owner and members as players. Deleting a game deletes its Central session. The WebRTC data channel refuses banned users (`CheckUserBannedCommand`) before resolving or auto-creating the player.

## Database

Controlled by `"UseSqlite": true` in appsettings. SQLite (`data.db`) is the default/primary path; MySQL is available as a production alternative (its provider is the `NordvikManager.Infrastructure.MySql` adapter, which `Startup` passes to `InfrastructureLayerModule.Register`). There is a single DbContext, `DndOneContext` (in `NordvikManager.Infrastructure/Data/Contexts/BattleMapContext.cs`).

**SQLite uses real EF Core Migrations** (`NordvikManager.Infrastructure/Migrations/`), applied automatically via `Database.Migrate()` once at startup (`Startup.Configure`). **Any change to an entity in `NordvikManager.Domain` needs a new migration before it reaches anyone's database** — schema changes no longer get picked up by just editing the model:

```bash
# from the repo root — dotnet-ef is a local tool (dotnet-tools.json), no global install needed
dotnet ef migrations add <DescriptiveName> --project NordvikManager.Infrastructure/NordvikManager.Infrastructure.csproj --startup-project NordvikManager/NordvikManager.csproj --context DndOneContext
```
Commit the generated files under `Migrations/`. Never hand-edit the database schema directly (no more ad-hoc `ALTER TABLE` shims) — always go through a migration.

**MySQL does not have migrations yet** — it still uses `Database.EnsureCreated()` (schema-from-model, never alters an existing table). At startup `MySqlSchemaUpgrade.AddMissing` (`NordvikManager.Infrastructure.MySql`) adds the tables, columns and indexes the model has and an existing MySQL database lacks: additive changes (a new entity, a new column) need nothing more, but a rename, a type change or a removal does. Giving two relational providers real migrations in one assembly needs a separate migrations assembly/history table per provider, and that couldn't be verified without a live MySQL server. If MySQL sees real production use, that's the next piece to build — don't add MySQL migrations into the same `Migrations/` folder as SQLite's (a single migration-history scan can't tell which provider a migration belongs to).

The InMemory provider (unit tests, see `HandlerTestBase`) has no migrations support at all and keeps using `EnsureCreated()` — this is intentional and doesn't need touching when adding migrations.

Key appsettings entries:
- `FrontUrls:Client` — CORS origin (default `http://localhost:3000`)
- `JWT:ValidIssuer`, `JWT:ValidAudience`, `JWT:ExpireTime`
- `ConnectionStrings:DBData`
- `InitialAdminPassword` — seeded admin password on first run
- `AddonsConfiguration:MainRepository` — addon registry URL
- `Mcp:PublicUrl` — the address others reach this server at, shown by the Connect an AI dialog (`api/Agent/connection`, `McpConnection`); unset: the addresses it listens on

## Protocol version

`NordvikManager/WebRTC/ProtocolVersion.cs` (`ProtocolVersion.Current`) is the player↔backend protocol number, sent to the Central Server in the GM's signaling `authenticate`. Central rejects backends below its `MIN_GM_PROTOCOL` (surfaced as `SignalingAuthException` → 409 `{ error }` from session start), and players are switched to the frozen player build for this number. Bump it only for changes an older player client can't handle, together with the frontend's `src/protocol.json` (CI checks they match).

## Traffic recording

A GM can record a game's data channel traffic to see what uses the bandwidth (the debug console's Traffic tab; `api/Traffic`, start/stop/reset, `TrafficEndpoints`, for who runs the game). `WebRTC/Traffic/`: one `TrafficMeter` per game (`ITrafficMeters`), in memory only, off until started: then each message is counted by kind (a command by name, a tunnelled REST route with ids as `{id}`, heartbeats), direction and player, with the busiest 1 and 5 seconds. Only names and UTF-8 sizes, never contents. Each data channel connection has a `TrafficTap` (set where `WebRTCSessionService` makes the `WebRTCPlayerConnection`), which remembers a request's route until its api-response goes out. A new way of sending to a player that skips `SendMessageToPlayer` should call the tap too (as the heartbeat reply does).

## Testing Conventions

- Test method naming: `MethodName_ExpectedResult_Condition`
- Controller tests instantiate the real controller with mocked `IMediator` (Moq)
- Handler unit tests use EF Core InMemory database
- Use factory helpers like `SomePlayer()`, `AdminUser()` for test data setup

## Adding a New Feature (Checklist)

1. Entity model in `Domain/Entities/` implementing `IEntity` or `INamedEntity`
2. Command + Handler pair in `Application/Commands/{Feature}/`
3. DTO in `Application/DataTransferObjects/` + mapping in `Mapping/AppMapper.cs` (and its snapshot pair)
4. Controller action in `NordvikManager/Controllers/` dispatching via `_mediator.Send()`. For a controller already moved to shared endpoints (see below), the logic goes in its `NordvikManager.Api/Endpoints/*Endpoints` method with an `[ApiRoute]`, and the action only delegates
5. Tests in `Application.UnitTests/Commands/` (handler) and `NordvikManager.Tests/Controllers/` (controller)
