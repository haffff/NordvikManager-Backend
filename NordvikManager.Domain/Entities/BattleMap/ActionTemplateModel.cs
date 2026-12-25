using NordvikManager.Enums;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace NordvikManager.Domain.Entities.BattleMap
{
    /// <summary>
    /// A template to make an action from: one an addon brings (its ActionTemplates/ folder; the
    /// addon owns the row) or one a user keeps for all their games (UserId). The built-in ones
    /// aren't stored (BuiltInActionTemplates).
    /// </summary>
    public class ActionTemplateModel
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public Guid Id { get; set; }
        /// <summary>Unique within its addon, or its user's templates.</summary>
        public string Key { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public string? Description { get; set; }
        /// <summary>What the GM fills in, as JSON (ActionSettings).</summary>
        public string? Settings { get; set; }
        /// <summary>The ways to start it that it offers, separated by commas; the first is preselected.</summary>
        public string Start { get; set; }
        /// <summary>The chat command it suggests ("fireball").</summary>
        public string? Command { get; set; }
        /// <summary>The hook its "event" start uses.</summary>
        public Hook Hook { get; set; }
        /// <summary>Suggests letting players use it, not only GMs.</summary>
        public bool ForPlayers { get; set; }
        /// <summary>The steps, as JSON.</summary>
        public string Content { get; set; }
        /// <summary>Whose it is (their Central user id); null for an addon's.</summary>
        public string? UserId { get; set; }
    }
}
