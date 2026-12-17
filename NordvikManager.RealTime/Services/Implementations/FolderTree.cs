using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MediatR;
using NordvikManager.Application.Commands.TreeEntry.GetTreeEntries;
using NordvikManager.Application.DataTransferObjects;

namespace NordvikManager.Services.Implementations
{
    /// <summary>
    /// The folders a panel's list is sorted into (cards, templates, materials, maps, playlists...),
    /// as a player sees them in that panel (GetTreeEntries: a player who doesn't run the game gets
    /// only the folders on the way to what they can see). An item's folder is a path,
    /// "Monsters/Undead"; one in no folder has none. Read by the Folder step, the folder service and
    /// the AI's tools (AgentFolders).
    /// </summary>
    public sealed class FolderTree
    {
        private readonly Dictionary<Guid, string> pathOfTarget = new();
        private readonly Dictionary<string, TreeEntryDto> folderByPath = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Guid, TreeEntryDto> entryOfTarget = new();

        /// <summary>The tree's type (one of TreeEntryTypes, or FolderPanels' Materials/Maps).</summary>
        public string EntryType { get; }

        /// <summary>Every folder's path, empty ones too, in order.</summary>
        public List<string> Folders { get; } = new();

        public static async Task<FolderTree> LoadAsync(IMediator mediator, Guid gameId, Guid? playerId, string entryType)
        {
            var entries = await mediator.Send(new GetTreeEntriesCommand
            {
                GameId = gameId,
                PlayerId = playerId,
                EntityType = entryType,
            }) ?? new List<TreeEntryDto>();
            return new FolderTree(entryType, entries);
        }

        public static Task<FolderTree> LoadAsync(GameCall call, string entryType) =>
            LoadAsync(call.Mediator, call.GameId, call.Player.Id, entryType);

        private FolderTree(string entryType, List<TreeEntryDto> entries)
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

        /// <summary>The folder at that path, or a refusal naming the folders there are.</summary>
        public TreeEntryDto RequireFolder(string? path) =>
            Folder(path) ?? throw new GameRefusedException(Folders.Count == 0
                ? $"There is no folder \"{Clip(path, 100)}\": this panel has no folders yet."
                : $"There is no folder \"{Clip(path, 100)}\". The folders: {Clip(string.Join(", ", Folders), 1500)}.");

        /// <summary>An item's own entry in this tree (by the card, material... it stands for).</summary>
        public TreeEntryDto? EntryOf(Guid target) => entryOfTarget.TryGetValue(target, out var entry) ? entry : null;

        /// <summary>A folder path as written: blanks and slashes around each name dropped.</summary>
        public static string Normalize(string? path) =>
            string.Join("/", (path ?? "").Split('/').Select(n => n.Trim()).Where(n => n.Length > 0));

        /// <summary>Whether anything (not a folder) the player sees is right in that folder.</summary>
        public bool HasItemsIn(string path) =>
            pathOfTarget.Values.Any(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));

        /// <summary>The item's folder path; null when it's in none.</summary>
        public string? Of(Guid? targetId) =>
            targetId is { } id && pathOfTarget.TryGetValue(id, out var path) ? path : null;

        public static string Clip(string? text, int max) =>
            text == null ? "" : text.Length <= max ? text : text[..max] + "…";
    }
}
