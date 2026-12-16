using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Services.Implementations;

namespace NordvikManager.Services.Agents.Tools
{
    /// <summary>
    /// A panel's folders as the actor sees them (<see cref="FolderTree"/>, shared with the Folder
    /// step), with the tools' "folder" argument and errors.
    /// </summary>
    internal sealed class AgentFolders
    {
        /// <summary>The tree of the Materials panel (its entries' type).</summary>
        public const string Materials = FolderPanels.Materials;
        /// <summary>The tree of the map selector.</summary>
        public const string Maps = FolderPanels.Maps;

        public const string ArgName = "folder";
        public const string ArgHelp =
            "Only what's in this folder or its subfolders, as a path like \"Monsters/Undead\" (case ignored); \"/\" for what's in no folder.";

        private readonly FolderTree tree;

        private AgentFolders(FolderTree tree) => this.tree = tree;

        public static async Task<AgentFolders> LoadAsync(AgentToolContext context, string entryType) =>
            new(await FolderTree.LoadAsync(context.Mediator, context.GameId, context.ActorId, entryType));

        /// <summary>The tree's type (one of TreeEntryTypes, or Materials/Maps here).</summary>
        public string EntryType => tree.EntryType;

        /// <summary>Every folder's path, empty ones too, in order.</summary>
        public List<string> Folders => tree.Folders;

        public TreeEntryDto? Folder(string? path) => tree.Folder(path);

        /// <summary>The folder at that path, or an error naming the folders there are.</summary>
        public TreeEntryDto RequireFolder(string? path)
        {
            try { return tree.RequireFolder(path); }
            catch (GameRefusedException e) { throw new AgentToolException(e.Message); }
        }

        public TreeEntryDto? EntryOf(Guid target) => tree.EntryOf(target);

        public static string Normalize(string? path) => FolderTree.Normalize(path);

        public bool HasItemsIn(string path) => tree.HasItemsIn(path);

        public string? Of(Guid? targetId) => tree.Of(targetId);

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
