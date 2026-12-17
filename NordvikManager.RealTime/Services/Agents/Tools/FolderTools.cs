using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    // Folders for AIs: making, renaming, moving and removing the folders of a panel (Cards,
    // Templates, Materials, Maps, Playlists...), and moving things into them, as dragging in the
    // panel does. What changes is IFolderService's (shared with the Folder step); folders are for
    // who runs the game (RunsGameOnly).

    internal static class AgentFolderPanels
    {
        public static IReadOnlyDictionary<string, string> Trees => FolderPanels.Trees;

        public const string PanelHelp = FolderPanels.Help;

        public static (string Panel, string EntryType) Panel(JsonElement args)
        {
            var panel = AgentArgs.String(args, "panel")?.Trim();
            return FolderPanels.EntryType(panel) is { } entryType
                ? (panel!.ToLowerInvariant(), entryType)
                : throw new AgentToolException("\"panel\" is one of: " + PanelHelp);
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

    public sealed class FoldersTool : IAgentTool
    {
        private static readonly Dictionary<string, Func<IFolderService, AgentToolContext, JsonElement, Task<AgentToolResult>>> Ops = new(StringComparer.OrdinalIgnoreCase)
        {
            ["create"] = CreateFolder.RunAsync,
            ["file"] = MoveToFolder.RunAsync,
            ["update"] = UpdateFolder.RunAsync,
            ["delete"] = DeleteFolder.RunAsync,
        };

        private readonly IFolderService folders;

        public FoldersTool(IFolderService folders) => this.folders = folders;

        public string Name => "folders";
        public bool RunsGameOnly => true;
        public bool ChangesGame => true;
        public bool ReadOnly => false;
        public string Description =>
            "Organises a panel's folders (the list tools show each item's folder). op: \"create\" a folder (path; missing " +
            "parents too); \"file\" items into one (ids, folder; \"/\" for the top level); \"update\" a folder (path, then a new " +
            "name and/or moveTo another folder or \"/\"); \"delete\" an empty folder (path). " +
            "E.g. { op: \"file\", panel: \"cards\", ids: [\"...\"], folder: \"NPCs/Villagers\" }.";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentArgs.Schema(
                    ("op", "string", "create, file, update or delete.", true),
                    ("panel", "string", AgentFolderPanels.PanelHelp, true),
                    ("path", "string", "The folder, as a path: \"NPCs/Villagers\" (create, update, delete).", false),
                    ("folder", "string", "file: the folder to put them in, or \"/\".", false),
                    ("name", "string", "update: its new name.", false),
                    ("moveTo", "string", "update: the folder to move it into, or \"/\".", false));
                schema["properties"]!.AsObject()["ids"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject { ["type"] = "string" },
                    ["description"] = $"file: the ids of what to move (up to {MoveToFolder.MaxItems}).",
                };
                return schema;
            }
        }

        public Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var op = AgentArgs.RequiredString(args, "op").Trim();
            return Ops.TryGetValue(op, out var run)
                ? run(folders, context, args)
                : throw new AgentToolException("\"op\" is one of: create, file, update, delete.");
        }
    }

    internal static class CreateFolder
    {
        public static async Task<AgentToolResult> RunAsync(IFolderService folders, AgentToolContext context, JsonElement args)
        {
            var (panel, entryType) = AgentFolderPanels.Panel(args);
            var path = AgentFolders.Normalize(AgentArgs.String(args, "path"));
            if (path.Length == 0)
                throw new AgentToolException("Give the folder's \"path\", e.g. \"NPCs/Villagers\".");
            var (_, created) = await folders.CreateAsync(context.Game, entryType, path);
            return AgentToolResult.Json(new { panel, folder = path, created });
        }
    }

    internal static class MoveToFolder
    {
        public const int MaxItems = 50;

        public static async Task<AgentToolResult> RunAsync(IFolderService folders, AgentToolContext context, JsonElement args)
        {
            var (_, entryType) = AgentFolderPanels.Panel(args);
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
            var folderArg = AgentArgs.String(args, "folder")?.Trim();
            if (string.IsNullOrEmpty(folderArg))
                throw new AgentToolException("\"folder\": the folder to put them in, or \"/\" for the top level.");

            var moved = await folders.FileAsync(context.Game, entryType, ids, folderArg);
            return AgentToolResult.Json(new { moved, folder = folderArg == "/" ? "/" : AgentFolders.Normalize(folderArg) });
        }
    }

    internal static class UpdateFolder
    {
        public static async Task<AgentToolResult> RunAsync(IFolderService folders, AgentToolContext context, JsonElement args)
        {
            var (_, entryType) = AgentFolderPanels.Panel(args);
            var folder = await folders.UpdateAsync(context.Game, entryType, AgentArgs.String(args, "path") ?? "",
                AgentArgs.String(args, "name"), AgentArgs.String(args, "moveTo"));
            return AgentToolResult.Json(new { folder });
        }
    }

    internal static class DeleteFolder
    {
        public static async Task<AgentToolResult> RunAsync(IFolderService folders, AgentToolContext context, JsonElement args)
        {
            var (_, entryType) = AgentFolderPanels.Panel(args);
            var path = AgentFolders.Normalize(AgentArgs.String(args, "path"));
            await folders.DeleteAsync(context.Game, entryType, path);
            return AgentToolResult.Json(new { deleted = path });
        }
    }
}
