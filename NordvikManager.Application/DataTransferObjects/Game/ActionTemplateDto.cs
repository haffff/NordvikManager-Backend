using NordvikManager.Enums;

namespace NordvikManager.Application.DataTransferObjects.Game
{
    /// <summary>A template to make an action from, as the template browser lists it.</summary>
    public class ActionTemplateDto
    {
        /// <summary>Its row, for one the user may delete; empty for the built-in ones.</summary>
        public Guid Id { get; set; }
        public string Key { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string? Description { get; set; }
        /// <summary>What the GM fills in, as JSON (ActionSettings).</summary>
        public string? Settings { get; set; }
        public List<string> Start { get; set; } = new();
        public string? Command { get; set; }
        public Hook Hook { get; set; }
        public bool ForPlayers { get; set; }
        /// <summary>The steps, as JSON.</summary>
        public string Content { get; set; } = "[]";
        /// <summary>"builtin", "mine" or "addon" (then with AddonKey and AddonName).</summary>
        public string From { get; set; } = string.Empty;
        public string? AddonKey { get; set; }
        public string? AddonName { get; set; }
        /// <summary>Where its addon says it connects; an action made from it keeps to that.</summary>
        public AddonNetworkDto? AddonNetwork { get; set; }
    }
}
