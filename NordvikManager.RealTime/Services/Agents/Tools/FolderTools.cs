using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.TreeEntry.EnsureFolderPath;
using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.Services;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    // Folders for AIs: making, renaming, moving and removing the folders of a panel (Cards,
    // Templates, Materials, Maps, Playlists...), and moving things into them, as dragging in the
    // panel does. Through the lobby's tree_* commands (open panels follow), with their checks:
    // folders are for who runs the game.

    internal static class AgentFolderPanels
    {
        public static readonly Dictionary<string, string> Trees = new(StringComparer.OrdinalIgnoreCase)
        {
            ["cards"] = TreeEntryTypes.Card,
            ["templates"] = TreeEntryTypes.CardTemplate,
            ["views"] = TreeEntryTypes.CustomView,
            ["materials"] = AgentFolders.Materials,
            ["maps"] = AgentFolders.Maps,
            ["playlists"] = TreeEntryTypes.Playlist,
            ["soundboards"] = TreeEntryTypes.Soundboard,
        };

        public const string PanelHelp = "cards, templates, views, materials, maps, playlists or soundboards.";

        public static (string Panel, string EntryType) Panel(JsonElement args)
        {
            var panel = AgentArgs.String(args, "panel")?.Trim();
            if (panel == null || !Trees.TryGetValue(panel, out var entryType))
                throw new AgentToolException("\"panel\" is one of: " + PanelHelp);
            return (panel.ToLowerInvariant(), entryType);
        }

        /// <summary>Moves a tree entry (an item's, or a folder) to the end of a folder, or of the top level.</summary>
        public static Task MoveAsync(AgentToolContext context, TreeEntryDto entry, Guid? folderId) =>
            context.RunCommandAsync(WebSocketCommandNames.TreeUpdate, new JObject
            {
                ["id"] = entry.Id.ToString(),
                ["parentId"] = folderId?.ToString(),
                ["next"] = null,
            });
    }

    public sealed class CreateFolderTool : IAgentTool
    {
        public string Name => "create_folder";
        public string Description =>
            "Makes a folder in a panel (" + AgentFolderPanels.PanelHelp + "), e.g. { panel: \"cards\", path: \"NPCs/Villagers\" }: " +
            "the folders on the path are made where missing. Move things into it with move_to_folder. Only who runs the game.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("panel", "string", AgentFolderPanels.PanelHelp, true),
            ("path", "string", "The folder, as a path: \"NPCs\" or \"NPCs/Villagers\".", true));
        public bool ReadOnly => false;
        public bool ChangesGame => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var (panel, entryType) = AgentFolderPanels.Panel(args);
            var path = AgentFolders.Normalize(AgentArgs.String(args, "path"));
            if (path.Length == 0)
                throw new AgentToolException("Give the folder's \"path\", e.g. \"NPCs/Villagers\".");
            var lobby = context.Lobby ?? throw new AgentToolException("The game isn't running: the GM has to start a session first.");

            List<TreeEntryDto> created;
            try
            {
                (_, created) = await context.Mediator.Send(new EnsureFolderPathCommand
                {
                    GameID = context.GameId,
                    Player = context.Call.Actor,
                    EntryType = entryType,
                    Path = path,
                });
            }
            catch (NordvikManager.Application.Exceptions.PermissionException)
            {
                throw new AgentToolException("Only who runs the game (the GM, co-GMs) makes folders.");
            }

            if (created.Count > 0)
            {
                // Open panels of this tree reload it for entries they don't know (as the Create Card step does).
                var entries = JArray.FromObject(created, Newtonsoft.Json.JsonSerializer.Create(new Newtonsoft.Json.JsonSerializerSettings
                {
                    ContractResolver = new Newtonsoft.Json.Serialization.CamelCasePropertyNamesContractResolver(),
                }));
                entries.Add(new JObject { ["entryType"] = entryType });
                await lobby.HandlePostCommand(context.Call.Actor, new WebSockets.WebSocketCommand
                {
                    Command = WebSocketCommandNames.TreeAdd,
                    Data = entries,
                    Result = WebSocketCommandNames.ResultOk,
                });
            }

            return AgentToolResult.Json(new { panel, folder = path, created = created.Count });
        }
    }

    public sealed class MoveToFolderTool : IAgentTool
    {
        public const int MaxItems = 50;

        public string Name => "move_to_folder";
        public string Description =>
            "Moves cards, templates, materials, maps, playlists... (by id) into a folder of their panel, or to the top level " +
            "with folder \"/\", e.g. { panel: \"cards\", ids: [\"...\"], folder: \"NPCs/Villagers\" }. The folder must exist " +
            "(create_folder). To move a folder itself, use update_folder.";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentArgs.Schema(
                    ("panel", "string", AgentFolderPanels.PanelHelp, true),
                    ("folder", "string", "The folder's path, or \"/\" for the top level.", true));
                schema["properties"]!.AsObject()["ids"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject { ["type"] = "string" },
                    ["description"] = $"The ids of what to move (up to {MaxItems}).",
                };
                schema["required"]!.AsArray().Add("ids");
                return schema;
            }
        }
        public bool ReadOnly => false;
        public bool ChangesGame => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var (panel, entryType) = AgentFolderPanels.Panel(args);
            var ids = new List<Guid>();
            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("ids", out var given) && given.ValueKind == JsonValueKind.Array)
                foreach (var item in given.EnumerateArray())
                    ids.Add(item.ValueKind == JsonValueKind.String && Guid.TryParse(item.GetString(), out var id)
                        ? id
                        : throw new AgentToolException($"\"ids\" holds ids: \"{AgentJson.Clip(item.ToString(), 60)}\" isn't one."));
            if (ids.Count == 0)
                throw new AgentToolException("\"ids\": the ids of what to move.");
            if (ids.Count > MaxItems)
                throw new AgentToolException($"At most {MaxItems} at a time.");

            var folders = await AgentFolders.LoadAsync(context, entryType);
            var folderArg = AgentArgs.String(args, "folder")?.Trim();
            var top = folderArg == "/";
            var target = top ? null : folders.RequireFolder(folderArg);

            var missing = ids.Where(id => folders.EntryOf(id) == null).ToList();
            if (missing.Count > 0)
                throw new AgentToolException($"Not in the {panel} panel (or not yours to see): {string.Join(", ", missing)}.");

            foreach (var id in ids.Distinct())
                await AgentFolderPanels.MoveAsync(context, folders.EntryOf(id)!, target?.Id);

            return AgentToolResult.Json(new { moved = ids.Distinct().Count(), folder = top ? "/" : AgentFolders.Normalize(folderArg) });
        }
    }

    public sealed class UpdateFolderTool : IAgentTool
    {
        public string Name => "update_folder";
        public string Description =>
            "Renames a folder of a panel, or moves it (with what's in it) into another folder, or to the top level with " +
            "moveTo \"/\": e.g. { panel: \"cards\", path: \"NPCs\", name: \"People\" }. Only who runs the game.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("panel", "string", AgentFolderPanels.PanelHelp, true),
            ("path", "string", "The folder's path now.", true),
            ("name", "string", "Its new name.", false),
            ("moveTo", "string", "The folder to move it into (a path), or \"/\" for the top level.", false));
        public bool ReadOnly => false;
        public bool ChangesGame => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var (_, entryType) = AgentFolderPanels.Panel(args);
            var folders = await AgentFolders.LoadAsync(context, entryType);
            var path = AgentFolders.Normalize(AgentArgs.String(args, "path"));
            var folder = folders.RequireFolder(path);
            var name = AgentArgs.String(args, "name")?.Trim();
            var moveTo = AgentArgs.String(args, "moveTo")?.Trim();
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(moveTo))
                throw new AgentToolException("Give a new \"name\", a folder to \"moveTo\", or both.");
            if (name != null && name.Contains('/'))
                throw new AgentToolException("A folder's name can't hold \"/\" (that separates folders in a path).");

            if (!string.IsNullOrEmpty(name))
            {
                // Same place: only the name changes.
                await context.RunCommandAsync(WebSocketCommandNames.TreeUpdate, new JObject
                {
                    ["id"] = folder.Id.ToString(),
                    ["name"] = name,
                    ["parentId"] = folder.ParentId?.ToString(),
                    ["next"] = folder.Next?.ToString(),
                });
            }

            var newPath = path.Contains('/') && !string.IsNullOrEmpty(name) ? path[..path.LastIndexOf('/')] + "/" + name : name ?? path;
            if (!string.IsNullOrEmpty(moveTo))
            {
                Guid? into = null;
                if (moveTo != "/")
                {
                    var target = AgentFolders.Normalize(moveTo);
                    if (target.Equals(path, StringComparison.OrdinalIgnoreCase) || target.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase))
                        throw new AgentToolException("A folder can't go into itself or one of its own subfolders.");
                    into = folders.RequireFolder(target).Id;
                }
                await AgentFolderPanels.MoveAsync(context, folder, into);
                var leaf = newPath.Contains('/') ? newPath[(newPath.LastIndexOf('/') + 1)..] : newPath;
                newPath = into == null ? leaf : AgentFolders.Normalize(moveTo) + "/" + leaf;
            }

            return AgentToolResult.Json(new { folder = newPath });
        }
    }

    public sealed class DeleteFolderTool : IAgentTool
    {
        public string Name => "delete_folder";
        public string Description =>
            "Removes an empty folder of a panel (move what's in it out first, with move_to_folder or update_folder). " +
            "Only who runs the game.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("panel", "string", AgentFolderPanels.PanelHelp, true),
            ("path", "string", "The folder's path.", true));
        public bool ReadOnly => false;
        public bool ChangesGame => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var (_, entryType) = AgentFolderPanels.Panel(args);
            var folders = await AgentFolders.LoadAsync(context, entryType);
            var path = AgentFolders.Normalize(AgentArgs.String(args, "path"));
            var folder = folders.RequireFolder(path);
            if (folders.Folders.Any(f => f.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)) || folders.HasItemsIn(path))
                throw new AgentToolException($"\"{path}\" isn't empty: move what's in it out first.");

            await context.RunCommandAsync(WebSocketCommandNames.TreeRemove, new JValue(folder.Id.ToString()));
            return AgentToolResult.Json(new { deleted = path });
        }
    }
}
