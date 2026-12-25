using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.DataTransferObjects.Game;

namespace NordvikManager.Application.Commands.Card.PropertyPacks
{
    /// <summary>Makes a card of each entry of a pack, from the game's template with the pack's key, in a folder: all of them or none.</summary>
    public class AddPropertyPackCommand : CommandBase<AddPropertyPackResult>
    {
        public Guid GameId { get; set; }
        public PlayerDTO Player { get; set; }
        public PropertyPack Pack { get; set; }
        /// <summary>The folder's name, at the top of the Cards panel; one that's there is used.</summary>
        public string FolderName { get; set; }
    }

    public sealed record AddPropertyPackResult(IReadOnlyList<CardDto> Cards, string FolderName, IReadOnlyList<TreeEntryDto> NewFolders);

    /// <summary>The name of the game's template with this key, or null when it has none.</summary>
    public class FindTemplateNameCommand : CommandBase<string?>
    {
        public Guid GameId { get; set; }
        public string Key { get; set; }
    }
}
