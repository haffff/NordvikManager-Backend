using NordvikManager.Domain.Enums;
using NordvikManager.Enums;

namespace NordvikManager.Application.DataTransferObjects.Game
{
    public class ActionDto : IGameDataTransferObject
    {
        public Guid? Id { get; set; }
        public string Name { get; set; }
        public string? Path { get; set; }
        public string Description { get; set; }
        public Hook Hook { get; set; }
        /// <summary>Which occurrences of the hook run the action, e.g. the commands of a Chat Command action ("poll, vote"). See HookFilters.</summary>
        public string? HookFilter { get; set; }
        public string Prefix { get; set; }
        public bool IsEnabled { get; set; }
        public string Content { get; set; }
        /// <summary>Its settings, as JSON (ActionSettings). In an update, null leaves them as they are and "" removes them.</summary>
        public string? Settings { get; set; }
        /// <summary>
        /// The template it was made from, given when it's added. In an update only "" does
        /// something: the action no longer counts as made from it, and its network limit goes.
        /// </summary>
        public string? Source { get; set; }
        /// <summary>Read only: where the addon its template came from lets it connect; null: anywhere.</summary>
        public AddonNetworkDto? SourceNetwork { get; set; }
        public Permission? Permission { get; set; }
        public Permission? GenericPermission { get; set; }
        public Permission? GmPermission { get; set; }
    }
}
