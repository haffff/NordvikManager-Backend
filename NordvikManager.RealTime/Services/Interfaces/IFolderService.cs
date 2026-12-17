using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NordvikManager.Services.Implementations;

namespace NordvikManager.Services.Interfaces
{
    /// <summary>
    /// The folders of a panel (Cards, Templates, Materials, Maps, Playlists...), shared by the Folder
    /// action step and the AI's folders tool: made, renamed, moved and removed, and things moved into
    /// them, as dragging in the panel does. Through the lobby's tree_* commands (open panels follow)
    /// as the call's player (<see cref="GameCall"/>); a wrong input or a refusal throws
    /// <see cref="GameRefusedException"/>. A tree is named by its entry type (<see cref="FolderPanels"/>).
    /// </summary>
    public interface IFolderService
    {
        /// <summary>Makes the folder at the path, and missing parents; its id and how many folders were made.</summary>
        Task<(Guid Id, int Created)> CreateAsync(GameCall call, string entryType, string path);

        /// <summary>Moves items (cards, materials... by their ids) to the end of a folder; null, empty or "/": the top level.</summary>
        Task<int> FileAsync(GameCall call, string entryType, IReadOnlyCollection<Guid> ids, string? folder);

        /// <summary>Renames a folder and/or moves it into another ("/": the top level); its new path.</summary>
        Task<string> UpdateAsync(GameCall call, string entryType, string path, string? name, string? moveTo);

        /// <summary>Removes an empty folder.</summary>
        Task DeleteAsync(GameCall call, string entryType, string path);
    }
}
