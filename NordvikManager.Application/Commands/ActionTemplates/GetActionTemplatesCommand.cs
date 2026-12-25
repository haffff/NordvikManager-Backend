using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.DataTransferObjects.Game;

namespace NordvikManager.Application.Commands.ActionTemplates
{
    /// <summary>The templates a GM can make an action from: the user's own, the game's switched-on addons' and the built-in ones.</summary>
    public class GetActionTemplatesCommand : CommandBase<List<ActionTemplateDto>>
    {
        public Guid GameId { get; set; }
        public PlayerDTO Player { get; set; }
        /// <summary>Whose own templates; null: none.</summary>
        public string? UserId { get; set; }
    }
}
