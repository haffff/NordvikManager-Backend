using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.TreeEntry.EnsureFolderPath;
using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.Services;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Implementations
{
    /// <summary>The panels that have folders, by the names steps and tools use, and their trees' entry types.</summary>
    public static class FolderPanels
    {
        /// <summary>The tree of the Materials panel (its entries' type).</summary>
        public const string Materials = "ResourceModel";
        /// <summary>The tree of the map selector.</summary>
        public const string Maps = "MapModel";

        public static readonly IReadOnlyDictionary<string, string> Trees = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["cards"] = TreeEntryTypes.Card,
            ["templates"] = TreeEntryTypes.CardTemplate,
            ["views"] = TreeEntryTypes.CustomView,
            ["materials"] = Materials,
            ["maps"] = Maps,
            ["playlists"] = TreeEntryTypes.Playlist,
            ["soundboards"] = TreeEntryTypes.Soundboard,
        };

        public const string Help = "cards, templates, views, materials, maps, playlists or soundboards.";

        /// <summary>A panel's tree; null when there's no such panel.</summary>
        public static string? EntryType(string? panel) =>
            panel != null && Trees.TryGetValue(panel.Trim(), out var entryType) ? entryType : null;

        public static string NameOf(string entryType) =>
            Trees.FirstOrDefault(t => t.Value == entryType).Key ?? entryType;
    }

    /// <summary>Folders (<see cref="IFolderService"/>): what the Folder step and the AI's folders tool do.</summary>
    public sealed class FolderService : IFolderService
    {
        public async Task<(Guid Id, int Created)> CreateAsync(GameCall call, string entryType, string path)
        {
            path = FolderTree.Normalize(path);
            if (path.Length == 0)
                throw new GameRefusedException("Give the folder's path, e.g. \"NPCs/Villagers\".");

            var (id, created) = await call.Mediator.Send(new EnsureFolderPathCommand
            {
                GameID = call.GameId,
                Player = call.Player,
                EntryType = entryType,
                Path = path,
            });
            // Open panels of this tree reload it for entries they don't know.
            if (created.Count > 0)
                await call.AnnounceFoldersAsync(created, entryType);
            return (id ?? Guid.Empty, created.Count);
        }

        public async Task<int> FileAsync(GameCall call, string entryType, IReadOnlyCollection<Guid> ids, string? folder)
        {
            if (ids.Count == 0)
                throw new GameRefusedException("Give the ids of what to move.");

            var tree = await FolderTree.LoadAsync(call, entryType);
            var top = string.IsNullOrWhiteSpace(folder) || folder.Trim() == "/";
            var target = top ? null : tree.RequireFolder(folder);

            var missing = ids.Where(id => tree.EntryOf(id) == null).ToList();
            if (missing.Count > 0)
                throw new GameRefusedException($"Not in the {FolderPanels.NameOf(entryType)} panel (or not yours to see): {string.Join(", ", missing)}.");

            var distinct = ids.Distinct().ToList();
            foreach (var id in distinct)
                await MoveAsync(call, tree.EntryOf(id)!, target?.Id);
            return distinct.Count;
        }

        public async Task<string> UpdateAsync(GameCall call, string entryType, string path, string? name, string? moveTo)
        {
            name = name?.Trim();
            moveTo = moveTo?.Trim();
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(moveTo))
                throw new GameRefusedException("Give a new name, a folder to move it into, or both.");
            if (name != null && name.Contains('/'))
                throw new GameRefusedException("A folder's name can't hold \"/\" (that separates folders in a path).");

            var tree = await FolderTree.LoadAsync(call, entryType);
            path = FolderTree.Normalize(path);
            var folder = tree.RequireFolder(path);

            Guid? into = null;
            if (!string.IsNullOrEmpty(moveTo) && moveTo != "/")
            {
                var targetPath = FolderTree.Normalize(moveTo);
                if (targetPath.Equals(path, StringComparison.OrdinalIgnoreCase) || targetPath.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase))
                    throw new GameRefusedException("A folder can't go into itself or one of its own subfolders.");
                into = tree.RequireFolder(targetPath).Id;
            }

            if (!string.IsNullOrEmpty(name))
            {
                // Same place: only the name changes.
                await call.RunAsync(WebSocketCommandNames.TreeUpdate, new JObject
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
                await MoveAsync(call, folder, into);
                var leaf = newPath.Contains('/') ? newPath[(newPath.LastIndexOf('/') + 1)..] : newPath;
                newPath = into == null ? leaf : FolderTree.Normalize(moveTo) + "/" + leaf;
            }
            return newPath;
        }

        public async Task DeleteAsync(GameCall call, string entryType, string path)
        {
            var tree = await FolderTree.LoadAsync(call, entryType);
            path = FolderTree.Normalize(path);
            var folder = tree.RequireFolder(path);
            if (tree.Folders.Any(f => f.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)) || tree.HasItemsIn(path))
                throw new GameRefusedException($"\"{path}\" isn't empty: move what's in it out first.");

            await call.RunAsync(WebSocketCommandNames.TreeRemove, new JValue(folder.Id.ToString()));
        }

        /// <summary>Moves a tree entry (an item's, or a folder) to the end of a folder, or of the top level.</summary>
        private static Task MoveAsync(GameCall call, TreeEntryDto entry, Guid? folderId) =>
            call.RunAsync(WebSocketCommandNames.TreeUpdate, new JObject
            {
                ["id"] = entry.Id.ToString(),
                ["parentId"] = folderId?.ToString(),
                ["next"] = null,
            });
    }
}
