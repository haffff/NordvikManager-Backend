using NordvikManager.Domain.Entities.Interfaces;
using NordvikManager.Domain.Entities.Resources;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace NordvikManager.Domain.Entities.BattleMap
{
    public class PlayerModel : INamedEntity
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public Guid Id { get; set; }
        public bool System { get; set; }
        /// <summary>Local username reference. Kept for backward compatibility.</summary>
        public string? User { get; set; }
        /// <summary>User UUID from the Central Server (JWT sub claim).</summary>
        public string? CentralServerUserId { get; set; }
        public string? Name { get; set; }
        public string? Color { get; set; }
        public string? Image { get; set; }
        /// <summary>An AI-driven player the GM made (no Central account; never joins over WebRTC).
        /// It has its own permissions, set like any player's.</summary>
        public bool IsAgent { get; set; }
        /// <summary>For an agent player: the player who may drive it besides the GMs; null = GMs only.</summary>
        public Guid? AgentOwnerPlayerId { get; set; }
        /// <summary>The layout this player gets on joining, in place of the game's default; null = the default.
        /// Not a foreign key: a removed layout leaves it pointing nowhere, which reads as the default.</summary>
        public Guid? LayoutId { get; set; }
        /// <summary>
        /// The action prefixes (an addon's; "" for the game's own actions) whose deletes this player
        /// said not to confirm again, as a JSON list of strings; null = none. Set only by their own
        /// answer and their own settings (the skip_delete_confirm commands), never by a step.
        /// </summary>
        public string? SkipDeleteConfirmFor { get; set; }
        public List<ResourceModel> Resources { get; set; }
        public GameModel Game { get; set; }
    }
}
