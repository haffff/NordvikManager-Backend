using NordvikManager.Models;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    public class FolderStepData
    {
        [Options("Create", "File", "Rename", "Move", "Delete")]
        [DefaultValue("Create")]
        [Description("Create a folder (and missing parents); File things into one; Rename one; Move one into another; or Delete an empty one.")]
        public string? Operation { get; set; }

        [Options("Cards", "Templates", "Views", "Materials", "Maps", "Playlists", "Soundboards")]
        [DefaultValue("Cards")]
        [Description("The panel whose folders these are.")]
        public string? Panel { get; set; }

        [ShowIf("Operation", "Create|Rename|Move|Delete")]
        [Description("The folder, as a path: \"NPCs/Villagers\" (case ignored).")]
        public string? Path { get; set; }

        [ShowIf("Operation", "File")]
        [Description("What to move: ids separated by commas, or a list variable, e.g. %found% from Find (its items' ids).")]
        public string? Ids { get; set; }

        [ShowIf("Operation", "File")]
        [Description("The folder to put them in, as a path. Empty or \"/\": the top level.")]
        public string? Folder { get; set; }

        [ShowIf("Operation", "Rename")]
        [Description("The folder's new name (no \"/\").")]
        public string? Name { get; set; }

        [ShowIf("Operation", "Move")]
        [Description("The folder to move it into, as a path. Empty or \"/\": the top level.")]
        public string? MoveTo { get; set; }

        [ShowIf("Operation", "Create")]
        [VariableOutput("value")]
        [Description("Variable for the folder's id (e.g. a Material step's FolderId).")]
        public string? Output { get; set; }
    }
}
