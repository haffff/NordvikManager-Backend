using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using NordvikManager.Application.Commands.TreeEntry.GetTreeEntries;
using NordvikManager.Application.DataTransferObjects;

namespace NordvikManager.Services.Agents.Tools
{
    /// <summary>
    /// The folders a panel's list is sorted into (cards, templates, materials, maps, playlists...),
    /// as the actor sees them in that panel (GetTreeEntries: a player who doesn't run the game
    /// gets only the folders on the way to what they can see). An item's folder is a path,
    /// "Monsters/Undead"; one in no folder has none.
    /// </summary>
    internal sealed class AgentFolders
    {
        /// <summary>The tree of the Materials panel (its entries' type).</summary>
        public const string Materials = "ResourceModel";
        /// <summary>The tree of the map selector.</summary>
        public const string Maps = "MapModel";

        public const string ArgName = "folder";
        public const string ArgHelp =
            "Only what's in this folder or its subfolders, as a path like \"Monsters/Undead\" (case ignored); \"/\" for what's in no folder.";

        private readonly Dictionary<Guid, string> pathOfTarget = new();
        private readonly Dictionary<string, TreeEntryDto> folderByPath = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Guid, TreeEntryDto> entryOfTarget = new();

        /// <summary>The tree's type (one of TreeEntryTypes, or Materials/Maps here).</summary>
        public string EntryType { get; }

        /// <summary>Every folder's path, empty ones too, in order.</summary>
        public List<string> Folders { get; } = new();

        public static async Task<AgentFolders> LoadAsync(AgentToolContext context, string entryType)
        {
            var entries = await context.Mediator.Send(new GetTreeEntriesCommand
            {
                GameId = context.GameId,
                PlayerId = context.ActorId,
                EntityType = entryType,
            }) ?? new List<TreeEntryDto>();
            return new AgentFolders(entryType, entries);
        }

        private AgentFolders(string entryType, List<TreeEntryDto> entries)
        {
            EntryType = entryType;
            var byId = entries.Where(e => e.Id.HasValue).GroupBy(e => e.Id!.Value).ToDictionary(g => g.Key, g => g.First());

            string? PathOf(Guid? folderId)
            {
                var names = new List<string>();
                // A broken tree (a loop, a missing parent) stops the walk rather than hanging it.
                for (var depth = 0; folderId.HasValue && byId.TryGetValue(folderId.Value, out var folder) && depth < 64; depth++)
                {
                    names.Add(folder.Name ?? "");
                    folderId = folder.ParentId;
                }
                names.Reverse();
                return names.Count == 0 ? null : string.Join("/", names);
            }

            foreach (var entry in entries)
            {
                if (entry.IsFolder == true)
                {
                    if (entry.Id is { } id && PathOf(id) is { } path)
                    {
                        Folders.Add(path);
                        folderByPath.TryAdd(path, entry);
                    }
                }
                else if (entry.TargetId is { } target)
                {
                    entryOfTarget.TryAdd(target, entry);
                    if (PathOf(entry.ParentId) is { } path)
                        pathOfTarget[target] = path;
                }
            }
            Folders.Sort(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>A folder's entry by its path ("A/B", slashes around it ignored); null when there's none.</summary>
        public TreeEntryDto? Folder(string? path) =>
            Normalize(path) is { Length: > 0 } p && folderByPath.TryGetValue(p, out var folder) ? folder : null;

        /// <summary>The folder at that path, or an error naming the folders there are.</summary>
        public TreeEntryDto RequireFolder(string? path) =>
            Folder(path) ?? throw new AgentToolException(Folders.Count == 0
                ? $"There is no folder \"{AgentJson.Clip(path, 100)}\": this panel has no folders yet."
                : $"There is no folder \"{AgentJson.Clip(path, 100)}\". The folders: {AgentJson.Clip(string.Join(", ", Folders), 1500)}.");

        /// <summary>An item's own entry in this tree (by the card, material... it stands for).</summary>
        public TreeEntryDto? EntryOf(Guid target) => entryOfTarget.TryGetValue(target, out var entry) ? entry : null;

        /// <summary>A folder path as written: blanks and slashes around each name dropped.</summary>
        public static string Normalize(string? path) =>
            string.Join("/", (path ?? "").Split('/').Select(n => n.Trim()).Where(n => n.Length > 0));

        /// <summary>Whether anything (not a folder) the actor sees is right in that folder.</summary>
        public bool HasItemsIn(string path) =>
            pathOfTarget.Values.Any(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));

        /// <summary>The item's folder path; null when it's in none.</summary>
        public string? Of(Guid? targetId) =>
            targetId is { } id && pathOfTarget.TryGetValue(id, out var path) ? path : null;

        /// <summary>
        /// A filter from the tool's "folder" argument: everything when it's not given, what's in no
        /// folder for "/", else what's in that folder or below it.
        /// </summary>
        public Func<Guid?, bool> Filter(JsonElement args)
        {
            var wanted = AgentArgs.String(args, ArgName)?.Trim();
            if (string.IsNullOrEmpty(wanted))
                return _ => true;
            if (wanted == "/")
                return id => Of(id) == null;

            wanted = wanted.Trim('/');
            if (!Folders.Any(f => f.Equals(wanted, StringComparison.OrdinalIgnoreCase)))
                throw new AgentToolException(Folders.Count == 0
                    ? $"There is no folder \"{AgentJson.Clip(wanted, 100)}\": nothing here is in a folder."
                    : $"There is no folder \"{AgentJson.Clip(wanted, 100)}\". The folders: {AgentJson.Clip(string.Join(", ", Folders), 1500)}.");
            return id => Of(id) is { } path
                && (path.Equals(wanted, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(wanted + "/", StringComparison.OrdinalIgnoreCase));
        }
    }
}
