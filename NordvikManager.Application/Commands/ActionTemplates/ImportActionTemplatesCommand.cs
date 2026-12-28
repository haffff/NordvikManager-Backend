using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.DataTransferObjects.Game;

namespace NordvikManager.Application.Commands.ActionTemplates
{
    /// <summary>
    /// Keeps templates (a template file, or a list of them) as the user's own, for all their
    /// games. One with the key of a template they already have replaces it. Gives their names.
    /// </summary>
    public class ImportActionTemplatesCommand : CommandBase<List<string>>
    {
        public Guid GameId { get; set; }
        public PlayerDTO Player { get; set; }
        public string UserId { get; set; } = string.Empty;
        public string Json { get; set; } = string.Empty;
    }

    /// <summary>Removes one of the user's own templates; actions made from it stay.</summary>
    public class DeleteActionTemplateCommand : CommandBase<bool>
    {
        public Guid Id { get; set; }
        public string UserId { get; set; } = string.Empty;
    }
}
